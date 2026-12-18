using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Storage;

namespace GymAnnouncer.App.ViewModels;

public sealed record AudioPathItem(string FullPath, string DisplayName);

public sealed partial class RuleEditorViewModel : ObservableObject
{
    private readonly AnnouncementRule _original;
    private readonly bool _isNew;
    private readonly Action<AnnouncementRule, bool> _onSave;
    private readonly Action _onCancel;
    private readonly ITtsService? _ttsService;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private bool _isEnabled = true;

    [ObservableProperty] private AudioSourceType _sourceType = AudioSourceType.SingleFile;
    [ObservableProperty] private FileSelectionMode _selectionMode = FileSelectionMode.Sequential;
    public ObservableCollection<AudioPathItem> AudioPaths { get; } = new();

    [ObservableProperty] private ScheduleType _scheduleType = ScheduleType.Interval;
    [ObservableProperty] private int _intervalMinutes = 30;
    [ObservableProperty] private IntervalReference _intervalReference = IntervalReference.AlignToClock;
    [ObservableProperty] private int _jitterMinutes;
    [ObservableProperty] private string _specificTimesText = "10:00, 14:00, 18:00";
    [ObservableProperty] private string _oneTimeDateText = DateTime.Now.ToString("yyyy-MM-dd");
    [ObservableProperty] private string _oneTimeTimeText = DateTime.Now.AddMinutes(10).ToString("HH:mm");

    [ObservableProperty] private bool _mon = true;
    [ObservableProperty] private bool _tue = true;
    [ObservableProperty] private bool _wed = true;
    [ObservableProperty] private bool _thu = true;
    [ObservableProperty] private bool _fri = true;
    [ObservableProperty] private bool _sat = true;
    [ObservableProperty] private bool _sun = true;

    [ObservableProperty] private string _activeStartTime = string.Empty;
    [ObservableProperty] private string _activeEndTime = string.Empty;
    [ObservableProperty] private string _startDate = string.Empty;
    [ObservableProperty] private string _endDate = string.Empty;

    [ObservableProperty] private int _repeatCount = 1;
    [ObservableProperty] private int _repeatDelayMs = 1000;
    [ObservableProperty] private int _priority;
    [ObservableProperty] private string _volumeOverrideText = string.Empty;
    [ObservableProperty] private string _duckOverrideText = string.Empty;
    [ObservableProperty] private string _preJinglePath = string.Empty;
    [ObservableProperty] private string _postJinglePath = string.Empty;

    public string PreJingleDisplay => string.IsNullOrWhiteSpace(PreJinglePath) ? "Ön jingle seçilmedi" : Path.GetFileName(PreJinglePath);
    public string PostJingleDisplay => string.IsNullOrWhiteSpace(PostJinglePath) ? "Son jingle seçilmedi" : Path.GetFileName(PostJinglePath);

    [ObservableProperty] private string _liveSummary = string.Empty;
    [ObservableProperty] private string _ttsInputText = string.Empty;

    public RuleEditorViewModel(AnnouncementRule rule, bool isNew, Action<AnnouncementRule, bool> onSave, Action onCancel, ITtsService? ttsService = null)
    {
        _original = rule;
        _isNew = isNew;
        _onSave = onSave;
        _onCancel = onCancel;
        _ttsService = ttsService;

        Name = rule.Name;
        IsEnabled = rule.IsEnabled;
        SourceType = rule.SourceType;
        SelectionMode = rule.SelectionMode;
        foreach (var p in rule.AudioPaths) AudioPaths.Add(CreateDisplayItem(p));

        ScheduleType = rule.ScheduleType;
        IntervalMinutes = Math.Max(1, rule.IntervalMinutes);
        IntervalReference = rule.IntervalReference;
        JitterMinutes = rule.JitterMinutes;
        if (rule.SpecificTimes.Count > 0)
            SpecificTimesText = string.Join(", ", rule.SpecificTimes);
        if (rule.OneTimeDateTime.HasValue)
        {
            var local = rule.OneTimeDateTime.Value.ToLocalTime();
            OneTimeDateText = local.ToString("yyyy-MM-dd");
            OneTimeTimeText = local.ToString("HH:mm");
        }

        Mon = rule.DaysOfWeek.Contains(DayOfWeek.Monday);
        Tue = rule.DaysOfWeek.Contains(DayOfWeek.Tuesday);
        Wed = rule.DaysOfWeek.Contains(DayOfWeek.Wednesday);
        Thu = rule.DaysOfWeek.Contains(DayOfWeek.Thursday);
        Fri = rule.DaysOfWeek.Contains(DayOfWeek.Friday);
        Sat = rule.DaysOfWeek.Contains(DayOfWeek.Saturday);
        Sun = rule.DaysOfWeek.Contains(DayOfWeek.Sunday);

        ActiveStartTime = rule.ActiveStartTime ?? string.Empty;
        ActiveEndTime = rule.ActiveEndTime ?? string.Empty;
        StartDate = rule.StartDate ?? string.Empty;
        EndDate = rule.EndDate ?? string.Empty;

        RepeatCount = Math.Max(1, rule.RepeatCount);
        RepeatDelayMs = rule.RepeatDelayMs;
        Priority = rule.Priority;
        VolumeOverrideText = rule.VolumeOverride?.ToString() ?? string.Empty;
        DuckOverrideText = rule.DuckLevelOverride?.ToString() ?? string.Empty;
        PreJinglePath = rule.PreJinglePath ?? string.Empty;
        PostJinglePath = rule.PostJinglePath ?? string.Empty;

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LiveSummary))
                UpdateLiveSummary();
        };
        UpdateLiveSummary();
    }

    private void UpdateLiveSummary()
    {
        var draft = BuildRuleDraft();
        LiveSummary = ScheduleCalculator.BuildHumanSummary(draft, LocalizationService.Instance.CurrentLanguage);
    }

    private AnnouncementRule BuildRuleDraft()
    {
        var days = new List<DayOfWeek>();
        if (Mon) days.Add(DayOfWeek.Monday);
        if (Tue) days.Add(DayOfWeek.Tuesday);
        if (Wed) days.Add(DayOfWeek.Wednesday);
        if (Thu) days.Add(DayOfWeek.Thursday);
        if (Fri) days.Add(DayOfWeek.Friday);
        if (Sat) days.Add(DayOfWeek.Saturday);
        if (Sun) days.Add(DayOfWeek.Sunday);

        var times = SpecificTimesText
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        DateTimeOffset? oneTime = null;
        if (DateOnly.TryParse(OneTimeDateText, out var d) && TimeOnly.TryParse(OneTimeTimeText, out var t))
        {
            var dt = d.ToDateTime(t);
            oneTime = new DateTimeOffset(dt, TimeZoneInfo.Local.GetUtcOffset(dt));
        }

        return new AnnouncementRule
        {
            Id = _original.Id,
            SortOrder = _original.SortOrder,
            Name = string.IsNullOrWhiteSpace(Name) ? "Yeni Anons" : Name.Trim(),
            IsEnabled = IsEnabled,
            SourceType = SourceType,
            AudioPaths = AudioPaths.Select(a => a.FullPath).ToList(),
            SelectionMode = SelectionMode,
            ScheduleType = ScheduleType,
            IntervalMinutes = Math.Max(1, IntervalMinutes),
            IntervalReference = IntervalReference,
            JitterMinutes = Math.Max(0, JitterMinutes),
            SpecificTimes = times,
            OneTimeDateTime = oneTime,
            DaysOfWeek = days,
            ActiveStartTime = string.IsNullOrWhiteSpace(ActiveStartTime) ? null : ActiveStartTime.Trim(),
            ActiveEndTime = string.IsNullOrWhiteSpace(ActiveEndTime) ? null : ActiveEndTime.Trim(),
            StartDate = string.IsNullOrWhiteSpace(StartDate) ? null : StartDate.Trim(),
            EndDate = string.IsNullOrWhiteSpace(EndDate) ? null : EndDate.Trim(),
            RepeatCount = Math.Max(1, RepeatCount),
            RepeatDelayMs = Math.Max(0, RepeatDelayMs),
            Priority = Priority,
            VolumeOverride = int.TryParse(VolumeOverrideText, out var vo) ? Math.Clamp(vo, 0, 100) : null,
            DuckLevelOverride = int.TryParse(DuckOverrideText, out var doVal) ? Math.Clamp(doVal, 0, 100) : null,
            PreJinglePath = string.IsNullOrWhiteSpace(PreJinglePath) ? null : PreJinglePath.Trim(),
            PostJinglePath = string.IsNullOrWhiteSpace(PostJinglePath) ? null : PostJinglePath.Trim()
        };
    }

    [RelayCommand]
    private void BrowseAudio()
    {
        if (SourceType == AudioSourceType.Folder)
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog();
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                AudioPaths.Clear();
                AudioPaths.Add(CreateDisplayItem(dlg.SelectedPath));
            }
        }
        else
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files|*.mp3;*.wav;*.m4a;*.ogg|All Files|*.*",
                Multiselect = SourceType == AudioSourceType.MultipleFiles
            };
            if (dlg.ShowDialog() == true)
            {
                if (SourceType == AudioSourceType.SingleFile)
                    AudioPaths.Clear();
                foreach (var f in dlg.FileNames)
                {
                    if (!AudioPaths.Any(a => string.Equals(a.FullPath, f, StringComparison.OrdinalIgnoreCase)))
                        AudioPaths.Add(CreateDisplayItem(f));
                }
            }
        }
    }

    [RelayCommand]
    private void RemoveAudioPath(AudioPathItem item) => AudioPaths.Remove(item);

    [RelayCommand]
    private async Task GenerateTtsAudioAsync()
    {
        if (_ttsService == null || string.IsNullOrWhiteSpace(TtsInputText)) return;
        var safeName = $"tts_{DateTime.Now:yyyyMMdd_HHmmss}.wav";
        var dest = Path.Combine(AppPaths.AudioLibraryDirectory, safeName);
        var actualPath = await _ttsService.SynthesizeToWavAsync(TtsInputText.Trim(), dest);

        if (SourceType == AudioSourceType.SingleFile)
            AudioPaths.Clear();
        AudioPaths.Add(CreateDisplayItem(actualPath));
        TtsInputText = string.Empty;
    }

    partial void OnPreJinglePathChanged(string value) => OnPropertyChanged(nameof(PreJingleDisplay));
    partial void OnPostJinglePathChanged(string value) => OnPropertyChanged(nameof(PostJingleDisplay));

    private static AudioPathItem CreateDisplayItem(string path)
    {
        if (Directory.Exists(path))
        {
            var folderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return new AudioPathItem(path, $"📁 {folderName}");
        }
        return new AudioPathItem(path, $"🎵 {Path.GetFileName(path)}");
    }

    [RelayCommand]
    private void BrowsePreJingle()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Audio Files|*.mp3;*.wav;*.m4a;*.ogg" };
        if (dlg.ShowDialog() == true) PreJinglePath = dlg.FileName;
    }

    [RelayCommand]
    private void BrowsePostJingle()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Audio Files|*.mp3;*.wav;*.m4a;*.ogg" };
        if (dlg.ShowDialog() == true) PostJinglePath = dlg.FileName;
    }

    [RelayCommand]
    private void Save()
    {
        var built = BuildRuleDraft();
        _onSave(built, _isNew);
    }

    [RelayCommand]
    private void Cancel() => _onCancel();
}
