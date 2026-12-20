using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using Xunit;

namespace GymAnnouncer.Tests;

public class NewFeaturesTests
{
    [Fact]
    public void TtsTemplateResolver_ReplacesAllPlaceholders()
    {
        var settings = new AppSettings
        {
            GymName = "FitLife Club",
            Language = "tr",
            Profiles = new List<ProfileConfig>
            {
                new()
                {
                    OperatingHours = new OperatingHoursConfig
                    {
                        Enabled = true,
                        CloseTime = "23:00"
                    }
                }
            }
        };
        settings.ActiveProfileId = settings.Profiles[0].Id;

        var now = new DateTimeOffset(2026, 12, 20, 22, 30, 0, TimeSpan.FromHours(3));
        var resolved = TtsTemplateResolver.Resolve(
            "Merhaba {salon_adi}, saat {saat}, kapanışa {kapanisa_kalan} dk kaldı.",
            settings,
            now);

        Assert.Contains("FitLife Club", resolved);
        Assert.Contains("22:30", resolved);
        Assert.Contains("30", resolved);
    }

    [Fact]
    public void IcsCalendarParser_ExtractsHolidaysAndClasses()
    {
        const string ics = """
            BEGIN:VCALENDAR
            VERSION:2.0
            BEGIN:VEVENT
            DTSTART;VALUE=DATE:20260101
            SUMMARY:Yılbaşı Tatili
            END:VEVENT
            BEGIN:VEVENT
            DTSTART:20261221T183000
            SUMMARY:Spinning Dersi
            LOCATION:Stüdyo A
            END:VEVENT
            END:VCALENDAR
            """;

        var result = IcsCalendarParser.Parse(ics);

        Assert.Contains("2026-01-01", result.HolidayDates);
        Assert.Contains("2026-12-21", result.HolidayDates);
        Assert.Single(result.ClassSchedules);
        Assert.Equal("Spinning Dersi", result.ClassSchedules[0].ClassName);
        Assert.Equal("Stüdyo A", result.ClassSchedules[0].Studio);
        Assert.Equal("18:30", result.ClassSchedules[0].StartTime);
    }

    [Fact]
    public void AnalyticsCalculator_ComputesCountsAndTopRules()
    {
        var entries = new List<AnnouncementHistoryEntry>
        {
            new() { RuleName = "Su İçme", Status = AnnouncementHistoryStatus.Played, DurationMs = 30000 },
            new() { RuleName = "Su İçme", Status = AnnouncementHistoryStatus.Played, DurationMs = 30000 },
            new() { RuleName = "Kapanış", Status = AnnouncementHistoryStatus.Skipped },
            new() { RuleName = "Bozuk", Status = AnnouncementHistoryStatus.Error }
        };

        var stats = AnalyticsCalculator.Compute(entries);

        Assert.Equal(4, stats.TotalEntries);
        Assert.Equal(2, stats.PlayedCount);
        Assert.Equal(1, stats.SkippedCount);
        Assert.Equal(1, stats.ErrorCount);
        Assert.Equal(1.0, stats.TotalAudioMinutes);
        Assert.Equal("Su İçme", stats.TopRules[0].RuleName);
        Assert.Equal(2, stats.TopRules[0].Count);
    }

    [Fact]
    public void AudioSettings_GetEffectiveLevels_RespectsPeakHourCurve()
    {
        var audio = new AudioSettings
        {
            AnnouncementVolumePercent = 80,
            DuckLevelPercent = 25,
            VolumeCurve = new List<VolumeCurvePoint>
            {
                new() { StartTime = "17:00", EndTime = "21:00", AnnouncementVolumePercent = 95, DuckLevelPercent = 10 }
            }
        };

        var morning = audio.GetEffectiveLevels(new TimeOnly(10, 0));
        Assert.Equal((80, 25), morning);

        var peak = audio.GetEffectiveLevels(new TimeOnly(18, 30));
        Assert.Equal((95, 10), peak);
    }

    [Fact]
    public async Task WorkoutTimerService_StartsAndStopsCleanly()
    {
        using var timer = new WorkoutTimerService();
        timer.Start(new WorkoutTimerConfig { PrepareSeconds = 0, WorkSeconds = 2, RestSeconds = 1, Rounds = 2 });
        await Task.Delay(50);

        Assert.True(timer.IsRunning);
        Assert.Equal(WorkoutPhase.Work, timer.Phase);
        Assert.Equal(1, timer.CurrentRound);

        timer.Stop();
        Assert.Equal(WorkoutPhase.Idle, timer.Phase);
    }
}
