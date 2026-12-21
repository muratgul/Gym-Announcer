using System.Collections.Concurrent;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Core.Services;

public sealed class DuckingEngine : IDisposable
{
    private readonly IAudioSessionService _sessionService;
    private readonly IAudioPlayerService _playerService;
    private readonly IDuckingRecoveryStore _recoveryStore;
    private readonly IHistoryStore _historyStore;
    private readonly INotificationService _notificationService;
    private readonly IClock _clock;
    private readonly ILogger<DuckingEngine> _logger;
    private readonly IMediaTransportService? _mediaTransport;

    private readonly object _queueLock = new();
    private readonly PriorityQueue<AnnouncementRequest, (int NegPriority, long Seq)> _queue = new();
    private long _sequenceCounter;
    private Task? _processingTask;
    private CancellationTokenSource? _cts;
    private bool _mediaPausedByEngine;

    private sealed class TrackedSession
    {
        public string SessionId { get; init; } = string.Empty;
        public int ProcessId { get; init; }
        public string ProcessName { get; init; } = string.Empty;
        public float OriginalVolume { get; init; }
        public bool OriginalMuted { get; init; }
        public float LastSetVolume { get; set; }
        public float TargetVolume { get; set; }
    }

    private readonly ConcurrentDictionary<string, TrackedSession> _trackedSessions = new();
    private float? _masterOriginalVolume;
    private bool? _masterOriginalMuted;
    private float _masterLastSetVolume;
    private bool _isDucked;
    private DuckingMode _activeMode;
    private AudioSettings _currentSettings = new();
    private int _activeDuckLevelPercent;

    public DuckingState State { get; private set; } = DuckingState.Idle;
    public string? CurrentRuleName { get; private set; }
    public string? CurrentFileName { get; private set; }
    public double PlaybackProgress { get; private set; }
    public int CurrentDuckPercent => _isDucked ? _activeDuckLevelPercent : 100;
    public bool IsEmergencyActive { get; private set; }

    public int QueueCount
    {
        get { lock (_queueLock) return _queue.Count; }
    }

    public event EventHandler? StatusChanged;

    public DuckingEngine(
        IAudioSessionService sessionService,
        IAudioPlayerService playerService,
        IDuckingRecoveryStore recoveryStore,
        IHistoryStore historyStore,
        INotificationService notificationService,
        IClock clock,
        ILogger<DuckingEngine> logger,
        IMediaTransportService? mediaTransport = null)
    {
        _sessionService = sessionService;
        _playerService = playerService;
        _recoveryStore = recoveryStore;
        _historyStore = historyStore;
        _notificationService = notificationService;
        _clock = clock;
        _logger = logger;
        _mediaTransport = mediaTransport;

        _sessionService.NewSessionDetected += OnNewSessionDetected;
    }

    public async Task RecoverOnStartupAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var recovery = await _recoveryStore.LoadAsync(cancellationToken);
            if (recovery == null)
                return;

            _logger.LogWarning("Found unrecovered ducking state from {SavedAt}. Restoring volumes.", recovery.SavedAtUtc);

            if (recovery.Mode == DuckingMode.MasterVolume && recovery.MasterOriginalVolume.HasValue)
            {
                _sessionService.SetMasterVolume(recovery.MasterOriginalVolume.Value);
                if (recovery.MasterOriginalMuted.HasValue)
                    _sessionService.SetMasterMute(recovery.MasterOriginalMuted.Value);
            }
            else
            {
                foreach (var s in recovery.Sessions)
                {
                    _sessionService.SetSessionVolume(s.SessionId, s.OriginalVolume);
                    _sessionService.SetSessionMute(s.SessionId, s.OriginalMuted);
                }
            }

            await _recoveryStore.ClearAsync(cancellationToken);
            _logger.LogInformation("Startup volume recovery completed.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during startup volume recovery.");
        }
    }

    public Task EnqueueAsync(AnnouncementRequest request, AudioSettings settings)
    {
        if (string.IsNullOrWhiteSpace(request.FilePath) || !_playerService.FileExists(request.FilePath))
        {
            var msg = $"Announcement file not found: {request.FilePath}";
            _logger.LogError(msg);
            _notificationService.ShowError("Anons Dosyası Bulunamadı", Path.GetFileName(request.FilePath));
            _ = _historyStore.AddAsync(new AnnouncementHistoryEntry
            {
                TimestampUtc = _clock.UtcNow,
                RuleId = request.RuleId,
                RuleName = request.RuleName,
                FilePath = request.FilePath,
                Status = AnnouncementHistoryStatus.Error,
                Message = msg
            });
            return Task.CompletedTask;
        }

        Task processingTask;
        lock (_queueLock)
        {
            _currentSettings = settings;
            var seq = Interlocked.Increment(ref _sequenceCounter);
            _queue.Enqueue(request, (-request.Priority, seq));

            if (_processingTask == null || _processingTask.IsCompleted)
            {
                _cts?.Dispose();
                _cts = new CancellationTokenSource();
                _processingTask = Task.Run(() => ProcessQueueAsync(_cts.Token));
            }
            processingTask = _processingTask;
        }

        RaiseStatusChanged();
        return processingTask;
    }

    public void CancelAll()
    {
        IsEmergencyActive = false;
        lock (_queueLock)
        {
            _queue.Clear();
            _cts?.Cancel();
        }
        RaiseStatusChanged();
    }

    public Task TriggerEmergencyAsync(string filePath, AudioSettings settings, string label = "ACİL DURUM ANONSU")
    {
        CancelAll();
        IsEmergencyActive = true;
        var req = new AnnouncementRequest
        {
            RuleName = label,
            FilePath = filePath,
            Priority = 1000,
            VolumeOverride = 100,
            DuckLevelOverride = 0,
            IsEmergency = true,
            IsManual = true
        };
        return EnqueueAsync(req, settings);
    }

    public void StopEmergency()
    {
        if (!IsEmergencyActive) return;
        CancelAll();
    }

    public async Task BeginManualDuckAsync(AudioSettings settings, string label = "Canlı Mikrofon", CancellationToken ct = default)
    {
        if (_isDucked) return;
        _currentSettings = settings;
        CurrentRuleName = label;
        CurrentFileName = "Mikrofon aktif";
        PlaybackProgress = 0;

        if (ShouldDuck(settings))
        {
            await FadeOutAsync(settings, settings.DuckLevelPercent, ct);
        }
        else
        {
            await TransitionToAsync(DuckingState.Ducked);
        }
    }

    public async Task EndManualDuckAsync()
    {
        if (_isDucked)
        {
            await FadeInAndRestoreAsync(_currentSettings);
        }
        CurrentRuleName = null;
        CurrentFileName = null;
        PlaybackProgress = 0;
        await TransitionToAsync(DuckingState.Idle);
    }

    /// <summary>
    /// Synchronous emergency restore for AppDomain.ProcessExit / UnhandledException.
    /// </summary>
    public void RestoreImmediatelySync()
    {
        try
        {
            if (!_isDucked) return;

            if (_activeMode == DuckingMode.MasterVolume && _masterOriginalVolume.HasValue)
            {
                _sessionService.SetMasterVolume(_masterOriginalVolume.Value);
                if (_masterOriginalMuted.HasValue)
                    _sessionService.SetMasterMute(_masterOriginalMuted.Value);
            }
            else
            {
                foreach (var kv in _trackedSessions)
                {
                    _sessionService.SetSessionVolume(kv.Key, kv.Value.OriginalVolume);
                    _sessionService.SetSessionMute(kv.Key, kv.Value.OriginalMuted);
                }
            }

            _trackedSessions.Clear();
            _masterOriginalVolume = null;
            _masterOriginalMuted = null;
            _isDucked = false;
            _recoveryStore.ClearSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Emergency sync restore failed.");
        }
    }

    private async Task ProcessQueueAsync(CancellationToken ct)
    {
        bool duckedForBatch = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                AnnouncementRequest? next;
                lock (_queueLock)
                {
                    if (!_queue.TryDequeue(out next, out _))
                        break;
                }

                if (string.IsNullOrWhiteSpace(next.FilePath) || !_playerService.FileExists(next.FilePath))
                {
                    _logger.LogWarning("Skipping missing announcement file: {Path}", next.FilePath);
                    await _historyStore.AddAsync(new AnnouncementHistoryEntry
                    {
                        TimestampUtc = _clock.UtcNow,
                        RuleId = next.RuleId,
                        RuleName = next.RuleName,
                        FilePath = next.FilePath,
                        Status = AnnouncementHistoryStatus.Error,
                        Message = "File not found"
                    }, CancellationToken.None);
                    continue;
                }

                var settings = _currentSettings;
                var effectiveLevels = settings.GetEffectiveLevels(TimeOnly.FromDateTime(_clock.LocalNow.DateTime));
                int targetDuckPercent = next.IsEmergency
                    ? 0
                    : next.DuckLevelOverride ?? effectiveLevels.DuckLevelPercent;

                bool shouldPauseMedia = (next.PauseMediaOverride ?? settings.PauseMediaInsteadOfDuck) && _mediaTransport != null;
                if (shouldPauseMedia && !_mediaPausedByEngine)
                {
                    _mediaPausedByEngine = await _mediaTransport!.PauseMediaIfPlayingAsync(ct);
                }

                if (!duckedForBatch && !_mediaPausedByEngine)
                {
                    bool shouldDuck = next.IsEmergency || ShouldDuck(settings);
                    if (shouldDuck)
                    {
                        await TransitionToAsync(DuckingState.PreDelay);
                        if (!next.IsEmergency && settings.PreDelayMs > 0)
                            await _clock.DelayAsync(TimeSpan.FromMilliseconds(settings.PreDelayMs), ct);

                        await FadeOutAsync(settings, targetDuckPercent, ct);
                        duckedForBatch = true;
                    }
                }
                else if (duckedForBatch && targetDuckPercent != _activeDuckLevelPercent)
                {
                    // Adjust duck level smoothly for the next queued rule if override differs
                    await AdjustDuckLevelAsync(settings, targetDuckPercent, ct);
                }

                if (next.IsEmergency)
                {
                    while (IsEmergencyActive && !ct.IsCancellationRequested)
                    {
                        await PlayAnnouncementItemAsync(next, settings, ct);
                        if (IsEmergencyActive && !ct.IsCancellationRequested)
                            await _clock.DelayAsync(TimeSpan.FromMilliseconds(800), ct);
                    }
                }
                else
                {
                    await PlayAnnouncementItemAsync(next, settings, ct);
                }

                // Brief post-delay check: if another announcement is queued, stay ducked!
                if (QueueCount == 0 && duckedForBatch)
                {
                    await TransitionToAsync(DuckingState.PostDelay);
                    if (!next.IsEmergency && settings.PostDelayMs > 0)
                        await _clock.DelayAsync(TimeSpan.FromMilliseconds(settings.PostDelayMs), ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Announcement playback cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in DuckingEngine queue.");
            _notificationService.ShowError("Anons Hatası", ex.Message);
        }
        finally
        {
            IsEmergencyActive = false;
            if (duckedForBatch || _isDucked)
            {
                await FadeInAndRestoreAsync(_currentSettings);
            }
            if (_mediaPausedByEngine && _mediaTransport != null)
            {
                _mediaPausedByEngine = false;
                await _mediaTransport.ResumeMediaAsync(CancellationToken.None);
            }
            CurrentRuleName = null;
            CurrentFileName = null;
            PlaybackProgress = 0;
            await TransitionToAsync(DuckingState.Idle);
        }
    }

    private bool ShouldDuck(AudioSettings settings)
    {
        if (settings.DuckingMode == DuckingMode.MasterVolume)
        {
            // Master volume mode cannot isolate announcement if it's on the same device,
            // so we only duck if not explicitly skipped.
            return true;
        }

        var targets = GetTargetSessions(settings);
        if (targets.Count == 0)
            return false;

        if (settings.SkipDuckingIfNoAudioPlaying)
        {
            // Check if any target session actually has audio playing (peak > 0.001 or active state)
            bool anyPlaying = targets.Any(s => s.IsActiveAudio || s.PeakLevel > 0.001f);
            if (!anyPlaying)
            {
                _logger.LogDebug("No active audio detected; skipping ducking.");
                return false;
            }
        }

        return true;
    }

    private List<AudioSessionInfo> GetTargetSessions(AudioSettings settings)
    {
        var all = _sessionService.GetSessions();
        var list = new List<AudioSessionInfo>();
        foreach (var s in all)
        {
            if (s.IsCurrentProcess)
                continue;

            if (settings.UseWhitelist)
            {
                if (!settings.WhitelistedProcesses.Any(w => string.Equals(w, s.ProcessName, StringComparison.OrdinalIgnoreCase)))
                    continue;
            }
            else
            {
                if (settings.ExcludedProcesses.Any(e => string.Equals(e, s.ProcessName, StringComparison.OrdinalIgnoreCase)))
                    continue;
            }

            list.Add(s);
        }
        return list;
    }

    private async Task FadeOutAsync(AudioSettings settings, int targetDuckPercent, CancellationToken ct)
    {
        await TransitionToAsync(DuckingState.FadingOut);
        _activeMode = settings.DuckingMode;
        _activeDuckLevelPercent = targetDuckPercent;
        _trackedSessions.Clear();

        if (settings.DuckingMode == DuckingMode.MasterVolume)
        {
            var origVol = _sessionService.GetMasterVolume();
            var origMute = _sessionService.GetMasterMute();
            _masterOriginalVolume = origVol;
            _masterOriginalMuted = origMute;
            _masterLastSetVolume = origVol;
            var targetVol = FadeMath.ComputeTargetVolume(origVol, settings.DuckLevelMode, targetDuckPercent);

            await SaveRecoveryStateAsync();
            _isDucked = true;

            await RunFadeStepsAsync(settings.FadeOutMs, settings.FadeCurve, t =>
            {
                var v = FadeMath.Interpolate(origVol, targetVol, t, settings.FadeCurve);
                _masterLastSetVolume = v;
                _sessionService.SetMasterVolume(v);
            }, ct);
        }
        else
        {
            var targets = GetTargetSessions(settings);
            foreach (var s in targets)
            {
                var targetVol = FadeMath.ComputeTargetVolume(s.Volume, settings.DuckLevelMode, targetDuckPercent);
                _trackedSessions[s.SessionId] = new TrackedSession
                {
                    SessionId = s.SessionId,
                    ProcessId = s.ProcessId,
                    ProcessName = s.ProcessName,
                    OriginalVolume = s.Volume,
                    OriginalMuted = s.IsMuted,
                    LastSetVolume = s.Volume,
                    TargetVolume = targetVol
                };
            }

            await SaveRecoveryStateAsync();
            _isDucked = true;

            await RunFadeStepsAsync(settings.FadeOutMs, settings.FadeCurve, t =>
            {
                foreach (var kv in _trackedSessions)
                {
                    var ts = kv.Value;
                    var v = FadeMath.Interpolate(ts.OriginalVolume, ts.TargetVolume, t, settings.FadeCurve);
                    ts.LastSetVolume = v;
                    _sessionService.SetSessionVolume(ts.SessionId, v);
                }
            }, ct);
        }

        await TransitionToAsync(DuckingState.Ducked);
    }

    private async Task AdjustDuckLevelAsync(AudioSettings settings, int newTargetPercent, CancellationToken ct)
    {
        _activeDuckLevelPercent = newTargetPercent;
        if (_activeMode == DuckingMode.MasterVolume && _masterOriginalVolume.HasValue)
        {
            var start = _masterLastSetVolume;
            var target = FadeMath.ComputeTargetVolume(_masterOriginalVolume.Value, settings.DuckLevelMode, newTargetPercent);
            await RunFadeStepsAsync(250, settings.FadeCurve, t =>
            {
                var v = FadeMath.Interpolate(start, target, t, settings.FadeCurve);
                _masterLastSetVolume = v;
                _sessionService.SetMasterVolume(v);
            }, ct);
        }
        else
        {
            var snapshots = _trackedSessions.Values.Select(ts => (ts, start: ts.LastSetVolume,
                target: FadeMath.ComputeTargetVolume(ts.OriginalVolume, settings.DuckLevelMode, newTargetPercent))).ToList();

            foreach (var item in snapshots)
                item.ts.TargetVolume = item.target;

            await RunFadeStepsAsync(250, settings.FadeCurve, t =>
            {
                foreach (var (ts, start, target) in snapshots)
                {
                    var v = FadeMath.Interpolate(start, target, t, settings.FadeCurve);
                    ts.LastSetVolume = v;
                    _sessionService.SetSessionVolume(ts.SessionId, v);
                }
            }, ct);
        }
    }

    private async Task PlayAnnouncementItemAsync(AnnouncementRequest item, AudioSettings settings, CancellationToken ct)
    {
        await TransitionToAsync(DuckingState.PlayingAnnouncement);
        CurrentRuleName = item.RuleName;
        CurrentFileName = Path.GetFileName(item.FilePath);
        PlaybackProgress = 0;
        RaiseStatusChanged();

        var effectiveLevels = settings.GetEffectiveLevels(TimeOnly.FromDateTime(_clock.LocalNow.DateTime));
        var volumePercent = item.IsEmergency ? 100 : (item.VolumeOverride ?? effectiveLevels.AnnouncementVolumePercent);
        var volume01 = Math.Clamp(volumePercent / 100f, 0f, 1f);
        var primaryDeviceId = item.OutputDeviceOverride ?? settings.OutputDeviceId;
        var secondaryDevices = string.IsNullOrWhiteSpace(item.OutputDeviceOverride)
            ? settings.SecondaryOutputDeviceIds
            : null;
        var ambientBedPath = item.DisableAmbientBed
            ? null
            : (!string.IsNullOrWhiteSpace(item.AmbientBedPath) ? item.AmbientBedPath : settings.TtsAmbientBedPath);
        var ambientBedVol01 = item.DisableAmbientBed
            ? 0f
            : Math.Clamp((!string.IsNullOrWhiteSpace(item.AmbientBedPath) ? item.AmbientBedVolumePercent : settings.TtsAmbientBedVolumePercent) / 100f, 0f, 1f);
        var startedAt = _clock.UtcNow;

        try
        {
            var baseEffects = settings.Effects ?? new AudioEffectSettings();
            var effectiveEffects = item.EffectOverride.HasValue
                ? new AudioEffectSettings
                {
                    Type = item.EffectOverride.Value,
                    MixPercent = baseEffects.MixPercent,
                    EchoDelayMs = baseEffects.EchoDelayMs,
                    EchoFeedbackPercent = baseEffects.EchoFeedbackPercent
                }
                : baseEffects;

            var segments = new List<AudioPlaybackSegment>();
            bool hasPreJingle = !string.IsNullOrWhiteSpace(item.PreJinglePath) && _playerService.FileExists(item.PreJinglePath);
            if (hasPreJingle)
            {
                segments.Add(new AudioPlaybackSegment(item.PreJinglePath!, volume01));
            }

            var repeats = Math.Max(1, item.RepeatCount);
            bool primaryIsTts = item.IsTts || IsSynthesizedTtsPath(item.FilePath);
            bool secondaryIsTts = item.IsTts || IsSynthesizedTtsPath(item.SecondaryFilePath);
            for (int i = 0; i < repeats; i++)
            {
                int repeatIndex = i;
                var progress = new Progress<double>(p =>
                {
                    PlaybackProgress = (repeatIndex + p) / repeats;
                    RaiseStatusChanged();
                });

                int preGapMs = i == 0 ? (hasPreJingle ? 150 : 0) : Math.Max(0, item.RepeatDelayMs);
                segments.Add(new AudioPlaybackSegment(
                    item.FilePath,
                    volume01,
                    Normalize: settings.NormalizeAnnouncements,
                    AutoTrimSilence: settings.AutoTrimSilence && !primaryIsTts,
                    Effects: effectiveEffects,
                    VoiceClarity: settings.VoiceClarityEnabled,
                    AmbientBedPath: ambientBedPath,
                    AmbientBedVolume01: ambientBedVol01,
                    PreSilenceMs: preGapMs,
                    Progress: progress));

                if (!string.IsNullOrWhiteSpace(item.SecondaryFilePath) && _playerService.FileExists(item.SecondaryFilePath))
                {
                    segments.Add(new AudioPlaybackSegment(
                        item.SecondaryFilePath,
                        volume01,
                        Normalize: settings.NormalizeAnnouncements,
                        AutoTrimSilence: settings.AutoTrimSilence && !secondaryIsTts,
                        Effects: effectiveEffects,
                        VoiceClarity: settings.VoiceClarityEnabled,
                        AmbientBedPath: ambientBedPath,
                        AmbientBedVolume01: ambientBedVol01,
                        PreSilenceMs: 400));
                }
            }

            if (!string.IsNullOrWhiteSpace(item.PostJinglePath) && _playerService.FileExists(item.PostJinglePath))
            {
                segments.Add(new AudioPlaybackSegment(item.PostJinglePath, volume01, PreSilenceMs: 150));
            }

            await _playerService.PlaySequenceAsync(segments, primaryDeviceId, ct, secondaryDevices);

            PlaybackProgress = 1.0;
            var elapsedMs = (int)(_clock.UtcNow - startedAt).TotalMilliseconds;
            await _historyStore.AddAsync(new AnnouncementHistoryEntry
            {
                TimestampUtc = startedAt,
                RuleId = item.RuleId,
                RuleName = item.RuleName,
                FilePath = item.FilePath,
                Status = AnnouncementHistoryStatus.Played,
                Message = item.IsManual ? "Manual play" : "Scheduled play",
                DurationMs = elapsedMs
            }, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            await _historyStore.AddAsync(new AnnouncementHistoryEntry
            {
                TimestampUtc = startedAt,
                RuleId = item.RuleId,
                RuleName = item.RuleName,
                FilePath = item.FilePath,
                Status = AnnouncementHistoryStatus.Cancelled,
                Message = "Cancelled"
            }, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to play announcement {File}", item.FilePath);
            _notificationService.ShowError("Çalma Hatası", $"{Path.GetFileName(item.FilePath)}: {ex.Message}");
            await _historyStore.AddAsync(new AnnouncementHistoryEntry
            {
                TimestampUtc = startedAt,
                RuleId = item.RuleId,
                RuleName = item.RuleName,
                FilePath = item.FilePath,
                Status = AnnouncementHistoryStatus.Error,
                Message = ex.Message
            }, CancellationToken.None);
        }
    }

    private async Task FadeInAndRestoreAsync(AudioSettings settings)
    {
        try
        {
            await TransitionToAsync(DuckingState.FadingIn);

            if (_activeMode == DuckingMode.MasterVolume && _masterOriginalVolume.HasValue)
            {
                var orig = _masterOriginalVolume.Value;
                var current = _sessionService.GetMasterVolume();
                bool manuallyChanged = settings.RespectManualVolumeChange && Math.Abs(current - _masterLastSetVolume) > 0.03f;

                if (!manuallyChanged)
                {
                    await RunFadeStepsAsync(settings.FadeInMs, settings.FadeCurve, t =>
                    {
                        var v = FadeMath.Interpolate(current, orig, t, settings.FadeCurve);
                        _sessionService.SetMasterVolume(v);
                    }, CancellationToken.None);
                }
                else
                {
                    _logger.LogInformation("Master volume was manually changed during ducking; skipping restore.");
                }
            }
            else
            {
                var restoreList = new List<(TrackedSession ts, float startVol)>();
                foreach (var kv in _trackedSessions)
                {
                    var ts = kv.Value;
                    var currentVol = _sessionService.GetSessionVolume(ts.SessionId);
                    if (!currentVol.HasValue)
                        continue; // Session closed

                    if (settings.RespectManualVolumeChange && Math.Abs(currentVol.Value - ts.LastSetVolume) > 0.03f)
                    {
                        _logger.LogInformation("Session {Proc} volume manually changed during ducking; skipping restore.", ts.ProcessName);
                        continue;
                    }

                    restoreList.Add((ts, currentVol.Value));
                }

                if (restoreList.Count > 0)
                {
                    await RunFadeStepsAsync(settings.FadeInMs, settings.FadeCurve, t =>
                    {
                        foreach (var (ts, startVol) in restoreList)
                        {
                            var v = FadeMath.Interpolate(startVol, ts.OriginalVolume, t, settings.FadeCurve);
                            _sessionService.SetSessionVolume(ts.SessionId, v);
                        }
                    }, CancellationToken.None);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during fade-in restore; attempting direct restore.");
            RestoreImmediatelySync();
        }
        finally
        {
            _trackedSessions.Clear();
            _masterOriginalVolume = null;
            _masterOriginalMuted = null;
            _isDucked = false;
            await _recoveryStore.ClearAsync(CancellationToken.None);
        }
    }

    private void OnNewSessionDetected(object? sender, AudioSessionInfo session)
    {
        if (!_isDucked || _activeMode != DuckingMode.PerApplication || session.IsCurrentProcess)
            return;

        var settings = _currentSettings;
        if (settings.UseWhitelist)
        {
            if (!settings.WhitelistedProcesses.Any(w => string.Equals(w, session.ProcessName, StringComparison.OrdinalIgnoreCase)))
                return;
        }
        else
        {
            if (settings.ExcludedProcesses.Any(e => string.Equals(e, session.ProcessName, StringComparison.OrdinalIgnoreCase)))
                return;
        }

        if (_trackedSessions.ContainsKey(session.SessionId))
            return;

        var targetVol = FadeMath.ComputeTargetVolume(session.Volume, settings.DuckLevelMode, _activeDuckLevelPercent);
        var tracked = new TrackedSession
        {
            SessionId = session.SessionId,
            ProcessId = session.ProcessId,
            ProcessName = session.ProcessName,
            OriginalVolume = session.Volume,
            OriginalMuted = session.IsMuted,
            LastSetVolume = targetVol,
            TargetVolume = targetVol
        };

        if (_trackedSessions.TryAdd(session.SessionId, tracked))
        {
            _sessionService.SetSessionVolume(session.SessionId, targetVol);
            _ = SaveRecoveryStateAsync();
            _logger.LogDebug("Ducked newly detected session {Proc} ({Id}) to {Vol:P0}", session.ProcessName, session.SessionId, targetVol);
        }
    }

    private async Task SaveRecoveryStateAsync()
    {
        var state = new DuckingRecoveryState
        {
            SavedAtUtc = _clock.UtcNow,
            Mode = _activeMode,
            MasterOriginalVolume = _masterOriginalVolume,
            MasterOriginalMuted = _masterOriginalMuted,
            Sessions = _trackedSessions.Values.Select(s => new SessionRecoveryEntry
            {
                SessionId = s.SessionId,
                ProcessId = s.ProcessId,
                ProcessName = s.ProcessName,
                OriginalVolume = s.OriginalVolume,
                OriginalMuted = s.OriginalMuted
            }).ToList()
        };

        await _recoveryStore.SaveAsync(state, CancellationToken.None);
    }

    private async Task RunFadeStepsAsync(int durationMs, FadeCurve curve, Action<double> applyStep, CancellationToken ct)
    {
        if (durationMs <= 0)
        {
            applyStep(1.0);
            return;
        }

        const int stepMs = 20;
        int steps = Math.Max(1, durationMs / stepMs);
        for (int i = 1; i <= steps; i++)
        {
            ct.ThrowIfCancellationRequested();
            double progress = (double)i / steps;
            applyStep(progress);
            if (i < steps)
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(stepMs), ct);
        }
        applyStep(1.0);
    }

    private Task TransitionToAsync(DuckingState nextState)
    {
        State = nextState;
        RaiseStatusChanged();
        return Task.CompletedTask;
    }

    private static bool IsSynthesizedTtsPath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var name = Path.GetFileName(filePath);
        return name.StartsWith("quick_tts_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("remote_tts_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("tts_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("closing_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("class_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("emergency_tts", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("gymann_preview_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("gymann_voice_test_", StringComparison.OrdinalIgnoreCase);
    }

    private void RaiseStatusChanged() => StatusChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _sessionService.NewSessionDetected -= OnNewSessionDetected;
        RestoreImmediatelySync();
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
