using System.Collections.Concurrent;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Core.Services;

public sealed class AnnouncementSchedulerService : IDisposable
{
    private readonly DuckingEngine _duckingEngine;
    private readonly AudioFileSelector _fileSelector;
    private readonly IHistoryStore _historyStore;
    private readonly IClock _clock;
    private readonly ILogger<AnnouncementSchedulerService> _logger;

    private readonly object _lock = new();
    private AppSettings _settings = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _nextRuns = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastAnnouncements = new();
    private readonly ConcurrentDictionary<(Guid ClassId, DateOnly Date), byte> _firedClassReminders = new();
    private readonly Random _random = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private DateTimeOffset _appStartLocal;
    private DateTimeOffset _lastTickUtc;

    public bool IsRunning { get; private set; }
    public bool IsPaused => PauseUntilUtc.HasValue && _clock.UtcNow < PauseUntilUtc.Value;
    public DateTimeOffset? PauseUntilUtc { get; private set; }

    public event EventHandler? ScheduleUpdated;
    public event EventHandler<Guid>? ProfileAutoSwitched;
    public event EventHandler<ClassScheduleItem>? ClassReminderTriggered;

    public AnnouncementSchedulerService(
        DuckingEngine duckingEngine,
        AudioFileSelector fileSelector,
        IHistoryStore historyStore,
        IClock clock,
        ILogger<AnnouncementSchedulerService> logger)
    {
        _duckingEngine = duckingEngine;
        _fileSelector = fileSelector;
        _historyStore = historyStore;
        _clock = clock;
        _logger = logger;
    }

    public void Initialize(AppSettings settings)
    {
        lock (_lock)
        {
            _settings = settings;
            _appStartLocal = _clock.LocalNow;
            RecalculateAllSchedulesLocked(_clock.LocalNow);
        }
        ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateSettings(AppSettings settings)
    {
        lock (_lock)
        {
            _settings = settings;
            RecalculateAllSchedulesLocked(_clock.LocalNow);
        }
        ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        PauseUntilUtc = null;
        _lastTickUtc = _clock.UtcNow;

        lock (_lock)
        {
            RecalculateAllSchedulesLocked(_clock.LocalNow);
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
        ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        IsRunning = false;
        _cts?.Cancel();
        ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void PauseFor(TimeSpan duration)
    {
        PauseUntilUtc = _clock.UtcNow + duration;
        ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void PauseUntilEndOfDay()
    {
        var local = _clock.LocalNow;
        var endOfDay = new DateTimeOffset(local.Year, local.Month, local.Day, 23, 59, 59, local.Offset);
        PauseUntilUtc = endOfDay.ToUniversalTime();
        ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Resume()
    {
        PauseUntilUtc = null;
        if (!IsRunning)
            Start();
        else
            ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    public async Task PlayRuleNowAsync(AnnouncementRule rule)
    {
        AudioSettings audioSettings;
        lock (_lock)
        {
            audioSettings = _settings.GetActiveProfile().AudioSettings;
        }

        var filePath = _fileSelector.SelectNextFile(rule);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            _logger.LogWarning("No audio files available for rule {RuleName}", rule.Name);
            await _historyStore.AddAsync(new AnnouncementHistoryEntry
            {
                TimestampUtc = _clock.UtcNow,
                RuleId = rule.Id,
                RuleName = rule.Name,
                FilePath = string.Empty,
                Status = AnnouncementHistoryStatus.Error,
                Message = "No audio file configured"
            });
            return;
        }

        var req = new AnnouncementRequest
        {
            RuleId = rule.Id,
            RuleName = rule.Name,
            FilePath = filePath,
            PreJinglePath = rule.PreJinglePath,
            PostJinglePath = rule.PostJinglePath,
            RepeatCount = rule.RepeatCount,
            RepeatDelayMs = rule.RepeatDelayMs,
            Priority = rule.Priority,
            VolumeOverride = rule.VolumeOverride,
            DuckLevelOverride = rule.DuckLevelOverride,
            EffectOverride = rule.EffectOverride,
            OutputDeviceOverride = rule.OutputDeviceOverride,
            PauseMediaOverride = rule.PauseMediaOverride,
            AmbientBedPath = rule.AmbientBedPath,
            AmbientBedVolumePercent = rule.AmbientBedVolumePercent,
            DisableAmbientBed = rule.DisableAmbientBed,
            SecondaryFilePath = rule.SecondaryAudioPath,
            IsManual = true
        };

        await _duckingEngine.EnqueueAsync(req, audioSettings);
    }

    public (AnnouncementRule? Rule, DateTimeOffset? NextLocalTime) GetNextScheduled()
    {
        lock (_lock)
        {
            var profile = _settings.GetActiveProfile();
            AnnouncementRule? bestRule = null;
            DateTimeOffset? bestTime = null;

            foreach (var rule in profile.Rules.Where(r => r.IsEnabled))
            {
                if (_nextRuns.TryGetValue(rule.Id, out var next))
                {
                    if (!bestTime.HasValue || next < bestTime.Value)
                    {
                        bestTime = next;
                        bestRule = rule;
                    }
                }
            }

            return (bestRule, bestTime);
        }
    }

    public IReadOnlyList<TimelineItem> GetTodayTimeline()
    {
        var items = new List<TimelineItem>();
        var now = _clock.LocalNow;
        var startOfDay = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        var endOfDay = startOfDay.AddDays(1);

        lock (_lock)
        {
            var profile = _settings.GetActiveProfile();
            foreach (var rule in profile.Rules.Where(r => r.IsEnabled))
            {
                var cursor = startOfDay.AddSeconds(-1);
                int safety = 0;
                while (safety++ < 64)
                {
                    var next = ScheduleCalculator.GetNextOccurrence(
                        rule,
                        cursor,
                        _appStartLocal,
                        null,
                        profile.OperatingHours,
                        null);

                    if (!next.HasValue || next.Value >= endOfDay)
                        break;

                    items.Add(new TimelineItem
                    {
                        RuleId = rule.Id,
                        RuleName = rule.Name,
                        ScheduledLocalTime = next.Value,
                        IsPast = next.Value <= now
                    });
                    cursor = next.Value;
                }
            }
        }

        return items.OrderBy(i => i.ScheduledLocalTime).ToList();
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && IsRunning)
        {
            try
            {
                await _clock.DelayAsync(TimeSpan.FromSeconds(1), ct);
                if (ct.IsCancellationRequested || !IsRunning) break;

                var nowUtc = _clock.UtcNow;
                var nowLocal = _clock.LocalNow;
                var elapsed = nowUtc - _lastTickUtc;
                _lastTickUtc = nowUtc;

                // Clear expired pause
                if (PauseUntilUtc.HasValue && nowUtc >= PauseUntilUtc.Value)
                {
                    PauseUntilUtc = null;
                    ScheduleUpdated?.Invoke(this, EventArgs.Empty);
                }

                CheckProfileAutoSwitch(nowLocal);

                bool clockJumpOrSleep = elapsed > TimeSpan.FromSeconds(15) || elapsed < TimeSpan.FromSeconds(-5);
                if (clockJumpOrSleep)
                {
                    _logger.LogInformation("Detected sleep/wake or clock jump ({Elapsed}). Evaluating missed schedules.", elapsed);
                    await HandleTimeJumpAsync(nowLocal);
                }
                else
                {
                    await EvaluateDueRulesAsync(nowLocal);
                }

                EvaluateClassSchedules(nowLocal);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in scheduler loop.");
            }
        }
    }

    private void CheckProfileAutoSwitch(DateTimeOffset nowLocal)
    {
        Guid? switchedTo = null;
        lock (_lock)
        {
            var currentTime = TimeOnly.FromDateTime(nowLocal.LocalDateTime);
            var currentDay = nowLocal.LocalDateTime.DayOfWeek;

            foreach (var p in _settings.Profiles)
            {
                if (p.Id == _settings.ActiveProfileId || p.AutoSwitch == null || !p.AutoSwitch.Enabled)
                    continue;
                if (p.AutoSwitch.DaysOfWeek.Count > 0 && !p.AutoSwitch.DaysOfWeek.Contains(currentDay))
                    continue;
                if (ScheduleCalculator.TryParseTime(p.AutoSwitch.StartTime, out var start))
                {
                    var diff = Math.Abs((currentTime - start).TotalSeconds);
                    if (diff < 5)
                    {
                        _settings.ActiveProfileId = p.Id;
                        switchedTo = p.Id;
                        RecalculateAllSchedulesLocked(nowLocal);
                        break;
                    }
                }
            }
        }

        if (switchedTo.HasValue)
        {
            _logger.LogInformation("Auto-switched to profile {ProfileId}", switchedTo.Value);
            ProfileAutoSwitched?.Invoke(this, switchedTo.Value);
            ScheduleUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task HandleTimeJumpAsync(DateTimeOffset nowLocal)
    {
        List<AnnouncementRule> missedRules = new();
        MissedAnnouncementPolicy policy;
        AudioSettings audioSettings;

        lock (_lock)
        {
            var profile = _settings.GetActiveProfile();
            policy = _settings.MissedPolicy;
            audioSettings = profile.AudioSettings;

            foreach (var rule in profile.Rules.Where(r => r.IsEnabled))
            {
                if (_nextRuns.TryGetValue(rule.Id, out var scheduled) && scheduled <= nowLocal)
                {
                    missedRules.Add(rule);
                }
            }

            RecalculateAllSchedulesLocked(nowLocal);
        }

        if (missedRules.Count > 0 && !IsPaused)
        {
            foreach (var rule in missedRules.OrderByDescending(r => r.Priority))
            {
                if (policy == MissedAnnouncementPolicy.PlayImmediately)
                {
                    await TriggerRuleAsync(rule, audioSettings, nowLocal);
                }
                else
                {
                    await _historyStore.AddAsync(new AnnouncementHistoryEntry
                    {
                        TimestampUtc = _clock.UtcNow,
                        RuleId = rule.Id,
                        RuleName = rule.Name,
                        FilePath = string.Empty,
                        Status = AnnouncementHistoryStatus.Skipped,
                        Message = "Skipped after sleep/clock change"
                    });
                }
            }
        }

        ScheduleUpdated?.Invoke(this, EventArgs.Empty);
    }

    private async Task EvaluateDueRulesAsync(DateTimeOffset nowLocal)
    {
        List<AnnouncementRule> dueRules = new();
        AudioSettings audioSettings;
        bool paused = IsPaused;

        lock (_lock)
        {
            var profile = _settings.GetActiveProfile();
            audioSettings = profile.AudioSettings;

            foreach (var rule in profile.Rules.Where(r => r.IsEnabled))
            {
                if (_nextRuns.TryGetValue(rule.Id, out var scheduled) && scheduled <= nowLocal)
                {
                    dueRules.Add(rule);
                    _lastAnnouncements[rule.Id] = nowLocal;
                    var next = ScheduleCalculator.GetNextOccurrence(
                        rule,
                        nowLocal,
                        _appStartLocal,
                        nowLocal,
                        profile.OperatingHours,
                        ProvideJitter);

                    if (next.HasValue)
                        _nextRuns[rule.Id] = next.Value;
                    else
                        _nextRuns.TryRemove(rule.Id, out _);
                }
            }
        }

        if (dueRules.Count > 0)
        {
            if (paused)
            {
                foreach (var rule in dueRules)
                {
                    await _historyStore.AddAsync(new AnnouncementHistoryEntry
                    {
                        TimestampUtc = _clock.UtcNow,
                        RuleId = rule.Id,
                        RuleName = rule.Name,
                        FilePath = string.Empty,
                        Status = AnnouncementHistoryStatus.Skipped,
                        Message = "Skipped while paused"
                    });
                }
            }
            else
            {
                foreach (var rule in dueRules.OrderByDescending(r => r.Priority))
                {
                    await TriggerRuleAsync(rule, audioSettings, nowLocal);
                }
            }

            ScheduleUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    private Task TriggerRuleAsync(AnnouncementRule rule, AudioSettings audioSettings, DateTimeOffset nowLocal)
    {
        var filePath = _fileSelector.SelectNextFile(rule);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            _logger.LogWarning("Rule {RuleName} has no audio files.", rule.Name);
            return Task.CompletedTask;
        }

        var req = new AnnouncementRequest
        {
            RuleId = rule.Id,
            RuleName = rule.Name,
            FilePath = filePath,
            PreJinglePath = rule.PreJinglePath,
            PostJinglePath = rule.PostJinglePath,
            RepeatCount = rule.RepeatCount,
            RepeatDelayMs = rule.RepeatDelayMs,
            Priority = rule.Priority,
            VolumeOverride = rule.VolumeOverride,
            DuckLevelOverride = rule.DuckLevelOverride,
            EffectOverride = rule.EffectOverride,
            OutputDeviceOverride = rule.OutputDeviceOverride,
            PauseMediaOverride = rule.PauseMediaOverride,
            AmbientBedPath = rule.AmbientBedPath,
            AmbientBedVolumePercent = rule.AmbientBedVolumePercent,
            DisableAmbientBed = rule.DisableAmbientBed,
            SecondaryFilePath = rule.SecondaryAudioPath,
            IsManual = false
        };

        return _duckingEngine.EnqueueAsync(req, audioSettings);
    }

    private void EvaluateClassSchedules(DateTimeOffset nowLocal)
    {
        if (IsPaused) return;
        List<ClassScheduleItem> due = new();
        var localDt = nowLocal.LocalDateTime;
        var today = DateOnly.FromDateTime(localDt);
        var nowTime = TimeOnly.FromDateTime(localDt);

        lock (_lock)
        {
            if (_settings.ClassSchedules.Count == 0) return;
            var opHours = _settings.GetActiveProfile().OperatingHours;
            if (opHours.HolidayDates.Contains(today.ToString("yyyy-MM-dd")))
                return;

            foreach (var cls in _settings.ClassSchedules)
            {
                if (!cls.IsEnabled || cls.DaysOfWeek.Count > 0 && !cls.DaysOfWeek.Contains(localDt.DayOfWeek))
                    continue;

                if (!TimeOnly.TryParse(cls.StartTime, out var startTime))
                    continue;

                var remindTime = startTime.AddMinutes(-Math.Max(0, cls.RemindMinutesBefore));
                var diffSec = (nowTime - remindTime).TotalSeconds;
                if (diffSec >= 0 && diffSec < 59)
                {
                    if (_firedClassReminders.TryAdd((cls.Id, today), 1))
                        due.Add(cls);
                }
            }
        }

        foreach (var cls in due)
        {
            ClassReminderTriggered?.Invoke(this, cls);
        }
    }

    public void TriggerClassReminderNow(ClassScheduleItem cls)
    {
        ClassReminderTriggered?.Invoke(this, cls);
    }

    private void RecalculateAllSchedulesLocked(DateTimeOffset nowLocal)
    {
        _nextRuns.Clear();
        var profile = _settings.GetActiveProfile();

        foreach (var rule in profile.Rules.Where(r => r.IsEnabled))
        {
            _lastAnnouncements.TryGetValue(rule.Id, out var last);
            var next = ScheduleCalculator.GetNextOccurrence(
                rule,
                nowLocal,
                _appStartLocal,
                last == default ? null : last,
                profile.OperatingHours,
                ProvideJitter);

            if (next.HasValue)
                _nextRuns[rule.Id] = next.Value;
        }
    }

    private int ProvideJitter(int maxMinutes)
    {
        if (maxMinutes <= 0) return 0;
        return _random.Next(-maxMinutes, maxMinutes + 1);
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
    }
}
