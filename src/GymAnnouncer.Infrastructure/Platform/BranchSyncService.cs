using System.IO;
using System.Net.Http;
using System.Text.Json;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Infrastructure.Platform;

public sealed class BranchSyncManifest
{
    public List<AnnouncementRule>? Rules { get; set; }
    public List<ClassScheduleItem>? ClassSchedules { get; set; }
    public List<TtsTemplateItem>? TtsTemplates { get; set; }
    public List<string>? HolidayDates { get; set; }
}

public sealed class BranchSyncService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private readonly ILogger<BranchSyncService> _logger;

    public BranchSyncService(ILogger<BranchSyncService> logger)
    {
        _logger = logger;
    }

    public async Task<bool> SyncAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var cfg = settings.BranchSync;
        if (cfg == null || string.IsNullOrWhiteSpace(cfg.ManifestSource))
            return false;

        try
        {
            string json;
            var source = cfg.ManifestSource.Trim();
            if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                json = await Http.GetStringAsync(source, cancellationToken);
            }
            else
            {
                var filePath = Directory.Exists(source)
                    ? Path.Combine(source, "branch-manifest.json")
                    : source;
                if (!File.Exists(filePath))
                {
                    _logger.LogWarning("Branch sync manifest not found: {Path}", filePath);
                    return false;
                }
                json = await File.ReadAllTextAsync(filePath, cancellationToken);
            }

            var manifest = JsonSerializer.Deserialize<BranchSyncManifest>(json, JsonOpts);
            if (manifest == null) return false;

            var profile = settings.GetActiveProfile();
            if (manifest.Rules != null && manifest.Rules.Count > 0)
                profile.Rules = manifest.Rules;
            if (manifest.ClassSchedules != null)
                settings.ClassSchedules = manifest.ClassSchedules;
            if (manifest.TtsTemplates != null)
                settings.TtsTemplates = manifest.TtsTemplates;
            if (manifest.HolidayDates != null)
            {
                foreach (var d in manifest.HolidayDates)
                {
                    if (!profile.OperatingHours.HolidayDates.Contains(d))
                        profile.OperatingHours.HolidayDates.Add(d);
                }
            }

            cfg.LastSyncUtc = DateTimeOffset.UtcNow;
            _logger.LogInformation("Branch sync completed from {Source}", source);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Branch sync failed from {Source}", cfg.ManifestSource);
            return false;
        }
    }
}
