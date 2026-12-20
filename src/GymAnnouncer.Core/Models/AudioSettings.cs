namespace GymAnnouncer.Core.Models;

public sealed class AudioSettings
{
    public DuckingMode DuckingMode { get; set; } = DuckingMode.PerApplication;
    public DuckLevelMode DuckLevelMode { get; set; } = DuckLevelMode.AbsolutePercentage;
    public int DuckLevelPercent { get; set; } = 20;

    public int FadeOutMs { get; set; } = 800;
    public int FadeInMs { get; set; } = 1000;
    public int PreDelayMs { get; set; } = 200;
    public int PostDelayMs { get; set; } = 300;
    public FadeCurve FadeCurve { get; set; } = FadeCurve.EaseInOut;

    public int AnnouncementVolumePercent { get; set; } = 90;
    public bool NormalizeAnnouncements { get; set; } = false;

    public string? OutputDeviceId { get; set; }

    public List<string> ExcludedProcesses { get; set; } = new() { "System", "Idle" };
    public bool UseWhitelist { get; set; } = false;
    public List<string> WhitelistedProcesses { get; set; } = new();

    public bool RespectManualVolumeChange { get; set; } = true;
    public bool SkipDuckingIfNoAudioPlaying { get; set; } = true;
    public int QueueMergeGapThresholdMs { get; set; } = 3000;
    public bool AutoTrimSilence { get; set; } = false;
    public bool VoiceClarityEnabled { get; set; } = false;
    public bool SilenceAlertEnabled { get; set; } = false;
    public int SilenceAlertMinutes { get; set; } = 5;

    public AudioEffectSettings Effects { get; set; } = new();
}

public sealed class AudioEffectSettings
{
    public AudioEffectType Type { get; set; } = AudioEffectType.None;
    public int MixPercent { get; set; } = 35;
    public int EchoDelayMs { get; set; } = 280;
    public int EchoFeedbackPercent { get; set; } = 35;
}
