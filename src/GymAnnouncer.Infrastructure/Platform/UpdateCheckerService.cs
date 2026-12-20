using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Infrastructure.Platform;

public sealed class UpdateCheckResult
{
    public bool UpdateAvailable { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public string LatestVersion { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
}

public sealed class UpdateCheckerService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly ILogger<UpdateCheckerService> _logger;

    public string RepositorySlug { get; set; } = "muratgul/Gym-Announcer";

    public UpdateCheckerService(ILogger<UpdateCheckerService> logger)
    {
        _logger = logger;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        var currentVer = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 6);
        var currentStr = $"{currentVer.Major}.{currentVer.Minor}.{Math.Max(0, currentVer.Build)}";

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/{RepositorySlug}/releases/latest");
            req.Headers.UserAgent.ParseAdd("GymAnnouncer-Updater/1.0");

            using var resp = await Http.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = currentStr,
                    LatestVersion = currentStr,
                    ErrorMessage = $"HTTP {(int)resp.StatusCode}"
                };
            }

            var json = await resp.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var tag = doc.RootElement.TryGetProperty("tag_name", out var tagEl)
                ? (tagEl.GetString() ?? "").TrimStart('v', 'V')
                : currentStr;
            var htmlUrl = doc.RootElement.TryGetProperty("html_url", out var urlEl)
                ? (urlEl.GetString() ?? "")
                : $"https://github.com/{RepositorySlug}/releases";

            bool newer = Version.TryParse(tag, out var latestVer) && latestVer > currentVer;
            return new UpdateCheckResult
            {
                UpdateAvailable = newer,
                CurrentVersion = currentStr,
                LatestVersion = tag,
                ReleaseUrl = htmlUrl
            };
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Update check failed.");
            return new UpdateCheckResult
            {
                CurrentVersion = currentStr,
                LatestVersion = currentStr,
                ErrorMessage = ex.Message
            };
        }
    }
}
