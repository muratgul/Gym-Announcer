using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Infrastructure.Storage;

public sealed class JsonHistoryStore : IHistoryStore
{
    private readonly ILogger<JsonHistoryStore> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private const int MaxEntries = 2000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public JsonHistoryStore(ILogger<JsonHistoryStore> logger)
    {
        _logger = logger;
    }

    public async Task AddAsync(AnnouncementHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var list = await LoadInternalAsync(cancellationToken);
            list.Insert(0, entry);
            if (list.Count > MaxEntries)
                list.RemoveRange(MaxEntries, list.Count - MaxEntries);

            var json = JsonSerializer.Serialize(list, JsonOptions);
            await File.WriteAllTextAsync(AppPaths.HistoryFile, json, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to write history entry.");
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<IReadOnlyList<AnnouncementHistoryEntry>> QueryAsync(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        AnnouncementHistoryStatus? status = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var list = await LoadInternalAsync(cancellationToken);
            IEnumerable<AnnouncementHistoryEntry> query = list;

            if (fromUtc.HasValue)
                query = query.Where(e => e.TimestampUtc >= fromUtc.Value);
            if (toUtc.HasValue)
                query = query.Where(e => e.TimestampUtc <= toUtc.Value);
            if (status.HasValue)
                query = query.Where(e => e.Status == status.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(e =>
                    e.RuleName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    e.FilePath.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    e.Message.Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            return query.ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task ExportCsvAsync(string filePath, IEnumerable<AnnouncementHistoryEntry> entries, CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TimestampLocal,RuleName,FileName,Status,DurationMs,Message");
        foreach (var e in entries)
        {
            var time = e.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            var rule = EscapeCsv(e.RuleName);
            var file = EscapeCsv(Path.GetFileName(e.FilePath));
            var msg = EscapeCsv(e.Message);
            sb.AppendLine($"{time},{rule},{file},{e.Status},{e.DurationMs},{msg}");
        }
        await File.WriteAllTextAsync(filePath, sb.ToString(), Encoding.UTF8, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var list = await LoadInternalAsync(cancellationToken);
            if (list.RemoveAll(e => e.Id == id) > 0)
            {
                var json = JsonSerializer.Serialize(list, JsonOptions);
                await File.WriteAllTextAsync(AppPaths.HistoryFile, json, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete history entry.");
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await File.WriteAllTextAsync(AppPaths.HistoryFile, "[]", cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clear history.");
        }
        finally
        {
            _lock.Release();
        }
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    private async Task<List<AnnouncementHistoryEntry>> LoadInternalAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(AppPaths.HistoryFile))
            return new List<AnnouncementHistoryEntry>();

        try
        {
            var json = await File.ReadAllTextAsync(AppPaths.HistoryFile, cancellationToken);
            return JsonSerializer.Deserialize<List<AnnouncementHistoryEntry>>(json, JsonOptions) ?? new();
        }
        catch
        {
            return new List<AnnouncementHistoryEntry>();
        }
    }
}
