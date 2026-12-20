using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Services;

public sealed class RuleStatItem
{
    public string RuleName { get; init; } = string.Empty;
    public int Count { get; init; }
}

public sealed class HourlyStatItem
{
    public int Hour { get; init; }
    public int Count { get; init; }
    public double Ratio { get; init; }
}

public sealed class AnalyticsSummary
{
    public int TotalEntries { get; init; }
    public int PlayedCount { get; init; }
    public int SkippedCount { get; init; }
    public int ErrorCount { get; init; }
    public int CancelledCount { get; init; }
    public double TotalAudioMinutes { get; init; }
    public List<RuleStatItem> TopRules { get; init; } = new();
    public List<HourlyStatItem> HourlyDistribution { get; init; } = new();
}

public static class AnalyticsCalculator
{
    public static AnalyticsSummary Compute(IReadOnlyList<AnnouncementHistoryEntry> entries)
    {
        if (entries.Count == 0)
            return new AnalyticsSummary();

        int played = 0, skipped = 0, error = 0, cancelled = 0;
        long totalDurationMs = 0;
        var byRule = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byHour = new int[24];

        foreach (var e in entries)
        {
            switch (e.Status)
            {
                case AnnouncementHistoryStatus.Played:
                    played++;
                    totalDurationMs += Math.Max(0, e.DurationMs);
                    break;
                case AnnouncementHistoryStatus.Skipped:
                    skipped++;
                    break;
                case AnnouncementHistoryStatus.Error:
                    error++;
                    break;
                case AnnouncementHistoryStatus.Cancelled:
                    cancelled++;
                    break;
            }

            var name = string.IsNullOrWhiteSpace(e.RuleName) ? "—" : e.RuleName;
            byRule[name] = byRule.GetValueOrDefault(name) + 1;

            var hour = e.TimestampUtc.ToLocalTime().Hour;
            if (hour >= 0 && hour < 24)
                byHour[hour]++;
        }

        var topRules = byRule
            .OrderByDescending(kv => kv.Value)
            .Take(5)
            .Select(kv => new RuleStatItem { RuleName = kv.Key, Count = kv.Value })
            .ToList();

        var maxHourCount = byHour.Max();
        var hourly = new List<HourlyStatItem>(24);
        for (int h = 0; h < 24; h++)
        {
            hourly.Add(new HourlyStatItem
            {
                Hour = h,
                Count = byHour[h],
                Ratio = maxHourCount > 0 ? (double)byHour[h] / maxHourCount : 0.0
            });
        }

        return new AnalyticsSummary
        {
            TotalEntries = entries.Count,
            PlayedCount = played,
            SkippedCount = skipped,
            ErrorCount = error,
            CancelledCount = cancelled,
            TotalAudioMinutes = Math.Round(totalDurationMs / 60000.0, 1),
            TopRules = topRules,
            HourlyDistribution = hourly
        };
    }
}
