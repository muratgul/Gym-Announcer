using System.Globalization;
using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Services;

/// <summary>
/// Resolves dynamic placeholders in TTS announcement templates such as
/// {saat}/{time}, {tarih}/{date}, {gun}/{day}, {kapanisa_kalan}/{closing_in}, and {salon_adi}/{gym_name}.
/// </summary>
public static class TtsTemplateResolver
{
    public static string Resolve(string template, AppSettings settings, DateTimeOffset localNow)
    {
        if (string.IsNullOrEmpty(template))
            return template;

        var isEnglish = string.Equals(settings.Language, "en", StringComparison.OrdinalIgnoreCase);
        var culture = isEnglish ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("tr-TR");
        var timeStr = localNow.ToString("HH:mm", culture);
        var dateStr = localNow.ToString("d MMMM yyyy", culture);
        var dayStr = localNow.ToString("dddd", culture);
        var gymName = string.IsNullOrWhiteSpace(settings.GymName) ? "GymAnnouncer" : settings.GymName.Trim();

        var closingRemaining = CalculateClosingRemainingMinutes(settings.GetActiveProfile().OperatingHours, localNow);
        var closingStr = closingRemaining.HasValue
            ? closingRemaining.Value.ToString(CultureInfo.InvariantCulture)
            : "0";

        return template
            .Replace("{saat}", timeStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", timeStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{tarih}", dateStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", dateStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{gun}", dayStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{day}", dayStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{kapanisa_kalan}", closingStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{closing_in}", closingStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{salon_adi}", gymName, StringComparison.OrdinalIgnoreCase)
            .Replace("{gym_name}", gymName, StringComparison.OrdinalIgnoreCase);
    }

    private static int? CalculateClosingRemainingMinutes(OperatingHoursConfig? hours, DateTimeOffset localNow)
    {
        if (hours == null || !TimeOnly.TryParse(hours.CloseTime, out var closeTime))
            return null;

        var nowTime = TimeOnly.FromDateTime(localNow.DateTime);
        var diff = closeTime.ToTimeSpan() - nowTime.ToTimeSpan();
        if (diff.TotalMinutes < 0)
            diff += TimeSpan.FromDays(1);

        return Math.Max(0, (int)Math.Ceiling(diff.TotalMinutes));
    }
}
