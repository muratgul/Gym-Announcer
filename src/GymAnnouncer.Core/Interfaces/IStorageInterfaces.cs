using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Interfaces;

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task ExportBackupAsync(string destinationZipPath, AppSettings settings, bool includeAudioFiles, CancellationToken cancellationToken = default);
    Task<AppSettings> ImportBackupAsync(string sourceZipPath, string audioDestinationFolder, CancellationToken cancellationToken = default);
}

public interface IDuckingRecoveryStore
{
    Task SaveAsync(DuckingRecoveryState state, CancellationToken cancellationToken = default);
    void SaveSync(DuckingRecoveryState state);
    Task<DuckingRecoveryState?> LoadAsync(CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
    void ClearSync();
}

public interface IHistoryStore
{
    Task AddAsync(AnnouncementHistoryEntry entry, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AnnouncementHistoryEntry>> QueryAsync(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        AnnouncementHistoryStatus? status = null,
        string? search = null,
        CancellationToken cancellationToken = default);
    Task ExportCsvAsync(string filePath, IEnumerable<AnnouncementHistoryEntry> entries, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}

public interface INotificationService
{
    void ShowInfo(string title, string message);
    void ShowWarning(string title, string message);
    void ShowError(string title, string message);
}
