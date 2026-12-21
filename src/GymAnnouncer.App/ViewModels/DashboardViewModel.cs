using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Audio;
using GymAnnouncer.Infrastructure.Storage;

namespace GymAnnouncer.App.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly AnnouncementSchedulerService _scheduler;
    private readonly DuckingEngine _duckingEngine;
    private readonly IAudioSessionService _audioSessionService;
    private readonly ISettingsStore _settingsStore;
    private readonly ITtsService _ttsService;
    private readonly PushToTalkService _pushToTalkService;
    private readonly INotificationService _notificationService;
    private readonly IExternalNotificationService? _externalNotificationService;
    private readonly IMediaTransportService? _mediaTransportService;
    private readonly WorkoutTimerService? _workoutTimer;
    private readonly DispatcherTimer _uiTimer;
    private AppSettings _settings = new();
    private DateTimeOffset? _silenceStartedUtc;
    private bool _silenceNotified;
    private int _mediaPollCounter;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private string _statusTitle = string.Empty;
    [ObservableProperty] private string _statusSubtitle = string.Empty;

    [ObservableProperty] private string _nextRuleName = string.Empty;
    [ObservableProperty] private string _nextCountdownText = string.Empty;

    [ObservableProperty] private bool _isPlayingNow;
    [ObservableProperty] private string _currentRuleName = string.Empty;
    [ObservableProperty] private string _currentFileName = string.Empty;
    [ObservableProperty] private double _playbackProgress;
    [ObservableProperty] private string _duckingStatusBanner = string.Empty;

    [ObservableProperty] private float _announcementPeakLevel;
    [ObservableProperty] private float _otherAudioPeakLevel;
    [ObservableProperty] private bool _isPushToTalkActive;
    [ObservableProperty] private string _quickTtsText = string.Empty;
    [ObservableProperty] private string _newTemplateTitle = string.Empty;
    [ObservableProperty] private bool _isSilenceAlertVisible;
    [ObservableProperty] private bool _isEmergencyActive;
    [ObservableProperty] private string _currentMediaTitle = string.Empty;
    [ObservableProperty] private bool _isWorkoutRunning;
    [ObservableProperty] private string _workoutStatusText = string.Empty;
    [ObservableProperty] private int _workoutWorkSec = 40;
    [ObservableProperty] private int _workoutRestSec = 20;
    [ObservableProperty] private int _workoutRounds = 8;

    public ObservableCollection<TtsTemplateItem> TtsTemplates { get; } = new();
    public ObservableCollection<TimelineItem> TodayTimeline { get; } = new();
    public LocalizationService Loc => LocalizationService.Instance;

    public DashboardViewModel(
        AnnouncementSchedulerService scheduler,
        DuckingEngine duckingEngine,
        IAudioSessionService audioSessionService,
        ISettingsStore settingsStore,
        ITtsService ttsService,
        PushToTalkService pushToTalkService,
        INotificationService notificationService,
        IExternalNotificationService? externalNotificationService = null,
        IMediaTransportService? mediaTransportService = null,
        WorkoutTimerService? workoutTimer = null)
    {
        _scheduler = scheduler;
        _duckingEngine = duckingEngine;
        _audioSessionService = audioSessionService;
        _settingsStore = settingsStore;
        _ttsService = ttsService;
        _pushToTalkService = pushToTalkService;
        _notificationService = notificationService;
        _externalNotificationService = externalNotificationService;
        _mediaTransportService = mediaTransportService;
        _workoutTimer = workoutTimer;

        _scheduler.ScheduleUpdated += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshAll);
        _duckingEngine.StatusChanged += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshPlaybackState);
        if (_workoutTimer != null)
        {
            _workoutTimer.StateChanged += (_, st) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                IsWorkoutRunning = st.IsRunning;
                WorkoutStatusText = st.IsRunning
                    ? $"{st.Phase} • {st.CurrentRound}/{st.TotalRounds} ({st.RemainingSeconds}s)"
                    : (st.Phase == WorkoutPhase.Finished ? "HIIT Tamamlandı!" : string.Empty);
            });
        }

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _uiTimer.Tick += (_, _) => OnUiTick();
        _uiTimer.Start();
    }

    public void LoadSettings(AppSettings settings)
    {
        _settings = settings;
        WorkoutWorkSec = settings.WorkoutTimer.WorkSeconds;
        WorkoutRestSec = settings.WorkoutTimer.RestSeconds;
        WorkoutRounds = settings.WorkoutTimer.Rounds;
        TtsTemplates.Clear();
        foreach (var t in settings.TtsTemplates)
            TtsTemplates.Add(t);
        RefreshAll();
    }

    public void RefreshAll()
    {
        IsRunning = _scheduler.IsRunning;
        IsPaused = _scheduler.IsPaused;

        if (!IsRunning)
            StatusTitle = Loc["StatusStopped"];
        else if (IsPaused)
            StatusTitle = Loc["StatusPaused"];
        else
            StatusTitle = Loc["StatusRunning"];

        if (IsPaused && _scheduler.PauseUntilUtc.HasValue)
        {
            var rem = _scheduler.PauseUntilUtc.Value - DateTimeOffset.UtcNow;
            StatusSubtitle = rem > TimeSpan.Zero
                ? $"{(int)rem.TotalMinutes} dk {rem.Seconds} sn"
                : string.Empty;
        }
        else
        {
            StatusSubtitle = _settings.GetActiveProfile().Name;
        }

        RefreshNextAnnouncement();
        RefreshTimeline();
        RefreshPlaybackState();
    }

    private void OnUiTick()
    {
        RefreshNextAnnouncement();
        // Update VU meters & silence watchdog
        try
        {
            AnnouncementPeakLevel = _audioSessionService.GetCurrentProcessPeakLevel();
            OtherAudioPeakLevel = _audioSessionService.GetMasterPeakLevel();

            var profile = _settings.GetActiveProfile();
            if (profile.AudioSettings.SilenceAlertEnabled &&
                ScheduleCalculator.IsWithinOperatingHours(DateTimeOffset.Now, profile.OperatingHours))
            {
                if (OtherAudioPeakLevel < 0.001f && !IsPlayingNow)
                {
                    _silenceStartedUtc ??= DateTimeOffset.UtcNow;
                    var elapsedMin = (DateTimeOffset.UtcNow - _silenceStartedUtc.Value).TotalMinutes;
                    if (elapsedMin >= Math.Max(1, profile.AudioSettings.SilenceAlertMinutes))
                    {
                        IsSilenceAlertVisible = true;
                        if (!_silenceNotified)
                        {
                            _silenceNotified = true;
                            _notificationService.ShowWarning("Müzik Kesintisi Uyarısı", "Salonda arka plan müziği algılanamıyor.");
                            if (_externalNotificationService != null && _settings.Notifications.NotifyOnSilenceAlert)
                                _ = _externalNotificationService.SendAlertAsync(_settings.Notifications, "Müzik Kesintisi Uyarısı", "Salonda arka plan müziği algılanamıyor.");
                        }
                    }
                }
                else
                {
                    _silenceStartedUtc = null;
                    _silenceNotified = false;
                    IsSilenceAlertVisible = false;
                }
            }
            else
            {
                _silenceStartedUtc = null;
                IsSilenceAlertVisible = false;
            }
        }
        catch { /* ignore */ }

        if (_mediaTransportService != null && ++_mediaPollCounter >= 12)
        {
            _mediaPollCounter = 0;
            _ = RefreshMediaTitleAsync();
        }
    }

    private async Task RefreshMediaTitleAsync()
    {
        if (_mediaTransportService == null) return;
        var title = await _mediaTransportService.GetCurrentMediaTitleAsync();
        CurrentMediaTitle = title ?? string.Empty;
    }

    private void RefreshNextAnnouncement()
    {
        var (rule, nextTime) = _scheduler.GetNextScheduled();
        if (rule == null || !nextTime.HasValue)
        {
            NextRuleName = Loc["NoUpcoming"];
            NextCountdownText = "--:--";
            return;
        }

        NextRuleName = rule.Name;
        var diff = nextTime.Value - DateTimeOffset.Now;
        if (diff <= TimeSpan.Zero)
        {
            NextCountdownText = "00:00";
        }
        else if (diff.TotalHours >= 1)
        {
            NextCountdownText = $"{(int)diff.TotalHours} sa {diff.Minutes} dk {diff.Seconds} sn";
        }
        else
        {
            NextCountdownText = $"{diff.Minutes} dk {diff.Seconds:D2} sn";
        }
    }

    private void RefreshPlaybackState()
    {
        var state = _duckingEngine.State;
        IsPlayingNow = state != DuckingState.Idle;
        CurrentRuleName = _duckingEngine.CurrentRuleName ?? string.Empty;
        CurrentFileName = _duckingEngine.CurrentFileName ?? string.Empty;
        PlaybackProgress = _duckingEngine.PlaybackProgress;

        if (IsPlayingNow)
        {
            var duckPct = _duckingEngine.CurrentDuckPercent;
            DuckingStatusBanner = duckPct < 100
                ? $"Müzik %{duckPct}'e kısıldı • {state}"
                : $"{state}";
        }
        else
        {
            DuckingStatusBanner = string.Empty;
        }
    }

    private void RefreshTimeline()
    {
        TodayTimeline.Clear();
        foreach (var item in _scheduler.GetTodayTimeline().Where(i => !i.IsPast).Take(20))
        {
            TodayTimeline.Add(item);
        }
    }

    [RelayCommand]
    private void TogglePower()
    {
        if (!_scheduler.IsRunning)
            _scheduler.Start();
        else if (_scheduler.IsPaused)
            _scheduler.Resume();
        else
            _scheduler.Stop();
        RefreshAll();
    }

    [RelayCommand]
    private async Task PlayNextNowAsync()
    {
        var (nextRule, _) = _scheduler.GetNextScheduled();
        var rule = nextRule ?? _settings.GetActiveProfile().Rules.FirstOrDefault(r => r.IsEnabled);
        if (rule != null)
        {
            await _scheduler.PlayRuleNowAsync(rule);
        }
    }

    [RelayCommand]
    private void Pause15Minutes()
    {
        _scheduler.PauseFor(TimeSpan.FromMinutes(15));
        RefreshAll();
    }

    [RelayCommand]
    private void Pause1Hour()
    {
        _scheduler.PauseFor(TimeSpan.FromHours(1));
        RefreshAll();
    }

    [RelayCommand]
    private void CloseToday()
    {
        _scheduler.PauseUntilEndOfDay();
        RefreshAll();
    }

    [RelayCommand]
    private void Resume()
    {
        _scheduler.Resume();
        RefreshAll();
    }

    [RelayCommand]
    private void CancelCurrentAnnouncement()
    {
        _duckingEngine.CancelAll();
        RefreshPlaybackState();
    }

    [RelayCommand]
    private async Task TogglePushToTalkAsync()
    {
        if (IsPushToTalkActive)
        {
            IsPushToTalkActive = false;
            await _pushToTalkService.StopAsync();
        }
        else
        {
            IsPushToTalkActive = true;
            await _pushToTalkService.StartAsync(_settings.GetActiveProfile().AudioSettings);
        }
    }

    [RelayCommand]
    private async Task SpeakQuickTtsAsync()
    {
        if (string.IsNullOrWhiteSpace(QuickTtsText)) return;
        var text = QuickTtsText.Trim();
        QuickTtsText = string.Empty;
        await SpeakTtsInternalAsync(text, "Anlık Metin Anonsu");
    }

    [RelayCommand]
    private async Task SpeakTemplateAsync(TtsTemplateItem? template)
    {
        if (template == null || string.IsNullOrWhiteSpace(template.Text)) return;
        await SpeakTtsInternalAsync(template.Text, template.Title);
    }

    [RelayCommand]
    private async Task SaveQuickTtsAsTemplateAsync()
    {
        if (string.IsNullOrWhiteSpace(QuickTtsText)) return;
        var text = QuickTtsText.Trim();
        var title = string.IsNullOrWhiteSpace(NewTemplateTitle)
            ? (text.Length > 22 ? text[..22] + "…" : text)
            : NewTemplateTitle.Trim();

        var item = new TtsTemplateItem { Title = title, Text = text };
        _settings.TtsTemplates.Add(item);
        TtsTemplates.Add(item);
        NewTemplateTitle = string.Empty;
        await _settingsStore.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task DeleteTtsTemplateAsync(TtsTemplateItem? template)
    {
        if (template == null) return;
        _settings.TtsTemplates.RemoveAll(t => t.Id == template.Id);
        TtsTemplates.Remove(template);
        await _settingsStore.SaveAsync(_settings);
    }

    private async Task SpeakTtsInternalAsync(string text, string ruleName)
    {
        var resolved = TtsTemplateResolver.Resolve(text, _settings, DateTimeOffset.Now);
        var wavPath = Path.Combine(AppPaths.AudioLibraryDirectory, $"quick_tts_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.wav");
        var actualPath = await _ttsService.SynthesizeToWavAsync(resolved, wavPath, voiceName: _settings.TtsVoiceName, rate: _settings.TtsRate);
        await _duckingEngine.EnqueueAsync(new AnnouncementRequest
        {
            RuleName = ruleName,
            FilePath = actualPath,
            IsManual = true,
            IsTts = true
        }, _settings.GetActiveProfile().AudioSettings);
    }

    [RelayCommand]
    private async Task ToggleEmergencyAsync()
    {
        if (_duckingEngine.IsEmergencyActive)
        {
            _duckingEngine.StopEmergency();
            IsEmergencyActive = false;
            return;
        }

        var audioPath = _settings.EmergencyAudioPath;
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
        {
            var emergencyText = !string.IsNullOrWhiteSpace(_settings.EmergencyTtsText)
                ? _settings.EmergencyTtsText
                : "Dikkat! Acil durum anonsu. Lütfen en yakın acil çıkış kapılarını kullanarak salonu sakin bir şekilde terk ediniz.";
            var wav = Path.Combine(AppPaths.AudioLibraryDirectory, "emergency_tts.wav");
            audioPath = await _ttsService.SynthesizeToWavAsync(emergencyText, wav, _settings.TtsVoiceName, _settings.TtsRate);
        }

        IsEmergencyActive = true;
        if (_externalNotificationService != null && _settings.Notifications.NotifyOnEmergency)
            _ = _externalNotificationService.SendAlertAsync(_settings.Notifications, "ACİL DURUM ANONSU", "Salon acil durum anonsu tetiklendi.");

        _ = _duckingEngine.TriggerEmergencyAsync(audioPath, _settings.GetActiveProfile().AudioSettings);
    }

    [RelayCommand]
    private async Task ToggleWorkoutTimerAsync()
    {
        if (_workoutTimer == null) return;
        if (_workoutTimer.IsRunning)
        {
            _workoutTimer.Stop();
            return;
        }

        _settings.WorkoutTimer.WorkSeconds = Math.Clamp(WorkoutWorkSec, 5, 600);
        _settings.WorkoutTimer.RestSeconds = Math.Clamp(WorkoutRestSec, 0, 300);
        _settings.WorkoutTimer.Rounds = Math.Clamp(WorkoutRounds, 1, 50);
        await _settingsStore.SaveAsync(_settings);
        _workoutTimer.Start(_settings.WorkoutTimer);
    }

    public void AdjustWorkoutWork(int delta) => WorkoutWorkSec = Math.Clamp(WorkoutWorkSec + delta, 5, 600);
    public void AdjustWorkoutRest(int delta) => WorkoutRestSec = Math.Clamp(WorkoutRestSec + delta, 0, 300);
    public void AdjustWorkoutRounds(int delta) => WorkoutRounds = Math.Clamp(WorkoutRounds + delta, 1, 50);

    [RelayCommand]
    private void StepWorkoutWork(string? deltaStr)
    {
        if (int.TryParse(deltaStr, out var d)) AdjustWorkoutWork(d);
    }

    [RelayCommand]
    private void StepWorkoutRest(string? deltaStr)
    {
        if (int.TryParse(deltaStr, out var d)) AdjustWorkoutRest(d);
    }

    [RelayCommand]
    private void StepWorkoutRounds(string? deltaStr)
    {
        if (int.TryParse(deltaStr, out var d)) AdjustWorkoutRounds(d);
    }

    public void Dispose()
    {
        _uiTimer.Stop();
    }
}
