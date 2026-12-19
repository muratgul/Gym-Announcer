namespace GymAnnouncer.App.Services;

/// <summary>
/// Shared hour/minute option lists and formatting helpers for ComboBox-based time pickers.
/// </summary>
public static class TimeSelectionHelper
{
    public static IReadOnlyList<string> Hours { get; } =
        Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToArray();

    public static IReadOnlyList<string> OptionalHours { get; } =
        new[] { "--" }.Concat(Hours).ToArray();

    public static IReadOnlyList<string> Minutes { get; } =
        Enumerable.Range(0, 60).Select(m => m.ToString("00")).ToArray();

    public static IReadOnlyList<string> OptionalMinutes { get; } =
        new[] { "--" }.Concat(Minutes).ToArray();

    public static (string Hour, string Minute) SplitTime(string? value, string defaultHour = "00", string defaultMinute = "00")
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var parts = value.Trim().Split(':');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], out var h) && h is >= 0 and <= 23 &&
                int.TryParse(parts[1], out var m) && m is >= 0 and <= 59)
            {
                return (h.ToString("00"), m.ToString("00"));
            }
        }
        return (defaultHour, defaultMinute);
    }

    public static string CombineTime(string? hour, string? minute)
    {
        if (string.IsNullOrWhiteSpace(hour) || string.IsNullOrWhiteSpace(minute) || hour == "--" || minute == "--")
            return string.Empty;
        return $"{hour}:{minute}";
    }
}
