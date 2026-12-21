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

public sealed partial class RuleCardItemViewModel : ObservableObject
{
    public AnnouncementRule Rule { get; }
    private readonly Action<RuleCardItemViewModel> _onToggle;

    public string Name => Rule.Name;
    public string FileSummary => Rule.AudioPaths.Count switch
    {
        0 => "Dosya seçilmedi",
        1 => Path.GetFileName(Rule.AudioPaths[0]),
        _ => $"{Path.GetFileName(Rule.AudioPaths[0])} (+{Rule.AudioPaths.Count - 1})"
    };

    public string ScheduleSummary => ScheduleCalculator.BuildHumanSummary(Rule, LocalizationService.Instance.CurrentLanguage);

    public bool IsEnabled
    {
        get => Rule.IsEnabled;
        set
        {
            if (Rule.IsEnabled != value)
            {
                Rule.IsEnabled = value;
                OnPropertyChanged();
                _onToggle(this);
            }
        }
    }

    public RuleCardItemViewModel(AnnouncementRule rule, Action<RuleCardItemViewModel> onToggle)
    {
        Rule = rule;
        _onToggle = onToggle;
    }
}

public sealed record WeeklyScheduleRuleItem(string RuleName, string TimeSummary);

public sealed class WeeklyScheduleDayViewModel
{
    public string DayName { get; }
    public ObservableCollection<WeeklyScheduleRuleItem> Items { get; } = new();
    public bool HasItems => Items.Count > 0;

    public WeeklyScheduleDayViewModel(string dayName)
    {
        DayName = dayName;
    }
}

public sealed partial class AnnouncementsViewModel : ObservableObject
{
    private readonly AnnouncementSchedulerService _scheduler;
    private readonly ISettingsStore _settingsStore;
    private readonly IAudioPlayerService _playerService;
    private readonly ITtsService _ttsService;
    private readonly IAudioRecorderService? _recorderService;
    private AppSettings _settings = new();

    public ObservableCollection<RuleCardItemViewModel> Rules { get; } = new();
    public ObservableCollection<WeeklyScheduleDayViewModel> WeeklyScheduleDays { get; } = new();
    public ObservableCollection<string> AudioHealthIssues { get; } = new();
    public ObservableCollection<ClassScheduleItem> ClassSchedules { get; } = new();
    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty] private RuleEditorViewModel? _activeEditor;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _isWeeklyScheduleVisible;
    [ObservableProperty] private bool _hasHealthIssues;
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private string _recordingStatus = string.Empty;
    [ObservableProperty] private string _newClassName = string.Empty;
    [ObservableProperty] private string _newClassStudio = string.Empty;
    [ObservableProperty] private string _newClassTime = "18:00";
    [ObservableProperty] private int _newClassRemindMin = 10;

    public AnnouncementsViewModel(
        AnnouncementSchedulerService scheduler,
        ISettingsStore settingsStore,
        IAudioPlayerService playerService,
        ITtsService ttsService,
        IAudioRecorderService? recorderService = null)
    {
        _scheduler = scheduler;
        _settingsStore = settingsStore;
        _playerService = playerService;
        _ttsService = ttsService;
        _recorderService = recorderService;
    }

    public void LoadSettings(AppSettings settings)
    {
        _settings = settings;
        ClassSchedules.Clear();
        foreach (var cls in settings.ClassSchedules)
            ClassSchedules.Add(cls);
        RefreshList();
    }

    public void RefreshList()
    {
        Rules.Clear();
        var profile = _settings.GetActiveProfile();
        foreach (var r in profile.Rules.OrderBy(r => r.SortOrder))
        {
            Rules.Add(new RuleCardItemViewModel(r, _item => { _ = SaveAndSyncAsync(); }));
        }
        IsEmpty = Rules.Count == 0;
        RefreshWeeklySchedule();
        CheckAudioHealth();
    }

    [RelayCommand]
    public void CheckAudioHealth()
    {
        AudioHealthIssues.Clear();
        var profile = _settings.GetActiveProfile();
        foreach (var rule in profile.Rules)
        {
            if (rule.AudioPaths.Count == 0)
            {
                AudioHealthIssues.Add($"'{rule.Name}': Ses dosyası seçilmemiş.");
                continue;
            }

            foreach (var p in rule.AudioPaths)
            {
                if (rule.SourceType == AudioSourceType.Folder)
                {
                    if (!Directory.Exists(p))
                        AudioHealthIssues.Add($"'{rule.Name}': Klasör bulunamadı ({p}).");
                }
                else if (!File.Exists(p))
                {
                    AudioHealthIssues.Add($"'{rule.Name}': Dosya bulunamadı ({Path.GetFileName(p)}).");
                }
            }

            if (!string.IsNullOrWhiteSpace(rule.PreJinglePath) && !File.Exists(rule.PreJinglePath))
                AudioHealthIssues.Add($"'{rule.Name}': Ön jingle bulunamadı ({Path.GetFileName(rule.PreJinglePath)}).");
            if (!string.IsNullOrWhiteSpace(rule.PostJinglePath) && !File.Exists(rule.PostJinglePath))
                AudioHealthIssues.Add($"'{rule.Name}': Son jingle bulunamadı ({Path.GetFileName(rule.PostJinglePath)}).");
            if (!string.IsNullOrWhiteSpace(rule.SecondaryAudioPath) && !File.Exists(rule.SecondaryAudioPath))
                AudioHealthIssues.Add($"'{rule.Name}': İkinci dil dosyası bulunamadı ({Path.GetFileName(rule.SecondaryAudioPath)}).");
            if (!rule.DisableAmbientBed && !string.IsNullOrWhiteSpace(rule.AmbientBedPath) && !File.Exists(rule.AmbientBedPath))
                AudioHealthIssues.Add($"'{rule.Name}': Fon müziği bulunamadı ({Path.GetFileName(rule.AmbientBedPath)}).");
        }
        HasHealthIssues = AudioHealthIssues.Count > 0;
    }

    private void RefreshWeeklySchedule()
    {
        WeeklyScheduleDays.Clear();
        var profile = _settings.GetActiveProfile();
        var days = new (DayOfWeek Day, string Label)[]
        {
            (DayOfWeek.Monday, "Pazartesi"),
            (DayOfWeek.Tuesday, "Salı"),
            (DayOfWeek.Wednesday, "Çarşamba"),
            (DayOfWeek.Thursday, "Perşembe"),
            (DayOfWeek.Friday, "Cuma"),
            (DayOfWeek.Saturday, "Cumartesi"),
            (DayOfWeek.Sunday, "Pazar")
        };

        foreach (var (day, label) in days)
        {
            var dayVm = new WeeklyScheduleDayViewModel(label);
            foreach (var r in profile.Rules.Where(r => r.IsEnabled && (r.DaysOfWeek.Count == 0 || r.DaysOfWeek.Contains(day))).OrderBy(r => r.SortOrder))
            {
                var summary = r.ScheduleType switch
                {
                    ScheduleType.Interval => $"Her {r.IntervalMinutes} dk",
                    ScheduleType.SpecificTimes => r.SpecificTimes.Count > 0 ? string.Join(", ", r.SpecificTimes) : "--:--",
                    ScheduleType.OneTime => r.OneTimeDateTime?.ToLocalTime().ToString("dd.MM HH:mm") ?? "Tek Sefer",
                    _ => string.Empty
                };
                dayVm.Items.Add(new WeeklyScheduleRuleItem(r.Name, summary));
            }
            WeeklyScheduleDays.Add(dayVm);
        }
    }

    [RelayCommand]
    private void ToggleWeeklySchedule()
    {
        RefreshWeeklySchedule();
        IsWeeklyScheduleVisible = !IsWeeklyScheduleVisible;
    }

    [RelayCommand]
    private void AddRule()
    {
        var newRule = new AnnouncementRule
        {
            Name = "Yeni Anons",
            SortOrder = Rules.Count
        };
        ActiveEditor = new RuleEditorViewModel(newRule, isNew: true, OnEditorSave, () => ActiveEditor = null, _ttsService, _playerService, () => _settings.TtsRate, () => _settings.TtsVoiceName);
    }

    [RelayCommand]
    private void EditRule(RuleCardItemViewModel item)
    {
        ActiveEditor = new RuleEditorViewModel(item.Rule, isNew: false, OnEditorSave, () => ActiveEditor = null, _ttsService, _playerService, () => _settings.TtsRate, () => _settings.TtsVoiceName);
    }

    [RelayCommand]
    private async Task GenerateClosingCountdownAsync()
    {
        var profile = _settings.GetActiveProfile();
        if (!ScheduleCalculator.TryParseTime(profile.OperatingHours.CloseTime, out var closeTime))
            closeTime = new TimeOnly(23, 0);

        var offsets = new[]
        {
            (Minutes: 30, Title: "Kapanış 30 Dk Kala", Text: "Sayın üyelerimiz, salonumuz 30 dakika sonra kapanacaktır."),
            (Minutes: 15, Title: "Kapanış 15 Dk Kala", Text: "Sayın üyelerimiz, salonumuz 15 dakika sonra kapanacaktır. Lütfen eşyalarınızı toparlayınız."),
            (Minutes: 5,  Title: "Kapanış 5 Dk Kala",  Text: "Sayın üyelerimiz, salonumuz 5 dakika sonra kapanmaktadır. İyi akşamlar dileriz.")
        };

        foreach (var o in offsets)
        {
            var triggerTime = closeTime.AddMinutes(-o.Minutes).ToString("HH:mm");
            var wavPath = Path.Combine(AppPaths.AudioLibraryDirectory, $"closing_{o.Minutes}m.wav");
            var actualPath = await _ttsService.SynthesizeToWavAsync(o.Text, wavPath, voiceName: _settings.TtsVoiceName, rate: _settings.TtsRate);

            profile.Rules.Add(new AnnouncementRule
            {
                Name = o.Title,
                IsEnabled = true,
                SortOrder = profile.Rules.Count,
                SourceType = AudioSourceType.SingleFile,
                AudioPaths = new List<string> { actualPath },
                ScheduleType = ScheduleType.SpecificTimes,
                SpecificTimes = new List<string> { triggerTime }
            });
        }

        await SaveAndSyncAsync();
        RefreshList();
    }

    [RelayCommand]
    private async Task DeleteRuleAsync(RuleCardItemViewModel item)
    {
        var profile = _settings.GetActiveProfile();
        profile.Rules.Remove(item.Rule);
        await SaveAndSyncAsync();
        RefreshList();
    }

    [RelayCommand]
    private async Task PlayRuleNowAsync(RuleCardItemViewModel item)
    {
        await _scheduler.PlayRuleNowAsync(item.Rule);
    }

    [RelayCommand]
    private async Task PreviewRuleAsync(RuleCardItemViewModel item)
    {
        var path = item.Rule.AudioPaths.FirstOrDefault(File.Exists);
        if (string.IsNullOrWhiteSpace(path)) return;
        var audio = _settings.GetActiveProfile().AudioSettings;
        var baseEffects = audio.Effects ?? new AudioEffectSettings();
        var effectiveEffects = item.Rule.EffectOverride.HasValue
            ? new AudioEffectSettings
            {
                Type = item.Rule.EffectOverride.Value,
                MixPercent = baseEffects.MixPercent,
                EchoDelayMs = baseEffects.EchoDelayMs,
                EchoFeedbackPercent = baseEffects.EchoFeedbackPercent
            }
            : baseEffects;
        var bedPath = item.Rule.DisableAmbientBed
            ? null
            : (!string.IsNullOrWhiteSpace(item.Rule.AmbientBedPath) ? item.Rule.AmbientBedPath : audio.TtsAmbientBedPath);
        var bedVol = item.Rule.DisableAmbientBed
            ? 0f
            : Math.Clamp((!string.IsNullOrWhiteSpace(item.Rule.AmbientBedPath) ? item.Rule.AmbientBedVolumePercent : audio.TtsAmbientBedVolumePercent) / 100f, 0f, 1f);
        await _playerService.PlayAsync(path, 0.85f, audio.OutputDeviceId, false, null, CancellationToken.None, false, effectiveEffects, audio.VoiceClarityEnabled,
            ambientBedPath: bedPath, ambientBedVolume01: bedVol);
    }

    [RelayCommand]
    private async Task DuplicateRuleAsync(RuleCardItemViewModel item)
    {
        var profile = _settings.GetActiveProfile();
        var src = item.Rule;
        var clone = new AnnouncementRule
        {
            Id = Guid.NewGuid(),
            Name = src.Name + " (Kopya)",
            IsEnabled = src.IsEnabled,
            SortOrder = profile.Rules.Count,
            SourceType = src.SourceType,
            AudioPaths = new List<string>(src.AudioPaths),
            SelectionMode = src.SelectionMode,
            ScheduleType = src.ScheduleType,
            IntervalMinutes = src.IntervalMinutes,
            IntervalReference = src.IntervalReference,
            JitterMinutes = src.JitterMinutes,
            SpecificTimes = new List<string>(src.SpecificTimes),
            OneTimeDateTime = src.OneTimeDateTime,
            DaysOfWeek = new List<DayOfWeek>(src.DaysOfWeek),
            ActiveStartTime = src.ActiveStartTime,
            ActiveEndTime = src.ActiveEndTime,
            StartDate = src.StartDate,
            EndDate = src.EndDate,
            RepeatCount = src.RepeatCount,
            RepeatDelayMs = src.RepeatDelayMs,
            Priority = src.Priority,
            VolumeOverride = src.VolumeOverride,
            DuckLevelOverride = src.DuckLevelOverride,
            EffectOverride = src.EffectOverride,
            OutputDeviceOverride = src.OutputDeviceOverride,
            PauseMediaOverride = src.PauseMediaOverride,
            PreJinglePath = src.PreJinglePath,
            PostJinglePath = src.PostJinglePath,
            SecondaryAudioPath = src.SecondaryAudioPath,
            AmbientBedPath = src.AmbientBedPath,
            AmbientBedVolumePercent = src.AmbientBedVolumePercent,
            DisableAmbientBed = src.DisableAmbientBed
        };
        profile.Rules.Add(clone);
        await SaveAndSyncAsync();
        RefreshList();
    }

    [RelayCommand]
    private async Task MoveUpAsync(RuleCardItemViewModel item)
    {
        var idx = Rules.IndexOf(item);
        if (idx <= 0) return;
        var profile = _settings.GetActiveProfile();
        var list = profile.Rules.OrderBy(r => r.SortOrder).ToList();
        (list[idx - 1], list[idx]) = (list[idx], list[idx - 1]);
        for (int i = 0; i < list.Count; i++) list[i].SortOrder = i;
        profile.Rules = list;
        await SaveAndSyncAsync();
        RefreshList();
    }

    [RelayCommand]
    private async Task MoveDownAsync(RuleCardItemViewModel item)
    {
        var idx = Rules.IndexOf(item);
        if (idx < 0 || idx >= Rules.Count - 1) return;
        var profile = _settings.GetActiveProfile();
        var list = profile.Rules.OrderBy(r => r.SortOrder).ToList();
        (list[idx + 1], list[idx]) = (list[idx], list[idx + 1]);
        for (int i = 0; i < list.Count; i++) list[i].SortOrder = i;
        profile.Rules = list;
        await SaveAndSyncAsync();
        RefreshList();
    }

    private void OnEditorSave(AnnouncementRule saved, bool isNew)
    {
        var profile = _settings.GetActiveProfile();
        if (isNew)
        {
            profile.Rules.Add(saved);
        }
        else
        {
            var idx = profile.Rules.FindIndex(r => r.Id == saved.Id);
            if (idx >= 0) profile.Rules[idx] = saved;
        }
        ActiveEditor = null;
        _ = SaveAndSyncAsync();
        RefreshList();
    }

    private async Task SaveAndSyncAsync()
    {
        _scheduler.UpdateSettings(_settings);
        await _settingsStore.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task ToggleRecordingAsync()
    {
        if (_recorderService == null) return;
        if (IsRecording)
        {
            IsRecording = false;
            var path = await _recorderService.StopRecordingAsync();
            RecordingStatus = $"Kaydedildi: {Path.GetFileName(path)}";
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                if (ActiveEditor != null)
                {
                    ActiveEditor.AudioPaths.Add(new AudioPathItem(path, Path.GetFileName(path)));
                }
                else
                {
                    var rule = new AnnouncementRule
                    {
                        Name = $"Ses Kaydı {DateTime.Now:HH:mm}",
                        SourceType = AudioSourceType.SingleFile,
                        AudioPaths = new List<string> { path },
                        ScheduleType = ScheduleType.Interval,
                        IntervalMinutes = 30
                    };
                    _settings.GetActiveProfile().Rules.Add(rule);
                    await SaveAndSyncAsync();
                    RefreshList();
                }
            }
        }
        else
        {
            var path = Path.Combine(AppPaths.RecordingsDirectory, $"rec_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
            _recorderService.StartRecording(path);
            IsRecording = true;
            RecordingStatus = "Kayıt yapılıyor... Durdurmak için tekrar tıklayın.";
        }
    }

    [RelayCommand]
    private async Task AddClassScheduleAsync()
    {
        if (string.IsNullOrWhiteSpace(NewClassName) || !TimeOnly.TryParse(NewClassTime, out var start))
        {
            RecordingStatus = "Ders adı ve geçerli saat (ör. 20:30) girin.";
            return;
        }
        var remindMin = Math.Clamp(NewClassRemindMin, 1, 60);
        var item = new ClassScheduleItem
        {
            ClassName = NewClassName.Trim(),
            Studio = NewClassStudio.Trim(),
            StartTime = start.ToString("HH:mm"),
            RemindMinutesBefore = remindMin,
            IsEnabled = true
        };
        _settings.ClassSchedules.Add(item);
        ClassSchedules.Add(item);
        NewClassName = string.Empty;
        NewClassStudio = string.Empty;
        await SaveAndSyncAsync();
        var remindAt = start.AddMinutes(-remindMin);
        RecordingStatus = $"Ders eklendi: {item.ClassName} (Hatırlatma saati: {remindAt:HH:mm})";
    }

    [RelayCommand]
    private void PlayClassReminderNow(ClassScheduleItem? item)
    {
        if (item == null) return;
        _scheduler.TriggerClassReminderNow(item);
    }

    [RelayCommand]
    private async Task DeleteClassScheduleAsync(ClassScheduleItem? item)
    {
        if (item == null) return;
        _settings.ClassSchedules.RemoveAll(c => c.Id == item.Id);
        ClassSchedules.Remove(item);
        await SaveAndSyncAsync();
    }

    [RelayCommand]
    private async Task ImportIcsClassSchedulesAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "iCalendar Files|*.ics|All Files|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        var content = await File.ReadAllTextAsync(dlg.FileName);
        var parsed = IcsCalendarParser.Parse(content);
        foreach (var cls in parsed.ClassSchedules)
        {
            _settings.ClassSchedules.Add(cls);
            ClassSchedules.Add(cls);
        }
        await SaveAndSyncAsync();
    }
}
