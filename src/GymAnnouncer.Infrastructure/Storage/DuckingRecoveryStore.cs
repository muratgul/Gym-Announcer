using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Infrastructure.Storage;

public sealed class DuckingRecoveryStore : IDuckingRecoveryStore
{
    private readonly ILogger<DuckingRecoveryStore> _logger;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public DuckingRecoveryStore(ILogger<DuckingRecoveryStore> logger)
    {
        _logger = logger;
    }

    public async Task SaveAsync(DuckingRecoveryState state, CancellationToken cancellationToken = default)
    {
        try
        {
            var json = JsonSerializer.Serialize(state, JsonOptions);
            await File.WriteAllTextAsync(AppPaths.RecoveryFile, json, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save ducking recovery state.");
        }
    }

    public void SaveSync(DuckingRecoveryState state)
    {
        try
        {
            var json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(AppPaths.RecoveryFile, json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save ducking recovery state sync.");
        }
    }

    public async Task<DuckingRecoveryState?> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(AppPaths.RecoveryFile))
                return null;
            var json = await File.ReadAllTextAsync(AppPaths.RecoveryFile, cancellationToken);
            return JsonSerializer.Deserialize<DuckingRecoveryState>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load ducking recovery state.");
            return null;
        }
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        ClearSync();
        return Task.CompletedTask;
    }

    public void ClearSync()
    {
        try
        {
            if (File.Exists(AppPaths.RecoveryFile))
                File.Delete(AppPaths.RecoveryFile);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete ducking recovery file.");
        }
    }
}
