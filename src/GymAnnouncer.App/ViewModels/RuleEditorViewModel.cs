using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Audio;
using GymAnnouncer.Infrastructure.Storage;

namespace GymAnnouncer.App.ViewModels;

public sealed record AudioPathItem(string FullPath, string DisplayName);
public sealed record EffectOverrideOption(AudioEffectType? Value, string Label);

public sealed partial class RuleEditorViewModel : ObservableObject
{
    private readonly AnnouncementRule _original;
    private readonly bool _isNew;
    private readonly Action<AnnouncementRule, bool> _onSave;
    private readonly Action _onCancel;
    private readonly ITtsService? _ttsService;
    private readonly IAudioPlayerService? _audioPlayer;
    private readonly Func<int>? _getTtsRate;
    private readonly Func<string?>? _getTtsVoice;

    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private bool _isEnabled = true;

    [ObservableProperty] private AudioSourceType _sourceType = AudioSourceType.SingleFile;
    [ObservableProperty] private FileSelectionMode _selectionMode = FileSelectionMode.Sequential;
    public ObservableCollection<AudioPathItem> AudioPaths { get; } = new();

    public IReadOnlyList<string> Hours => TimeSelectionHelper.Hours;
    public IReadOnlyList<string> Minutes => TimeSelectionHelper.Minutes;
    public IReadOnlyList<string> OptionalHours => TimeSelectionHelper.OptionalHours;
    public IReadOnlyList<string> OptionalMinutes => TimeSelectionHelper.OptionalMinutes;

    public ObservableCollection<string> SpecificTimesList { get; } = new();
    [ObservableProperty] private string _newSpecificHour = "12";
    [ObservableProperty] private string _newSpecificMinute = "00";

    [ObservableProperty] private ScheduleType _scheduleType = ScheduleType.Interval;
    [ObservableProperty] private int _intervalMinutes = 30;
    [ObservableProperty] private IntervalReference _intervalReference = IntervalReference.AlignToClock;
    [ObservableProperty] private int _jitterMinutes;
    [ObservableProperty] private string _specificTimesText = "10:00, 14:00, 18:00";
    [ObservableProperty] private string _oneTimeDateText = DateTime.Now.ToString("yyyy-MM-dd");
    [ObservableProperty] private DateTime? _oneTimeDatePicker = DateTime.Today;
    [ObservableProperty] private string _oneTimeTimeText = DateTime.Now.AddMinutes(10).ToString("HH:mm");
    [ObservableProperty] private string _oneTimeHour = DateTime.Now.AddMinutes(10).ToString("HH");
    [ObservableProperty] private string _oneTimeMinute = DateTime.Now.AddMinutes(10).ToString("mm");

    [ObservableProperty] private bool _mon = true;
    [ObservableProperty] private bool _tue = true;
    [ObservableProperty] private bool _wed = true;
    [ObservableProperty] private bool _thu = true;
    [ObservableProperty] private bool _fri = true;
    [ObservableProperty] private bool _sat = true;
    [ObservableProperty] private bool _sun = true;

    [ObservableProperty] private string _activeStartTime = string.Empty;
    [ObservableProperty] private string _activeStartHour = "--";
    [ObservableProperty] private string _activeStartMinute = "--";
    [ObservableProperty] private string _activeEndTime = string.Empty;
    [ObservableProperty] private string _activeEndHour = "--";
    [ObservableProperty] private string _activeEndMinute = "--";
    [ObservableProperty] private string _startDate = string.Empty;
    [ObservableProperty] private DateTime? _startDatePicker;
    [ObservableProperty] private string _endDate = string.Empty;
    [ObservableProperty] private DateTime? _endDatePicker;

    [ObservableProperty] private int _repeatCount = 1;
    [ObservableProperty] private int _repeatDelayMs = 1000;
    [ObservableProperty] private int _priority;
    [ObservableProperty] private string _volumeOverrideText = string.Empty;
    [ObservableProperty] private string _duckOverrideText = string.Empty;
    [ObservableProperty] private AudioEffectType? _effectOverride;
    [ObservableProperty] private string _preJinglePath = string.Empty;
    [ObservableProperty] private string _postJinglePath = string.Empty;
    [ObservableProperty] private string _secondaryAudioPath = string.Empty;
    [ObservableProperty] private string _secondaryTtsText = string.Empty;
    [ObservableProperty] private string _ambientBedPath = string.Empty;
    [ObservableProperty] private int _ambientBedVolumePercent = 15;
    [ObservableProperty] private bool _disableAmbientBed;
    [ObservableProperty] private BuiltInJinglePreset? _selectedPreJinglePreset;
    [ObservableProperty] private BuiltInJinglePreset? _selectedPostJinglePreset;

    public IReadOnlyList<EffectOverrideOption> EffectOverrideOptions { get; } =
    [
        new(null, "Genel Ayar"),
        new(AudioEffectType.None, "Efekt Yok"),
        new(AudioEffectType.Echo, "Yankı (Echo)"),
        new(AudioEffectType.Reverb, "Salon (Reverb)"),
        new(AudioEffectType.Megaphone, "Megafon"),
        new(AudioEffectType.Radio, "Radyo")
    ];

    public IReadOnlyList<BuiltInJinglePreset> BuiltInJinglePresets => BuiltInJingles.Presets;

    public string PreJingleDisplay => string.IsNullOrWhiteSpace(PreJinglePath) ? "Ön jingle seçilmedi" : Path.GetFileName(PreJinglePath);
    public string PostJingleDisplay => string.IsNullOrWhiteSpace(PostJinglePath) ? "Son jingle seçilmedi" : Path.GetFileName(PostJinglePath);
    public string SecondaryAudioDisplay => string.IsNullOrWhiteSpace(SecondaryAudioPath) ? "İkinci dil / ek ses yok" : Path.GetFileName(SecondaryAudioPath);
    public string AmbientBedDisplay => DisableAmbientBed
        ? "Bu anons için fon müziği kapalı"
        : string.IsNullOrWhiteSpace(AmbientBedPath)
            ? "Genel ayar (varsayılan)"
            : Path.GetFileName(AmbientBedPath);

    [ObservableProperty] private string _liveSummary = string.Empty;
    [ObservableProperty] private string _ttsInputText = string.Empty;

    public RuleEditorViewModel(
        AnnouncementRule rule,
        bool isNew,
        Action<AnnouncementRule, bool> onSave,
        Action onCancel,
        ITtsService? ttsService = null,
        IAudioPlayerService? audioPlayer = null,
        Func<int>? getTtsRate = null,
        Func<string?>? getTtsVoice = null)
    {
        _original = rule;
        _isNew = isNew;
        _onSave = onSave;
        _onCancel = onCancel;
        _ttsService = ttsService;
        _audioPlayer = audioPlayer;
        _getTtsRate = getTtsRate;
        _getTtsVoice = getTtsVoice;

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
        foreach (var st in SpecificTimesText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            SpecificTimesList.Add(st);

        if (rule.OneTimeDateTime.HasValue)
        {
            var local = rule.OneTimeDateTime.Value.ToLocalTime();
            OneTimeDateText = local.ToString("yyyy-MM-dd");
            OneTimeDatePicker = local.Date;
            OneTimeTimeText = local.ToString("HH:mm");
        }
        (OneTimeHour, OneTimeMinute) = TimeSelectionHelper.SplitTime(OneTimeTimeText, DateTime.Now.AddMinutes(10).ToString("HH"), DateTime.Now.AddMinutes(10).ToString("mm"));

        Mon = rule.DaysOfWeek.Contains(DayOfWeek.Monday);
        Tue = rule.DaysOfWeek.Contains(DayOfWeek.Tuesday);
        Wed = rule.DaysOfWeek.Contains(DayOfWeek.Wednesday);
        Thu = rule.DaysOfWeek.Contains(DayOfWeek.Thursday);
        Fri = rule.DaysOfWeek.Contains(DayOfWeek.Friday);
        Sat = rule.DaysOfWeek.Contains(DayOfWeek.Saturday);
        Sun = rule.DaysOfWeek.Contains(DayOfWeek.Sunday);

        ActiveStartTime = rule.ActiveStartTime ?? string.Empty;
        (ActiveStartHour, ActiveStartMinute) = TimeSelectionHelper.SplitTime(ActiveStartTime, "--", "--");
        ActiveEndTime = rule.ActiveEndTime ?? string.Empty;
        (ActiveEndHour, ActiveEndMinute) = TimeSelectionHelper.SplitTime(ActiveEndTime, "--", "--");
        StartDate = rule.StartDate ?? string.Empty;
        StartDatePicker = DateTime.TryParse(StartDate, out var sd) ? sd.Date : null;
        EndDate = rule.EndDate ?? string.Empty;
        EndDatePicker = DateTime.TryParse(EndDate, out var ed) ? ed.Date : null;

        RepeatCount = Math.Max(1, rule.RepeatCount);
        RepeatDelayMs = rule.RepeatDelayMs;
        Priority = rule.Priority;
        VolumeOverrideText = rule.VolumeOverride?.ToString() ?? string.Empty;
        DuckOverrideText = rule.DuckLevelOverride?.ToString() ?? string.Empty;
        EffectOverride = rule.EffectOverride;
        PreJinglePath = rule.PreJinglePath ?? string.Empty;
        PostJinglePath = rule.PostJinglePath ?? string.Empty;
        SecondaryAudioPath = rule.SecondaryAudioPath ?? string.Empty;
        AmbientBedPath = rule.AmbientBedPath ?? string.Empty;
        AmbientBedVolumePercent = Math.Clamp(rule.AmbientBedVolumePercent, 0, 50);
        DisableAmbientBed = rule.DisableAmbientBed;

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LiveSummary))
                UpdateLiveSummary();
        };
        UpdateLiveSummary();
    }

    partial void OnOneTimeDatePickerChanged(DateTime? value)
        => OneTimeDateText = value?.ToString("yyyy-MM-dd") ?? DateTime.Today.ToString("yyyy-MM-dd");

    partial void OnOneTimeHourChanged(string value)
        => OneTimeTimeText = TimeSelectionHelper.CombineTime(value, OneTimeMinute);

    partial void OnOneTimeMinuteChanged(string value)
        => OneTimeTimeText = TimeSelectionHelper.CombineTime(OneTimeHour, value);

    partial void OnActiveStartHourChanged(string value)
    {
        if (value == "--") ActiveStartMinute = "--";
        else if (ActiveStartMinute == "--") ActiveStartMinute = "00";
        ActiveStartTime = TimeSelectionHelper.CombineTime(value, ActiveStartMinute);
    }

    partial void OnActiveStartMinuteChanged(string value)
    {
        if (value == "--") ActiveStartHour = "--";
        else if (ActiveStartHour == "--") ActiveStartHour = "00";
        ActiveStartTime = TimeSelectionHelper.CombineTime(ActiveStartHour, value);
    }

    partial void OnActiveEndHourChanged(string value)
    {
        if (value == "--") ActiveEndMinute = "--";
        else if (ActiveEndMinute == "--") ActiveEndMinute = "00";
        ActiveEndTime = TimeSelectionHelper.CombineTime(value, ActiveEndMinute);
    }

    partial void OnActiveEndMinuteChanged(string value)
    {
        if (value == "--") ActiveEndHour = "--";
        else if (ActiveEndHour == "--") ActiveEndHour = "00";
        ActiveEndTime = TimeSelectionHelper.CombineTime(ActiveEndHour, value);
    }

    partial void OnStartDatePickerChanged(DateTime? value)
        => StartDate = value?.ToString("yyyy-MM-dd") ?? string.Empty;

    partial void OnEndDatePickerChanged(DateTime? value)
        => EndDate = value?.ToString("yyyy-MM-dd") ?? string.Empty;

    [RelayCommand]
    private void AddSpecificTime()
    {
        var t = TimeSelectionHelper.CombineTime(NewSpecificHour, NewSpecificMinute);
        if (string.IsNullOrEmpty(t) || SpecificTimesList.Contains(t)) return;
        SpecificTimesList.Add(t);
        var sorted = SpecificTimesList.OrderBy(x => x).ToList();
        SpecificTimesList.Clear();
        foreach (var item in sorted) SpecificTimesList.Add(item);
        SpecificTimesText = string.Join(", ", SpecificTimesList);
    }

    [RelayCommand]
    private void RemoveSpecificTime(string time)
    {
        SpecificTimesList.Remove(time);
        SpecificTimesText = string.Join(", ", SpecificTimesList);
    }

    [RelayCommand]
    private void ClearStartDate() => StartDatePicker = null;

    [RelayCommand]
    private void ClearEndDate() => EndDatePicker = null;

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
            EffectOverride = EffectOverride,
            PreJinglePath = string.IsNullOrWhiteSpace(PreJinglePath) ? null : PreJinglePath.Trim(),
            PostJinglePath = string.IsNullOrWhiteSpace(PostJinglePath) ? null : PostJinglePath.Trim(),
            SecondaryAudioPath = string.IsNullOrWhiteSpace(SecondaryAudioPath) ? null : SecondaryAudioPath.Trim(),
            AmbientBedPath = string.IsNullOrWhiteSpace(AmbientBedPath) ? null : AmbientBedPath.Trim(),
            AmbientBedVolumePercent = Math.Clamp(AmbientBedVolumePercent, 0, 50),
            DisableAmbientBed = DisableAmbientBed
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
        var safeName = $"tts_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.wav";
        var dest = Path.Combine(AppPaths.AudioLibraryDirectory, safeName);
        var actualPath = await _ttsService.SynthesizeToWavAsync(TtsInputText.Trim(), dest, voiceName: _getTtsVoice?.Invoke(), rate: _getTtsRate?.Invoke() ?? 0);

        if (SourceType == AudioSourceType.SingleFile)
            AudioPaths.Clear();
        AudioPaths.Add(CreateDisplayItem(actualPath));
        TtsInputText = string.Empty;
    }

    [RelayCommand]
    private async Task PreviewTtsAudioAsync()
    {
        if (_ttsService == null || _audioPlayer == null || string.IsNullOrWhiteSpace(TtsInputText)) return;
        var tempPath = Path.Combine(Path.GetTempPath(), $"gymann_preview_{Guid.NewGuid():N}.wav");
        var actualPath = await _ttsService.SynthesizeToWavAsync(TtsInputText.Trim(), tempPath, voiceName: _getTtsVoice?.Invoke(), rate: _getTtsRate?.Invoke() ?? 0);
        try
        {
            await _audioPlayer.PlayAsync(actualPath, 0.85f, null, false, null, CancellationToken.None);
        }
        finally
        {
            try { if (File.Exists(actualPath)) File.Delete(actualPath); } catch { /* ignore */ }
        }
    }

    [RelayCommand]
    private async Task PreviewRuleAudioAsync()
    {
        if (_audioPlayer == null || AudioPaths.Count == 0) return;
        var first = AudioPaths[0].FullPath;
        if (File.Exists(first))
        {
            var bedPath = DisableAmbientBed || string.IsNullOrWhiteSpace(AmbientBedPath) ? null : AmbientBedPath;
            var bedVol = Math.Clamp(AmbientBedVolumePercent / 100f, 0f, 0.5f);
            await _audioPlayer.PlayAsync(first, 0.85f, null, false, null, CancellationToken.None,
                ambientBedPath: bedPath, ambientBedVolume01: bedVol);
        }
    }

    partial void OnPreJinglePathChanged(string value) => OnPropertyChanged(nameof(PreJingleDisplay));
    partial void OnPostJinglePathChanged(string value) => OnPropertyChanged(nameof(PostJingleDisplay));
    partial void OnSecondaryAudioPathChanged(string value) => OnPropertyChanged(nameof(SecondaryAudioDisplay));
    partial void OnAmbientBedPathChanged(string value) => OnPropertyChanged(nameof(AmbientBedDisplay));
    partial void OnDisableAmbientBedChanged(bool value) => OnPropertyChanged(nameof(AmbientBedDisplay));

    partial void OnSelectedPreJinglePresetChanged(BuiltInJinglePreset? value)
    {
        if (value != null)
            PreJinglePath = BuiltInJingles.EnsureJingleFile(value.Id);
    }

    partial void OnSelectedPostJinglePresetChanged(BuiltInJinglePreset? value)
    {
        if (value != null)
            PostJinglePath = BuiltInJingles.EnsureJingleFile(value.Id);
    }

    [RelayCommand]
    private void BrowseSecondaryAudio()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Ses Dosyaları|*.mp3;*.wav;*.ogg;*.m4a;*.wma;*.aac;*.flac|Tüm Dosyalar|*.*"
        };
        if (dlg.ShowDialog() == true)
            SecondaryAudioPath = dlg.FileName;
    }

    [RelayCommand]
    private void ClearSecondaryAudio() => SecondaryAudioPath = string.Empty;

    [RelayCommand]
    private async Task GenerateSecondaryTtsAsync()
    {
        if (_ttsService == null || string.IsNullOrWhiteSpace(SecondaryTtsText)) return;
        Directory.CreateDirectory(AppPaths.AudioLibraryDirectory);
        var safeName = $"tts_en_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.wav";
        var dest = Path.Combine(AppPaths.AudioLibraryDirectory, safeName);

        var voices = _ttsService.GetInstalledVoices();
        var enVoice = voices.FirstOrDefault(v => v.Contains("en-", StringComparison.OrdinalIgnoreCase)
                                              || v.Contains("English", StringComparison.OrdinalIgnoreCase));
        var actualPath = await _ttsService.SynthesizeToWavAsync(
            SecondaryTtsText.Trim(),
            dest,
            voiceName: enVoice ?? _getTtsVoice?.Invoke(),
            rate: _getTtsRate?.Invoke() ?? 0);

        SecondaryAudioPath = actualPath;
        SecondaryTtsText = string.Empty;
    }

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
    private void ClearPreJingle() => PreJinglePath = string.Empty;

    [RelayCommand]
    private void BrowsePostJingle()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Audio Files|*.mp3;*.wav;*.m4a;*.ogg" };
        if (dlg.ShowDialog() == true) PostJinglePath = dlg.FileName;
    }

    [RelayCommand]
    private void ClearPostJingle() => PostJinglePath = string.Empty;

    [RelayCommand]
    private void BrowseAmbientBed()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Ses Dosyaları|*.mp3;*.wav;*.ogg;*.m4a;*.wma;*.aac;*.flac|Tüm Dosyalar|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            AmbientBedPath = dlg.FileName;
            DisableAmbientBed = false;
        }
    }

    [RelayCommand]
    private void ClearAmbientBed() => AmbientBedPath = string.Empty;

    [RelayCommand]
    private void Save()
    {
        var built = BuildRuleDraft();
        _onSave(built, _isNew);
    }

    [RelayCommand]
    private void Cancel() => _onCancel();
}
