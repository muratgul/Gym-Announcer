using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;

namespace GymAnnouncer.App.ViewModels;

public sealed class HistoryRowViewModel
{
    public Guid Id { get; }
    public string TimeLocal { get; }
    public string RuleName { get; }
    public string FileName { get; }
    public AnnouncementHistoryStatus Status { get; }
    public string StatusText { get; }
    public string Message { get; }

    public HistoryRowViewModel(AnnouncementHistoryEntry entry)
    {
        Id = entry.Id;
        TimeLocal = entry.TimestampUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
        RuleName = entry.RuleName;
        FileName = Path.GetFileName(entry.FilePath);
        Status = entry.Status;
        StatusText = entry.Status switch
        {
            AnnouncementHistoryStatus.Played => "Çalındı",
            AnnouncementHistoryStatus.Skipped => "Atlandı",
            AnnouncementHistoryStatus.Error => "Hata",
            AnnouncementHistoryStatus.Cancelled => "İptal",
            _ => entry.Status.ToString()
        };
        Message = entry.Message;
    }
}

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly IHistoryStore _historyStore;
    private IReadOnlyList<AnnouncementHistoryEntry> _lastEntries = Array.Empty<AnnouncementHistoryEntry>();

    public ObservableCollection<HistoryRowViewModel> Entries { get; } = new();
    public ObservableCollection<RuleStatItem> TopRules { get; } = new();
    public ObservableCollection<HourlyStatItem> HourlyDistribution { get; } = new();
    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _selectedStatusFilter = "All";
    [ObservableProperty] private int _playedCount;
    [ObservableProperty] private int _skippedCount;
    [ObservableProperty] private int _errorCount;
    [ObservableProperty] private double _totalAudioMinutes;

    public HistoryViewModel(IHistoryStore historyStore)
    {
        _historyStore = historyStore;
    }

    partial void OnSearchTextChanged(string value) => _ = RefreshAsync();
    partial void OnSelectedStatusFilterChanged(string value) => _ = RefreshAsync();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        AnnouncementHistoryStatus? statusFilter = SelectedStatusFilter switch
        {
            "Played" => AnnouncementHistoryStatus.Played,
            "Skipped" => AnnouncementHistoryStatus.Skipped,
            "Error" => AnnouncementHistoryStatus.Error,
            _ => null
        };

        _lastEntries = await _historyStore.QueryAsync(status: statusFilter, search: SearchText);
        Entries.Clear();
        foreach (var item in _lastEntries)
        {
            Entries.Add(new HistoryRowViewModel(item));
        }

        var stats = AnalyticsCalculator.Compute(_lastEntries);
        PlayedCount = stats.PlayedCount;
        SkippedCount = stats.SkippedCount;
        ErrorCount = stats.ErrorCount;
        TotalAudioMinutes = stats.TotalAudioMinutes;
        TopRules.Clear();
        foreach (var r in stats.TopRules) TopRules.Add(r);
        HourlyDistribution.Clear();
        foreach (var h in stats.HourlyDistribution) HourlyDistribution.Add(h);
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV Files|*.csv",
            FileName = $"GymAnnouncer_History_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            await _historyStore.ExportCsvAsync(dlg.FileName, _lastEntries);
        }
    }

    [RelayCommand]
    private async Task DeleteEntryAsync(HistoryRowViewModel? row)
    {
        if (row == null) return;
        await _historyStore.DeleteAsync(row.Id);
        Entries.Remove(row);
        _lastEntries = _lastEntries.Where(e => e.Id != row.Id).ToList();
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (Entries.Count == 0) return;

        var result = System.Windows.MessageBox.Show(
            Loc["HistoryClearConfirm"],
            Loc["HistoryClearTitle"],
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (result != System.Windows.MessageBoxResult.Yes) return;

        await _historyStore.ClearAsync();
        _lastEntries = Array.Empty<AnnouncementHistoryEntry>();
        Entries.Clear();
    }
}
