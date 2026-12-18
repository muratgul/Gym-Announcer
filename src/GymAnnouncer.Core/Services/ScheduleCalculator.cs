using System.Globalization;
using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Services;

public static class ScheduleCalculator
{
    public static bool TryParseTime(string? value, out TimeOnly time)
        => TimeOnly.TryParseExact(value?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)
           || TimeOnly.TryParse(value?.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static bool TryParseDate(string? value, out DateOnly date)
        => DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
           || DateOnly.TryParse(value?.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static bool IsWithinOperatingHours(DateTimeOffset localTime, OperatingHoursConfig? hours)
    {
        if (hours == null || !hours.Enabled)
            return true;

        var dateStr = DateOnly.FromDateTime(localTime.LocalDateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (hours.HolidayDates.Contains(dateStr, StringComparer.OrdinalIgnoreCase))
            return false;

        if (!TryParseTime(hours.OpenTime, out var open) || !TryParseTime(hours.CloseTime, out var close))
            return true;

        var time = TimeOnly.FromDateTime(localTime.LocalDateTime);
        var day = localTime.LocalDateTime.DayOfWeek;

        if (open <= close)
        {
            return hours.OpenDays.Contains(day) && time >= open && time <= close;
        }
        else
        {
            // Overnight operating hours (e.g. 08:00 - 02:00)
            if (time >= open)
                return hours.OpenDays.Contains(day);
            var prevDay = localTime.LocalDateTime.AddDays(-1).DayOfWeek;
            return hours.OpenDays.Contains(prevDay) && time <= close;
        }
    }

    public static bool IsRuleActiveAt(AnnouncementRule rule, DateTimeOffset localTime, OperatingHoursConfig? operatingHours)
    {
        if (!rule.IsEnabled)
            return false;

        if (!IsWithinOperatingHours(localTime, operatingHours))
            return false;

        var localDt = localTime.LocalDateTime;
        var date = DateOnly.FromDateTime(localDt);
        var time = TimeOnly.FromDateTime(localDt);

        if (TryParseDate(rule.StartDate, out var startDate) && date < startDate)
            return false;
        if (TryParseDate(rule.EndDate, out var endDate) && date > endDate)
            return false;

        if (rule.DaysOfWeek.Count > 0 && !rule.DaysOfWeek.Contains(localDt.DayOfWeek))
            return false;

        if (TryParseTime(rule.ActiveStartTime, out var activeStart) && TryParseTime(rule.ActiveEndTime, out var activeEnd))
        {
            if (activeStart <= activeEnd)
            {
                if (time < activeStart || time > activeEnd)
                    return false;
            }
            else
            {
                if (time < activeStart && time > activeEnd)
                    return false;
            }
        }
        else if (TryParseTime(rule.ActiveStartTime, out activeStart))
        {
            if (time < activeStart) return false;
        }
        else if (TryParseTime(rule.ActiveEndTime, out activeEnd))
        {
            if (time > activeEnd) return false;
        }

        return true;
    }

    public static DateTimeOffset? GetNextOccurrence(
        AnnouncementRule rule,
        DateTimeOffset afterLocal,
        DateTimeOffset appStartLocal,
        DateTimeOffset? lastAnnouncementLocal,
        OperatingHoursConfig? operatingHours,
        Func<int, int>? jitterOffsetMinutesProvider = null)
    {
        if (!rule.IsEnabled)
            return null;

        switch (rule.ScheduleType)
        {
            case ScheduleType.OneTime:
            {
                if (rule.OneTimeDateTime == null)
                    return null;
                var target = rule.OneTimeDateTime.Value.ToLocalTime();
                if (target <= afterLocal)
                    return null;
                return IsRuleActiveAt(rule, target, operatingHours) ? target : null;
            }

            case ScheduleType.SpecificTimes:
            {
                var parsedTimes = rule.SpecificTimes
                    .Select(t => TryParseTime(t, out var parsed) ? parsed : (TimeOnly?)null)
                    .Where(t => t.HasValue)
                    .Select(t => t!.Value)
                    .Distinct()
                    .OrderBy(t => t)
                    .ToList();

                if (parsedTimes.Count == 0)
                    return null;

                var startDate = DateOnly.FromDateTime(afterLocal.LocalDateTime);
                for (int dayOffset = 0; dayOffset < 366; dayOffset++)
                {
                    var d = startDate.AddDays(dayOffset);
                    foreach (var t in parsedTimes)
                    {
                        var candidateDt = d.ToDateTime(t);
                        var offset = TimeZoneInfo.Local.GetUtcOffset(candidateDt);
                        var candidate = new DateTimeOffset(candidateDt, offset);
                        if (candidate <= afterLocal)
                            continue;
                        if (IsRuleActiveAt(rule, candidate, operatingHours))
                            return candidate;
                    }
                }
                return null;
            }

            case ScheduleType.Interval:
            default:
            {
                var intervalMinutes = Math.Max(1, rule.IntervalMinutes);
                var interval = TimeSpan.FromMinutes(intervalMinutes);
                DateTimeOffset candidate;

                switch (rule.IntervalReference)
                {
                    case IntervalReference.AlignToClock:
                    {
                        var localDt = afterLocal.LocalDateTime;
                        var midnight = new DateTime(localDt.Year, localDt.Month, localDt.Day, 0, 0, 0, localDt.Kind);
                        var minutesSinceMidnight = (localDt - midnight).TotalMinutes;
                        var nextSlotIndex = (int)Math.Floor(minutesSinceMidnight / intervalMinutes) + 1;
                        var candidateDt = midnight.AddMinutes(nextSlotIndex * intervalMinutes);
                        candidate = new DateTimeOffset(candidateDt, TimeZoneInfo.Local.GetUtcOffset(candidateDt));
                        break;
                    }
                    case IntervalReference.FromLastAnnouncement:
                    {
                        var anchor = lastAnnouncementLocal ?? afterLocal;
                        candidate = anchor + interval;
                        while (candidate <= afterLocal)
                            candidate += interval;
                        break;
                    }
                    case IntervalReference.FromAppStart:
                    default:
                    {
                        candidate = appStartLocal + interval;
                        if (candidate <= afterLocal)
                        {
                            var elapsed = (afterLocal - appStartLocal).TotalMinutes;
                            var steps = (long)Math.Floor(elapsed / intervalMinutes) + 1;
                            candidate = appStartLocal.AddMinutes(steps * intervalMinutes);
                        }
                        break;
                    }
                }

                if (rule.JitterMinutes > 0 && jitterOffsetMinutesProvider != null)
                {
                    var jitter = jitterOffsetMinutesProvider(rule.JitterMinutes);
                    var jittered = candidate.AddMinutes(jitter);
                    if (jittered > afterLocal)
                        candidate = jittered;
                }

                // Walk forward up to 366 days worth of slots if current candidate is outside active window/days
                var maxIterations = Math.Min(10000, (366 * 24 * 60) / intervalMinutes + 10);
                for (int i = 0; i < maxIterations; i++)
                {
                    if (IsRuleActiveAt(rule, candidate, operatingHours))
                        return candidate;

                    candidate = candidate.AddMinutes(intervalMinutes);
                    // Handle DST offset changes cleanly
                    var localDt = candidate.LocalDateTime;
                    candidate = new DateTimeOffset(localDt, TimeZoneInfo.Local.GetUtcOffset(localDt));
                }
                return null;
            }
        }
    }

    public static string BuildHumanSummary(AnnouncementRule rule, string language = "tr")
    {
        bool isTr = !string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);

        string schedulePart = rule.ScheduleType switch
        {
            ScheduleType.Interval => isTr
                ? $"Her {rule.IntervalMinutes} dk"
                : $"Every {rule.IntervalMinutes} min",
            ScheduleType.SpecificTimes => rule.SpecificTimes.Count > 0
                ? string.Join(", ", rule.SpecificTimes.Take(3)) + (rule.SpecificTimes.Count > 3 ? $" (+{rule.SpecificTimes.Count - 3})" : "")
                : (isTr ? "Saat seçilmedi" : "No times set"),
            ScheduleType.OneTime => rule.OneTimeDateTime.HasValue
                ? rule.OneTimeDateTime.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
                : (isTr ? "Tek seferlik" : "One-time"),
            _ => ""
        };

        string windowPart = "";
        if (!string.IsNullOrWhiteSpace(rule.ActiveStartTime) && !string.IsNullOrWhiteSpace(rule.ActiveEndTime))
        {
            windowPart = $" • {rule.ActiveStartTime}–{rule.ActiveEndTime}";
        }

        string daysPart = "";
        if (rule.DaysOfWeek.Count > 0 && rule.DaysOfWeek.Count < 7)
        {
            var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
            var weekend = new[] { DayOfWeek.Saturday, DayOfWeek.Sunday };

            if (weekdays.All(d => rule.DaysOfWeek.Contains(d)) && rule.DaysOfWeek.Count == 5)
                daysPart = isTr ? " • Hafta içi" : " • Weekdays";
            else if (weekend.All(d => rule.DaysOfWeek.Contains(d)) && rule.DaysOfWeek.Count == 2)
                daysPart = isTr ? " • Hafta sonu" : " • Weekend";
            else
            {
                var names = rule.DaysOfWeek.Select(d => GetShortDayName(d, isTr));
                daysPart = " • " + string.Join(", ", names);
            }
        }
        else if (rule.DaysOfWeek.Count == 7)
        {
            daysPart = isTr ? " • Her gün" : " • Every day";
        }

        return $"{schedulePart}{windowPart}{daysPart}";
    }

    private static string GetShortDayName(DayOfWeek day, bool isTr) => (day, isTr) switch
    {
        (DayOfWeek.Monday, true) => "Pzt",
        (DayOfWeek.Tuesday, true) => "Sal",
        (DayOfWeek.Wednesday, true) => "Çar",
        (DayOfWeek.Thursday, true) => "Per",
        (DayOfWeek.Friday, true) => "Cum",
        (DayOfWeek.Saturday, true) => "Cmt",
        (DayOfWeek.Sunday, true) => "Paz",
        (DayOfWeek.Monday, false) => "Mon",
        (DayOfWeek.Tuesday, false) => "Tue",
        (DayOfWeek.Wednesday, false) => "Wed",
        (DayOfWeek.Thursday, false) => "Thu",
        (DayOfWeek.Friday, false) => "Fri",
        (DayOfWeek.Saturday, false) => "Sat",
        (DayOfWeek.Sunday, false) => "Sun",
        _ => day.ToString()
    };
}
