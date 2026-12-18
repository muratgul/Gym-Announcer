using Xunit;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;

namespace GymAnnouncer.Tests;

public class ScheduleCalculatorTests
{
    [Fact]
    public void Interval_AlignToClock_AlignsToNextSlot()
    {
        var rule = new AnnouncementRule
        {
            IsEnabled = true,
            ScheduleType = ScheduleType.Interval,
            IntervalMinutes = 30,
            IntervalReference = IntervalReference.AlignToClock
        };

        var now = new DateTimeOffset(2026, 5, 10, 10, 12, 0, TimeSpan.FromHours(3));
        var next = ScheduleCalculator.GetNextOccurrence(rule, now, now, null, null);

        Assert.NotNull(next);
        Assert.Equal(10, next.Value.Hour);
        Assert.Equal(30, next.Value.Minute);
    }

    [Fact]
    public void Interval_FromAppStart_StepsFromStart()
    {
        var rule = new AnnouncementRule
        {
            IsEnabled = true,
            ScheduleType = ScheduleType.Interval,
            IntervalMinutes = 20,
            IntervalReference = IntervalReference.FromAppStart
        };

        var start = new DateTimeOffset(2026, 5, 10, 9, 5, 0, TimeSpan.FromHours(3));
        var now = new DateTimeOffset(2026, 5, 10, 9, 26, 0, TimeSpan.FromHours(3));
        var next = ScheduleCalculator.GetNextOccurrence(rule, now, start, null, null);

        Assert.NotNull(next);
        Assert.Equal(9, next.Value.Hour);
        Assert.Equal(45, next.Value.Minute);
    }

    [Fact]
    public void SpecificTimes_SkipsDisabledDaysAndFindsNext()
    {
        var rule = new AnnouncementRule
        {
            IsEnabled = true,
            ScheduleType = ScheduleType.SpecificTimes,
            SpecificTimes = new List<string> { "09:00", "18:00" },
            DaysOfWeek = new List<DayOfWeek> { DayOfWeek.Monday }
        };

        // Sunday 2026-05-10
        var sunday = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.FromHours(3));
        var next = ScheduleCalculator.GetNextOccurrence(rule, sunday, sunday, null, null);

        Assert.NotNull(next);
        Assert.Equal(DayOfWeek.Monday, next.Value.DayOfWeek);
        Assert.Equal(9, next.Value.Hour);
        Assert.Equal(0, next.Value.Minute);
    }

    [Fact]
    public void OperatingHours_FiltersOutClosedHours()
    {
        var hours = new OperatingHoursConfig
        {
            Enabled = true,
            OpenTime = "09:00",
            CloseTime = "22:00",
            OpenDays = new List<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday }
        };

        var monday8am = new DateTimeOffset(2026, 5, 11, 8, 30, 0, TimeSpan.FromHours(3));
        var monday10am = new DateTimeOffset(2026, 5, 11, 10, 0, 0, TimeSpan.FromHours(3));

        Assert.False(ScheduleCalculator.IsWithinOperatingHours(monday8am, hours));
        Assert.True(ScheduleCalculator.IsWithinOperatingHours(monday10am, hours));
    }

    [Fact]
    public void ActiveWindow_And_DateRange_Respected()
    {
        var rule = new AnnouncementRule
        {
            IsEnabled = true,
            ScheduleType = ScheduleType.Interval,
            IntervalMinutes = 30,
            IntervalReference = IntervalReference.AlignToClock,
            ActiveStartTime = "10:00",
            ActiveEndTime = "12:00",
            StartDate = "2026-05-15",
            EndDate = "2026-05-20"
        };

        var beforeCampaign = new DateTimeOffset(2026, 5, 10, 10, 15, 0, TimeSpan.FromHours(3));
        var next = ScheduleCalculator.GetNextOccurrence(rule, beforeCampaign, beforeCampaign, null, null);

        Assert.NotNull(next);
        Assert.Equal(2026, next.Value.Year);
        Assert.Equal(5, next.Value.Month);
        Assert.Equal(15, next.Value.Day);
        Assert.Equal(10, next.Value.Hour);
        Assert.Equal(0, next.Value.Minute);
    }

    [Fact]
    public void HolidayDates_DisablesOperatingHours()
    {
        var hours = new OperatingHoursConfig
        {
            Enabled = true,
            OpenTime = "08:00",
            CloseTime = "22:00",
            HolidayDates = new List<string> { "2026-05-19" }
        };

        var holiday = new DateTimeOffset(2026, 5, 19, 12, 0, 0, TimeSpan.FromHours(3));
        var normal = new DateTimeOffset(2026, 5, 20, 12, 0, 0, TimeSpan.FromHours(3));

        Assert.False(ScheduleCalculator.IsWithinOperatingHours(holiday, hours));
        Assert.True(ScheduleCalculator.IsWithinOperatingHours(normal, hours));
    }
}
