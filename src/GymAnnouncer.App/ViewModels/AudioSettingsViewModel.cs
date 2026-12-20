using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;

namespace GymAnnouncer.App.ViewModels;

public sealed partial class AudioSessionItemViewModel : ObservableObject
{
    private readonly Action<string, bool> _onExcludeChanged;

    public string ProcessName { get; }
    public string DisplayName { get; }
    public float Volume { get; }
    public float PeakLevel { get; }

    [ObservableProperty] private bool _isExcluded;

    public AudioSessionItemViewModel(AudioSessionInfo info, bool isExcluded, Action<string, bool> onExcludeChanged)
    {
        ProcessName = info.ProcessName;
        DisplayName = string.IsNullOrWhiteSpace(info.DisplayName) ? info.ProcessName : info.DisplayName;
        Volume = info.Volume;
        PeakLevel = info.PeakLevel;
        _isExcluded = isExcluded;
        _onExcludeChanged = onExcludeChanged;
    }

    partial void OnIsExcludedChanged(bool value) => _onExcludeChanged(ProcessName, value);
}

public sealed partial class AudioSettingsViewModel : ObservableObject
{
    private readonly IAudioSessionService _sessionService;
    private readonly DuckingEngine _duckingEngine;
    private readonly ISettingsStore _settingsStore;
    private readonly AnnouncementSchedulerService _scheduler;
    private AppSettings _settings = new();
    private bool _loading;

    public ObservableCollection<AudioDeviceInfo> OutputDevices { get; } = new();
    public ObservableCollection<AudioSessionItemViewModel> ActiveSessions { get; } = new();
    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty] private DuckingMode _duckingMode;
    [ObservableProperty] private DuckLevelMode _duckLevelMode;
    [ObservableProperty] private int _duckLevelPercent;
    [ObservableProperty] private int _fadeOutMs;
    [ObservableProperty] private int _fadeInMs;
    [ObservableProperty] private int _preDelayMs;
    [ObservableProperty] private int _postDelayMs;
    [ObservableProperty] private FadeCurve _fadeCurve;
    [ObservableProperty] private int _announcementVolumePercent;
    [ObservableProperty] private bool _normalizeAnnouncements;
    [ObservableProperty] private string? _selectedDeviceId;
    [ObservableProperty] private bool _useWhitelist;
    [ObservableProperty] private bool _respectManualVolumeChange;
    [ObservableProperty] private bool _skipDuckingIfNoAudioPlaying;
    [ObservableProperty] private bool _autoTrimSilence;
    [ObservableProperty] private bool _voiceClarityEnabled;
    [ObservableProperty] private bool _silenceAlertEnabled;
    [ObservableProperty] private int _silenceAlertMinutes = 5;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEffectSelected))]
    [NotifyPropertyChangedFor(nameof(IsEchoSelected))]
    private AudioEffectType _effectType = AudioEffectType.None;
    [ObservableProperty] private int _effectMixPercent = 35;
    [ObservableProperty] private int _echoDelayMs = 280;
    [ObservableProperty] private int _echoFeedbackPercent = 35;
    [ObservableProperty] private string _testStatusMessage = string.Empty;

    public bool HasEffectSelected => EffectType != AudioEffectType.None;
    public bool IsEchoSelected => EffectType == AudioEffectType.Echo;

    public AudioSettingsViewModel(
        IAudioSessionService sessionService,
        DuckingEngine duckingEngine,
        ISettingsStore settingsStore,
        AnnouncementSchedulerService scheduler)
    {
        _sessionService = sessionService;
        _duckingEngine = duckingEngine;
        _settingsStore = settingsStore;
        _scheduler = scheduler;
    }

    public void LoadSettings(AppSettings settings)
    {
        _loading = true;
        _settings = settings;
        var a = settings.GetActiveProfile().AudioSettings;

        DuckingMode = a.DuckingMode;
        DuckLevelMode = a.DuckLevelMode;
        DuckLevelPercent = a.DuckLevelPercent;
        FadeOutMs = a.FadeOutMs;
        FadeInMs = a.FadeInMs;
        PreDelayMs = a.PreDelayMs;
        PostDelayMs = a.PostDelayMs;
        FadeCurve = a.FadeCurve;
        AnnouncementVolumePercent = a.AnnouncementVolumePercent;
        NormalizeAnnouncements = a.NormalizeAnnouncements;
        SelectedDeviceId = a.OutputDeviceId;
        UseWhitelist = a.UseWhitelist;
        RespectManualVolumeChange = a.RespectManualVolumeChange;
        SkipDuckingIfNoAudioPlaying = a.SkipDuckingIfNoAudioPlaying;
        AutoTrimSilence = a.AutoTrimSilence;
        VoiceClarityEnabled = a.VoiceClarityEnabled;
        SilenceAlertEnabled = a.SilenceAlertEnabled;
        SilenceAlertMinutes = Math.Max(1, a.SilenceAlertMinutes);
        a.Effects ??= new AudioEffectSettings();
        EffectType = a.Effects.Type;
        EffectMixPercent = Math.Clamp(a.Effects.MixPercent, 0, 100);
        EchoDelayMs = Math.Clamp(a.Effects.EchoDelayMs, 50, 1500);
        EchoFeedbackPercent = Math.Clamp(a.Effects.EchoFeedbackPercent, 5, 80);
        _loading = false;

        RefreshDevices();
        RefreshSessions();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName == nameof(TestStatusMessage)) return;
        _ = SaveAudioSettingsAsync();
    }

    private async Task SaveAudioSettingsAsync()
    {
        var a = _settings.GetActiveProfile().AudioSettings;
        a.DuckingMode = DuckingMode;
        a.DuckLevelMode = DuckLevelMode;
        a.DuckLevelPercent = DuckLevelPercent;
        a.FadeOutMs = FadeOutMs;
        a.FadeInMs = FadeInMs;
        a.PreDelayMs = PreDelayMs;
        a.PostDelayMs = PostDelayMs;
        a.FadeCurve = FadeCurve;
        a.AnnouncementVolumePercent = AnnouncementVolumePercent;
        a.NormalizeAnnouncements = NormalizeAnnouncements;
        a.OutputDeviceId = string.IsNullOrWhiteSpace(SelectedDeviceId) ? null : SelectedDeviceId;
        a.UseWhitelist = UseWhitelist;
        a.RespectManualVolumeChange = RespectManualVolumeChange;
        a.SkipDuckingIfNoAudioPlaying = SkipDuckingIfNoAudioPlaying;
        a.AutoTrimSilence = AutoTrimSilence;
        a.VoiceClarityEnabled = VoiceClarityEnabled;
        a.SilenceAlertEnabled = SilenceAlertEnabled;
        a.SilenceAlertMinutes = Math.Max(1, SilenceAlertMinutes);
        a.Effects ??= new AudioEffectSettings();
        a.Effects.Type = EffectType;
        a.Effects.MixPercent = Math.Clamp(EffectMixPercent, 0, 100);
        a.Effects.EchoDelayMs = Math.Clamp(EchoDelayMs, 50, 1500);
        a.Effects.EchoFeedbackPercent = Math.Clamp(EchoFeedbackPercent, 5, 80);

        _scheduler.UpdateSettings(_settings);
        await _settingsStore.SaveAsync(_settings);
    }

    [RelayCommand]
    public void RefreshDevices()
    {
        OutputDevices.Clear();
        OutputDevices.Add(new AudioDeviceInfo { Id = string.Empty, Name = "Windows Varsayılanı", IsDefault = true });
        foreach (var d in _sessionService.GetOutputDevices())
        {
            OutputDevices.Add(d);
        }
        if (SelectedDeviceId == null) SelectedDeviceId = string.Empty;
    }

    [RelayCommand]
    public void RefreshSessions()
    {
        ActiveSessions.Clear();
        var a = _settings.GetActiveProfile().AudioSettings;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var s in _sessionService.GetSessions())
        {
            if (s.IsCurrentProcess || !seen.Add(s.ProcessName))
                continue;

            bool excluded = a.ExcludedProcesses.Contains(s.ProcessName, StringComparer.OrdinalIgnoreCase);
            ActiveSessions.Add(new AudioSessionItemViewModel(s, excluded, OnSessionExcludeToggled));
        }
    }

    private void OnSessionExcludeToggled(string processName, bool excluded)
    {
        var a = _settings.GetActiveProfile().AudioSettings;
        a.ExcludedProcesses.RemoveAll(p => string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));
        if (excluded)
            a.ExcludedProcesses.Add(processName);
        _ = SaveAudioSettingsAsync();
    }

    [RelayCommand]
    private async Task TestDuckingAsync()
    {
        // Find any configured audio file from rules, or generate a 1.5s gentle chime WAV in temp
        var firstFile = _settings.GetActiveProfile().Rules
            .SelectMany(r => r.AudioPaths)
            .FirstOrDefault(File.Exists);

        string testFile = firstFile ?? CreateTempTestToneWav();
        TestStatusMessage = "Test anonsu çalınıyor...";

        await _duckingEngine.EnqueueAsync(new AnnouncementRequest
        {
            RuleName = "Test Ducking",
            FilePath = testFile,
            IsManual = true
        }, _settings.GetActiveProfile().AudioSettings);

        TestStatusMessage = "Test tamamlandı.";
    }

    private static string CreateTempTestToneWav()
    {
        var path = Path.Combine(Path.GetTempPath(), "GymAnnouncer_TestTone.wav");
        if (File.Exists(path)) return path;

        // Generate 1.5s 440Hz/554Hz soft ding-dong WAV
        const int sampleRate = 44100;
        const int samples = (int)(sampleRate * 1.4);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        bw.Write("RIFF"u8.ToArray());
        bw.Write(36 + samples * 2);
        bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray());
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8.ToArray());
        bw.Write(samples * 2);

        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / sampleRate;
            double freq = t < 0.5 ? 523.25 : 659.25;
            double localT = t < 0.5 ? t : t - 0.5;
            double env = Math.Exp(-localT * 4.0) * 0.4;
            short sample = (short)(Math.Sin(2 * Math.PI * freq * localT) * env * short.MaxValue);
            bw.Write(sample);
        }

        return path;
    }
}
