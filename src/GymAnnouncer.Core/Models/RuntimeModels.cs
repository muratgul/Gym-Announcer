namespace GymAnnouncer.Core.Models;

public sealed class AudioSessionInfo
{
    public string SessionId { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public float Volume { get; init; }
    public bool IsMuted { get; init; }
    public float PeakLevel { get; init; }
    public bool IsActiveAudio { get; init; }
    public bool IsCurrentProcess { get; init; }
}

public sealed class AudioDeviceInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
}

public sealed class SessionRecoveryEntry
{
    public string SessionId { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public float OriginalVolume { get; set; }
    public bool OriginalMuted { get; set; }
}

public sealed class DuckingRecoveryState
{
    public DateTimeOffset SavedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DuckingMode Mode { get; set; }
    public float? MasterOriginalVolume { get; set; }
    public bool? MasterOriginalMuted { get; set; }
    public List<SessionRecoveryEntry> Sessions { get; set; } = new();
}

public sealed class AnnouncementHistoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid? RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public AnnouncementHistoryStatus Status { get; set; }
    public string Message { get; set; } = string.Empty;
    public int DurationMs { get; set; }
}

public sealed class AnnouncementRequest
{
    public Guid? RuleId { get; init; }
    public string RuleName { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public string? PreJinglePath { get; init; }
    public string? PostJinglePath { get; init; }
    public int RepeatCount { get; init; } = 1;
    public int RepeatDelayMs { get; init; } = 1000;
    public int Priority { get; init; } = 0;
    public int? VolumeOverride { get; init; }
    public int? DuckLevelOverride { get; init; }
    public AudioEffectType? EffectOverride { get; init; }
    public string? OutputDeviceOverride { get; init; }
    public bool? PauseMediaOverride { get; init; }
    public string? AmbientBedPath { get; init; }
    public int AmbientBedVolumePercent { get; init; } = 15;
    public bool DisableAmbientBed { get; init; }
    public bool IsEmergency { get; init; }
    public string? SecondaryFilePath { get; init; }
    public bool IsManual { get; init; }
    public bool IsTts { get; init; }
}

public sealed class TimelineItem
{
    public Guid RuleId { get; init; }
    public string RuleName { get; init; } = string.Empty;
    public DateTimeOffset ScheduledLocalTime { get; init; }
    public bool IsPast { get; init; }
}

public sealed class EngineStatusSnapshot
{
    public bool IsRunning { get; init; }
    public bool IsPaused { get; init; }
    public DateTimeOffset? PauseUntilUtc { get; init; }
    public DuckingState DuckingState { get; init; }
    public string? CurrentRuleName { get; init; }
    public string? CurrentFileName { get; init; }
    public double PlaybackProgress { get; init; }
    public int CurrentDuckPercent { get; init; }
    public int QueueCount { get; init; }
    public string? NextRuleName { get; init; }
    public DateTimeOffset? NextTriggerLocalTime { get; init; }
    public bool IsEmergencyActive { get; init; }
    public string? CurrentMediaTitle { get; init; }
}
