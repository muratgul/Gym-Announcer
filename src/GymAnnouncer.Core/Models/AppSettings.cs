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

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public Guid ActiveProfileId { get; set; }
    public List<ProfileConfig> Profiles { get; set; } = new();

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
    public int TtsRate { get; set; } = 0;
    public string? TtsVoiceName { get; set; }
    public List<TtsTemplateItem> TtsTemplates { get; set; } = new();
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
