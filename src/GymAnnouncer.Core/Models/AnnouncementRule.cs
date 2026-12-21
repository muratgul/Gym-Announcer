namespace GymAnnouncer.Core.Models;

public sealed class AnnouncementRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }

    public AudioSourceType SourceType { get; set; } = AudioSourceType.SingleFile;
    public List<string> AudioPaths { get; set; } = new();
    public FileSelectionMode SelectionMode { get; set; } = FileSelectionMode.Sequential;

    public ScheduleType ScheduleType { get; set; } = ScheduleType.Interval;
    public int IntervalMinutes { get; set; } = 30;
    public IntervalReference IntervalReference { get; set; } = IntervalReference.AlignToClock;
    public int JitterMinutes { get; set; } = 0;

    /// <summary>
    /// Stored as "HH:mm" strings for clean JSON serialization.
    /// </summary>
    public List<string> SpecificTimes { get; set; } = new();
    public DateTimeOffset? OneTimeDateTime { get; set; }

    public List<DayOfWeek> DaysOfWeek { get; set; } = new()
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
        DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    };

    /// <summary>
    /// Optional active window within a day ("HH:mm").
    /// </summary>
    public string? ActiveStartTime { get; set; }
    public string? ActiveEndTime { get; set; }

    /// <summary>
    /// Optional campaign date range ("yyyy-MM-dd").
    /// </summary>
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }

    public int RepeatCount { get; set; } = 1;
    public int RepeatDelayMs { get; set; } = 1000;
    public int Priority { get; set; } = 0;

    public int? VolumeOverride { get; set; }
    public int? DuckLevelOverride { get; set; }
    public AudioEffectType? EffectOverride { get; set; }
    public string? OutputDeviceOverride { get; set; }
    public bool? PauseMediaOverride { get; set; }

    public string? PreJinglePath { get; set; }
    public string? PostJinglePath { get; set; }
    public string? SecondaryAudioPath { get; set; }
    public string? AmbientBedPath { get; set; }
    public int AmbientBedVolumePercent { get; set; } = 15;
    public bool DisableAmbientBed { get; set; }
}
