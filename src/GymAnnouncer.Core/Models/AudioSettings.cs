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
    public List<string> SecondaryOutputDeviceIds { get; set; } = new();
    public bool PauseMediaInsteadOfDuck { get; set; } = false;
    public string? TtsAmbientBedPath { get; set; }
    public int TtsAmbientBedVolumePercent { get; set; } = 15;
    public List<VolumeCurvePoint> VolumeCurve { get; set; } = new();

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

    public (int AnnouncementVolumePercent, int DuckLevelPercent) GetEffectiveLevels(TimeOnly now)
    {
        foreach (var point in VolumeCurve)
        {
            if (TimeOnly.TryParse(point.StartTime, out var start) &&
                TimeOnly.TryParse(point.EndTime, out var end))
            {
                bool inRange = start <= end
                    ? now >= start && now < end
                    : now >= start || now < end;
                if (inRange)
                {
                    return (
                        Math.Clamp(point.AnnouncementVolumePercent, 0, 100),
                        Math.Clamp(point.DuckLevelPercent, 0, 100));
                }
            }
        }
        return (AnnouncementVolumePercent, DuckLevelPercent);
    }
}

public sealed class VolumeCurvePoint
{
    public string StartTime { get; set; } = "17:00";
    public string EndTime { get; set; } = "21:00";
    public int AnnouncementVolumePercent { get; set; } = 95;
    public int DuckLevelPercent { get; set; } = 15;
}

public sealed class AudioEffectSettings
{
    public AudioEffectType Type { get; set; } = AudioEffectType.None;
    public int MixPercent { get; set; } = 35;
    public int EchoDelayMs { get; set; } = 280;
    public int EchoFeedbackPercent { get; set; } = 35;
}
