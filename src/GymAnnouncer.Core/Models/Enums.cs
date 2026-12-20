namespace GymAnnouncer.Core.Models;

public enum DuckingMode
{
    PerApplication,
    MasterVolume
}

public enum DuckLevelMode
{
    AbsolutePercentage,
    ProportionalToCurrent
}

public enum FadeCurve
{
    Linear,
    EaseInOut
}

public enum ScheduleType
{
    Interval,
    SpecificTimes,
    OneTime
}

public enum IntervalReference
{
    FromAppStart,
    AlignToClock,
    FromLastAnnouncement
}

public enum FileSelectionMode
{
    Sequential,
    Random,
    ShuffleBag
}

public enum AudioSourceType
{
    SingleFile,
    MultipleFiles,
    Folder
}

public enum MissedAnnouncementPolicy
{
    Skip,
    PlayImmediately
}

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

public enum AppAccentColor
{
    Blue,
    Purple,
    Green,
    Orange,
    Red,
    Teal
}

public enum DuckingState
{
    Idle,
    PreDelay,
    FadingOut,
    Ducked,
    PlayingAnnouncement,
    PostDelay,
    FadingIn
}

public enum AnnouncementHistoryStatus
{
    Played,
    Skipped,
    Error,
    Cancelled
}

public enum AudioEffectType
{
    None,
    Echo,
    Reverb,
    Megaphone,
    Radio
}
