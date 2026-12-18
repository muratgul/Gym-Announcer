using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Storage;
using GymAnnouncer.Infrastructure.Platform;

namespace GymAnnouncer.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly AnnouncementSchedulerService _scheduler;
    private readonly WindowsStartupService _startupService;
    private readonly LocalWebControlService _webControlService;
    private readonly Action<AppSettings> _onSettingsReloaded;
    private AppSettings _settings = new();
    private bool _loading;

    public ObservableCollection<ProfileConfig> Profiles { get; } = new();
    public ObservableCollection<string> HolidayDates { get; } = new();
    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty] private ProfileConfig? _activeProfile;
    [ObservableProperty] private string _newProfileName = string.Empty;

    [ObservableProperty] private bool _operatingHoursEnabled;
    [ObservableProperty] private string _openTime = "07:00";
    [ObservableProperty] private string _closeTime = "23:00";
    [ObservableProperty] private string _newHolidayDate = string.Empty;

    [ObservableProperty] private bool _webControlEnabled;
    [ObservableProperty] private int _webControlPort = 5080;
    [ObservableProperty] private string _webControlUrl = string.Empty;

    [ObservableProperty] private MissedAnnouncementPolicy _missedPolicy;
    [ObservableProperty] private AppThemeMode _theme;
    [ObservableProperty] private string _language = "tr";
    [ObservableProperty] private bool _reducedMotion;
    [ObservableProperty] private bool _autoStartWithWindows;
    [ObservableProperty] private bool _startMinimizedToTray;
    [ObservableProperty] private bool _kioskMode;
    [ObservableProperty] private bool _hasPin;
    [ObservableProperty] private string _newPinInput = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public SettingsViewModel(
        ISettingsStore settingsStore,
        AnnouncementSchedulerService scheduler,
        WindowsStartupService startupService,
        LocalWebControlService webControlService,
        Action<AppSettings> onSettingsReloaded)
    {
        _settingsStore = settingsStore;
        _scheduler = scheduler;
        _startupService = startupService;
        _webControlService = webControlService;
        _onSettingsReloaded = onSettingsReloaded;
    }

    public void LoadSettings(AppSettings settings)
    {
        _loading = true;
        _settings = settings;

        Profiles.Clear();
        foreach (var p in settings.Profiles) Profiles.Add(p);
        ActiveProfile = settings.GetActiveProfile();

        OperatingHoursEnabled = ActiveProfile.OperatingHours.Enabled;
        OpenTime = ActiveProfile.OperatingHours.OpenTime;
        CloseTime = ActiveProfile.OperatingHours.CloseTime;
        HolidayDates.Clear();
        foreach (var h in ActiveProfile.OperatingHours.HolidayDates) HolidayDates.Add(h);

        WebControlEnabled = settings.WebControlEnabled;
        WebControlPort = settings.WebControlPort > 0 ? settings.WebControlPort : 5080;
        WebControlUrl = _webControlService.IsListening ? _webControlService.ActiveUrl : string.Empty;

        MissedPolicy = settings.MissedPolicy;
        Theme = settings.Theme;
        Language = settings.Language;
        ReducedMotion = settings.ReducedMotion;
        AutoStartWithWindows = settings.AutoStartWithWindows;
        StartMinimizedToTray = settings.StartMinimizedToTray;
        KioskMode = settings.KioskMode;
        HasPin = !string.IsNullOrEmpty(settings.PinHash);
        _loading = false;
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is nameof(NewProfileName) or nameof(NewPinInput) or nameof(StatusMessage) or nameof(HasPin) or nameof(NewHolidayDate) or nameof(WebControlUrl))
            return;
        _ = SaveAllAsync();
    }

    partial void OnActiveProfileChanged(ProfileConfig? value)
    {
        if (_loading || value == null) return;
        _settings.ActiveProfileId = value.Id;
        _onSettingsReloaded(_settings);
    }

    partial void OnThemeChanged(AppThemeMode value)
    {
        if (_loading) return;
        ThemeManager.ApplyTheme(value, System.Windows.Application.Current.MainWindow);
    }

    partial void OnLanguageChanged(string value)
    {
        if (_loading) return;
        LocalizationService.Instance.SetLanguage(value);
        _onSettingsReloaded(_settings);
    }

    partial void OnAutoStartWithWindowsChanged(bool value)
    {
        if (_loading) return;
        _startupService.SetAutoStart(value);
    }

    private async Task SaveAllAsync()
    {
        var profile = _settings.GetActiveProfile();
        profile.OperatingHours.Enabled = OperatingHoursEnabled;
        profile.OperatingHours.OpenTime = OpenTime;
        profile.OperatingHours.CloseTime = CloseTime;

        _settings.MissedPolicy = MissedPolicy;
        _settings.Theme = Theme;
        _settings.Language = Language;
        _settings.ReducedMotion = ReducedMotion;
        _settings.AutoStartWithWindows = AutoStartWithWindows;
        _settings.StartMinimizedToTray = StartMinimizedToTray;
        _settings.KioskMode = KioskMode;
        _settings.WebControlEnabled = WebControlEnabled;
        _settings.WebControlPort = WebControlPort > 0 ? WebControlPort : 5080;

        _webControlService.Configure(_settings);
        WebControlUrl = _webControlService.IsListening ? _webControlService.ActiveUrl : string.Empty;

        _scheduler.UpdateSettings(_settings);
        await _settingsStore.SaveAsync(_settings);
    }

    partial void OnKioskModeChanged(bool value)
    {
        if (_loading) return;
        _settings.KioskMode = value;
        _onSettingsReloaded(_settings);
    }

    [RelayCommand]
    private async Task AddHolidayAsync()
    {
        var d = NewHolidayDate.Trim();
        if (!ScheduleCalculator.TryParseDate(d, out var parsed)) return;
        var norm = parsed.ToString("yyyy-MM-dd");
        if (!HolidayDates.Contains(norm))
        {
            HolidayDates.Add(norm);
            _settings.GetActiveProfile().OperatingHours.HolidayDates = HolidayDates.ToList();
            NewHolidayDate = string.Empty;
            await SaveAllAsync();
        }
    }

    [RelayCommand]
    private async Task RemoveHolidayAsync(string date)
    {
        HolidayDates.Remove(date);
        _settings.GetActiveProfile().OperatingHours.HolidayDates = HolidayDates.ToList();
        await SaveAllAsync();
    }

    [RelayCommand]
    private async Task AddProfileAsync()
    {
        if (string.IsNullOrWhiteSpace(NewProfileName)) return;
        var p = new ProfileConfig { Name = NewProfileName.Trim() };
        _settings.Profiles.Add(p);
        _settings.ActiveProfileId = p.Id;
        NewProfileName = string.Empty;
        await _settingsStore.SaveAsync(_settings);
        _onSettingsReloaded(_settings);
    }

    [RelayCommand]
    private async Task DeleteActiveProfileAsync()
    {
        if (_settings.Profiles.Count <= 1 || ActiveProfile == null) return;
        _settings.Profiles.Remove(ActiveProfile);
        _settings.ActiveProfileId = _settings.Profiles[0].Id;
        await _settingsStore.SaveAsync(_settings);
        _onSettingsReloaded(_settings);
    }

    [RelayCommand]
    private async Task SetPinAsync()
    {
        var pin = NewPinInput.Trim();
        if (pin.Length < 4 || pin.Length > 6 || !pin.All(char.IsDigit))
        {
            StatusMessage = "PIN 4–6 haneli rakamlardan oluşmalıdır.";
            return;
        }
        _settings.PinHash = PinHelper.HashPin(pin);
        HasPin = true;
        NewPinInput = string.Empty;
        StatusMessage = "PIN koruması etkinleştirildi.";
        await _settingsStore.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task ClearPinAsync()
    {
        _settings.PinHash = null;
        HasPin = false;
        StatusMessage = "PIN koruması kaldırıldı.";
        await _settingsStore.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task ExportBackupAsync()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "GymAnnouncer Backup|*.gymann",
            FileName = $"GymAnnouncer_Backup_{DateTime.Now:yyyyMMdd}.gymann"
        };
        if (dlg.ShowDialog() == true)
        {
            await _settingsStore.ExportBackupAsync(dlg.FileName, _settings, includeAudioFiles: true);
            StatusMessage = "Yedek başarıyla dışa aktarıldı.";
        }
    }

    [RelayCommand]
    private async Task ImportBackupAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "GymAnnouncer Backup|*.gymann"
        };
        if (dlg.ShowDialog() == true)
        {
            var imported = await _settingsStore.ImportBackupAsync(dlg.FileName, AppPaths.AudioLibraryDirectory);
            _onSettingsReloaded(imported);
            StatusMessage = "Yedek başarıyla geri yüklendi.";
        }
    }
}
