namespace GymAnnouncer.Core.Models;

public sealed class OperatingHoursConfig
{
    public bool Enabled { get; set; } = false;
    public string OpenTime { get; set; } = "07:00";
    public string CloseTime { get; set; } = "23:00";
    public List<DayOfWeek> OpenDays { get; set; } = new()
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
        DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    };
    public List<string> HolidayDates { get; set; } = new();
}

public sealed class ProfileAutoSwitchConfig
{
    public bool Enabled { get; set; }
    public List<DayOfWeek> DaysOfWeek { get; set; } = new();
    public string? StartTime { get; set; }
}

public sealed class ProfileConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Varsayılan";
    public AudioSettings AudioSettings { get; set; } = new();
    public OperatingHoursConfig OperatingHours { get; set; } = new();
    public List<AnnouncementRule> Rules { get; set; } = new();
    public ProfileAutoSwitchConfig? AutoSwitch { get; set; }
}

public sealed class TtsTemplateItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

public sealed class AudioLibraryItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string DisplayName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public double DurationSeconds { get; set; }
    public DateTimeOffset AddedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ClassScheduleItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ClassName { get; set; } = string.Empty;
    public string Instructor { get; set; } = string.Empty;
    public string Studio { get; set; } = string.Empty;
    public List<DayOfWeek> DaysOfWeek { get; set; } = new()
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
        DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    };
    public string StartTime { get; set; } = "18:00";
    public int RemindMinutesBefore { get; set; } = 10;
    public bool IsEnabled { get; set; } = true;
    public string? CustomAudioPath { get; set; }
}

public sealed class NotificationConfig
{
    public string? TelegramBotToken { get; set; }
    public string? TelegramChatId { get; set; }
    public string? DiscordWebhookUrl { get; set; }
    public bool NotifyOnSilenceAlert { get; set; } = true;
    public bool NotifyOnMissingAudio { get; set; } = true;
    public bool NotifyOnEmergency { get; set; } = true;
}

public sealed class BranchSyncConfig
{
    public bool Enabled { get; set; } = false;
    public string ManifestSource { get; set; } = string.Empty;
    public int SyncIntervalMinutes { get; set; } = 30;
    public DateTimeOffset? LastSyncUtc { get; set; }
}

public sealed class WorkoutTimerConfig
{
    public int PrepareSeconds { get; set; } = 10;
    public int WorkSeconds { get; set; } = 40;
    public int RestSeconds { get; set; } = 20;
    public int Rounds { get; set; } = 8;
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public Guid ActiveProfileId { get; set; }
    public List<ProfileConfig> Profiles { get; set; } = new();

    public string GymName { get; set; } = "GymAnnouncer";
    public string Language { get; set; } = "tr";
    public AppThemeMode Theme { get; set; } = AppThemeMode.System;
    public AppAccentColor AccentColor { get; set; } = AppAccentColor.Blue;
    public bool ReducedMotion { get; set; } = false;

    public bool AutoStartWithWindows { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = true;
    public bool CopyFilesToLibrary { get; set; } = false;
    public MissedAnnouncementPolicy MissedPolicy { get; set; } = MissedAnnouncementPolicy.Skip;

    public string? PinHash { get; set; }
    public bool KioskMode { get; set; } = false;
    public bool WebControlEnabled { get; set; } = false;
    public int WebControlPort { get; set; } = 5080;
    public string? WebControlPin { get; set; }
    public string? WebControlApiToken { get; set; }
    public int TtsRate { get; set; } = 0;
    public string? TtsVoiceName { get; set; }
    public List<TtsTemplateItem> TtsTemplates { get; set; } = new();
    public List<ClassScheduleItem> ClassSchedules { get; set; } = new();
    public NotificationConfig Notifications { get; set; } = new();
    public BranchSyncConfig BranchSync { get; set; } = new();
    public WorkoutTimerConfig WorkoutTimer { get; set; } = new();
    public string? EmergencyAudioPath { get; set; }
    public string? EmergencyTtsText { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }
    public List<AudioLibraryItem> LibraryFiles { get; set; } = new();

    public ProfileConfig GetActiveProfile()
    {
        var profile = Profiles.FirstOrDefault(p => p.Id == ActiveProfileId);
        if (profile != null) return profile;

        if (Profiles.Count > 0)
        {
            ActiveProfileId = Profiles[0].Id;
            return Profiles[0];
        }

        var defaultProfile = new ProfileConfig();
        Profiles.Add(defaultProfile);
        ActiveProfileId = defaultProfile.Id;
        return defaultProfile;
    }
}
