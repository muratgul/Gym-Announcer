using System.Globalization;
using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Services;

public sealed class IcsImportResult
{
    public List<string> HolidayDates { get; } = new();
    public List<ClassScheduleItem> ClassSchedules { get; } = new();
}

/// <summary>
/// Lightweight RFC 5545 .ics parser for importing holiday dates and group class schedules.
/// </summary>
public static class IcsCalendarParser
{
    public static IcsImportResult Parse(string icsContent)
    {
        var result = new IcsImportResult();
        if (string.IsNullOrWhiteSpace(icsContent))
            return result;

        // Unfold folded lines per RFC 5545 (CRLF/LF followed by space or tab)
        var unfolded = icsContent
            .Replace("\r\n ", "")
            .Replace("\r\n\t", "")
            .Replace("\n ", "")
            .Replace("\n\t", "");

        var lines = unfolded.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        bool inEvent = false;
        string? dtStartRaw = null;
        string? summary = null;
        string? location = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inEvent = true;
                dtStartRaw = null;
                summary = null;
                location = null;
                continue;
            }

            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (inEvent && TryParseIcsDateTime(dtStartRaw, out var dt, out var hasTime))
                {
                    var dateStr = dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (!result.HolidayDates.Contains(dateStr))
                        result.HolidayDates.Add(dateStr);

                    if (hasTime && !string.IsNullOrWhiteSpace(summary))
                    {
                        result.ClassSchedules.Add(new ClassScheduleItem
                        {
                            ClassName = UnescapeIcsText(summary),
                            Studio = UnescapeIcsText(location ?? string.Empty),
                            StartTime = dt.ToString("HH:mm", CultureInfo.InvariantCulture),
                            DaysOfWeek = new List<DayOfWeek> { dt.DayOfWeek },
                            RemindMinutesBefore = 10,
                            IsEnabled = true
                        });
                    }
                }
                inEvent = false;
                continue;
            }

            if (!inEvent) continue;

            var colonIdx = line.IndexOf(':');
            if (colonIdx <= 0) continue;

            var propPart = line[..colonIdx];
            var valuePart = line[(colonIdx + 1)..];
            var semiIdx = propPart.IndexOf(';');
            var propName = (semiIdx >= 0 ? propPart[..semiIdx] : propPart).ToUpperInvariant();

            switch (propName)
            {
                case "DTSTART":
                    dtStartRaw = valuePart.Trim();
                    break;
                case "SUMMARY":
                    summary = valuePart.Trim();
                    break;
                case "LOCATION":
                    location = valuePart.Trim();
                    break;
            }
        }

        return result;
    }

    private static bool TryParseIcsDateTime(string? raw, out DateTime dt, out bool hasTime)
    {
        dt = default;
        hasTime = false;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        if (raw.Length == 8 && DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
        {
            hasTime = false;
            return true;
        }

        if (raw.EndsWith("Z", StringComparison.OrdinalIgnoreCase))
        {
            var clean = raw[..^1];
            if (DateTime.TryParseExact(clean, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utcDt))
            {
                dt = utcDt.ToLocalTime();
                hasTime = true;
                return true;
            }
        }

        if (DateTime.TryParseExact(raw, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
        {
            hasTime = true;
            return true;
        }

        return false;
    }

    private static string UnescapeIcsText(string text) =>
        text.Replace("\\n", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();
}
