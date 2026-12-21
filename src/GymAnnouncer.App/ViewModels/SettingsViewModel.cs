using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Storage;
using GymAnnouncer.Infrastructure.Platform;
using QRCoder;

namespace GymAnnouncer.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly AnnouncementSchedulerService _scheduler;
    private readonly WindowsStartupService _startupService;
    private readonly LocalWebControlService _webControlService;
    private readonly ITtsService _ttsService;
    private readonly IAudioPlayerService _audioPlayer;
    private readonly Action<AppSettings> _onSettingsReloaded;
    private readonly BranchSyncService? _branchSyncService;
    private readonly UpdateCheckerService? _updateCheckerService;
    private AppSettings _settings = new();
    private bool _loading;

    public ObservableCollection<ProfileConfig> Profiles { get; } = new();
    public ObservableCollection<string> HolidayDates { get; } = new();
    public IReadOnlyList<string> AvailableTtsVoices { get; }
    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty] private ProfileConfig? _activeProfile;
    [ObservableProperty] private string _newProfileName = string.Empty;
    [ObservableProperty] private bool _autoSwitchEnabled;
    [ObservableProperty] private string _autoSwitchHour = "08";
    [ObservableProperty] private string _autoSwitchMinute = "00";
    [ObservableProperty] private bool _autoSwitchMon = true;
    [ObservableProperty] private bool _autoSwitchTue = true;
    [ObservableProperty] private bool _autoSwitchWed = true;
    [ObservableProperty] private bool _autoSwitchThu = true;
    [ObservableProperty] private bool _autoSwitchFri = true;
    [ObservableProperty] private bool _autoSwitchSat = true;
    [ObservableProperty] private bool _autoSwitchSun = true;

    public IReadOnlyList<string> Hours => TimeSelectionHelper.Hours;
    public IReadOnlyList<string> Minutes => TimeSelectionHelper.Minutes;

    [ObservableProperty] private bool _operatingHoursEnabled;
    [ObservableProperty] private string _openTime = "07:00";
    [ObservableProperty] private string _openHour = "07";
    [ObservableProperty] private string _openMinute = "00";
    [ObservableProperty] private string _closeTime = "23:00";
    [ObservableProperty] private string _closeHour = "23";
    [ObservableProperty] private string _closeMinute = "00";
    [ObservableProperty] private string _newHolidayDate = string.Empty;
    [ObservableProperty] private DateTime? _newHolidayDatePicker = DateTime.Today;

    [ObservableProperty] private bool _webControlEnabled;
    [ObservableProperty] private int _webControlPort = 5080;
    [ObservableProperty] private string _webControlUrl = string.Empty;
    [ObservableProperty] private string _webControlPin = string.Empty;
    [ObservableProperty] private ImageSource? _webControlQrImage;
    [ObservableProperty] private int _ttsRate;
    [ObservableProperty] private string? _ttsVoiceName;

    public event Action<AppThemeMode>? ThemeChanged;

    [ObservableProperty] private MissedAnnouncementPolicy _missedPolicy;
    [ObservableProperty] private AppThemeMode _theme;
    [ObservableProperty] private AppAccentColor _accentColor;
    [ObservableProperty] private string _language = "tr";
    [ObservableProperty] private bool _reducedMotion;
    [ObservableProperty] private bool _autoStartWithWindows;
    [ObservableProperty] private bool _startMinimizedToTray;
    [ObservableProperty] private bool _kioskMode;
    [ObservableProperty] private bool _hasPin;
    [ObservableProperty] private string _newPinInput = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    [ObservableProperty] private string _gymName = "GymAnnouncer";
    [ObservableProperty] private string _webControlApiToken = string.Empty;
    [ObservableProperty] private string _telegramBotToken = string.Empty;
    [ObservableProperty] private string _telegramChatId = string.Empty;
    [ObservableProperty] private string _discordWebhookUrl = string.Empty;
    [ObservableProperty] private bool _notifyOnSilenceAlert = true;
    [ObservableProperty] private bool _notifyOnEmergency = true;
    [ObservableProperty] private bool _branchSyncEnabled;
    [ObservableProperty] private string _branchSyncSource = string.Empty;
    [ObservableProperty] private string _emergencyAudioPath = string.Empty;
    [ObservableProperty] private string _emergencyTtsText = string.Empty;
    [ObservableProperty] private string _updateStatusText = string.Empty;
    [ObservableProperty] private string _updateReleaseUrl = string.Empty;

    public SettingsViewModel(
        ISettingsStore settingsStore,
        AnnouncementSchedulerService scheduler,
        WindowsStartupService startupService,
        LocalWebControlService webControlService,
        ITtsService ttsService,
        IAudioPlayerService audioPlayer,
        Action<AppSettings> onSettingsReloaded,
        BranchSyncService? branchSyncService = null,
        UpdateCheckerService? updateCheckerService = null)
    {
        _settingsStore = settingsStore;
        _scheduler = scheduler;
        _startupService = startupService;
        _webControlService = webControlService;
        _ttsService = ttsService;
        _audioPlayer = audioPlayer;
        _onSettingsReloaded = onSettingsReloaded;
        _branchSyncService = branchSyncService;
        _updateCheckerService = updateCheckerService;
        AvailableTtsVoices = _ttsService.GetInstalledVoices();
        var v = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
        _updateStatusText = v != null
            ? $"Mevcut Sürüm: v{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}"
            : "Mevcut Sürüm: v1.0.6";
    }

    public void LoadSettings(AppSettings settings)
    {
        _loading = true;
        _settings = settings;

        Profiles.Clear();
        foreach (var p in settings.Profiles) Profiles.Add(p);
        ActiveProfile = settings.GetActiveProfile();

        var autoSwitch = ActiveProfile.AutoSwitch;
        AutoSwitchEnabled = autoSwitch?.Enabled ?? false;
        (AutoSwitchHour, AutoSwitchMinute) = TimeSelectionHelper.SplitTime(autoSwitch?.StartTime, "08", "00");
        var swDays = autoSwitch?.DaysOfWeek ?? new List<DayOfWeek>();
        AutoSwitchMon = swDays.Count == 0 || swDays.Contains(DayOfWeek.Monday);
        AutoSwitchTue = swDays.Count == 0 || swDays.Contains(DayOfWeek.Tuesday);
        AutoSwitchWed = swDays.Count == 0 || swDays.Contains(DayOfWeek.Wednesday);
        AutoSwitchThu = swDays.Count == 0 || swDays.Contains(DayOfWeek.Thursday);
        AutoSwitchFri = swDays.Count == 0 || swDays.Contains(DayOfWeek.Friday);
        AutoSwitchSat = swDays.Count == 0 || swDays.Contains(DayOfWeek.Saturday);
        AutoSwitchSun = swDays.Count == 0 || swDays.Contains(DayOfWeek.Sunday);

        OperatingHoursEnabled = ActiveProfile.OperatingHours.Enabled;
        OpenTime = ActiveProfile.OperatingHours.OpenTime;
        (OpenHour, OpenMinute) = TimeSelectionHelper.SplitTime(OpenTime, "07", "00");
        CloseTime = ActiveProfile.OperatingHours.CloseTime;
        (CloseHour, CloseMinute) = TimeSelectionHelper.SplitTime(CloseTime, "23", "00");
        NewHolidayDatePicker = DateTime.Today;
        NewHolidayDate = DateTime.Today.ToString("yyyy-MM-dd");
        HolidayDates.Clear();
        foreach (var h in ActiveProfile.OperatingHours.HolidayDates) HolidayDates.Add(h);

        WebControlEnabled = settings.WebControlEnabled;
        WebControlPort = settings.WebControlPort > 0 ? settings.WebControlPort : 5080;
        WebControlPin = settings.WebControlPin ?? string.Empty;
        WebControlApiToken = settings.WebControlApiToken ?? string.Empty;
        WebControlUrl = _webControlService.IsListening ? _webControlService.ActiveUrl : string.Empty;
        UpdateQrCode(WebControlUrl);
        TtsRate = Math.Clamp(settings.TtsRate, -5, 5);
        TtsVoiceName = string.IsNullOrWhiteSpace(settings.TtsVoiceName)
            ? AvailableTtsVoices.FirstOrDefault()
            : settings.TtsVoiceName;

        GymName = string.IsNullOrWhiteSpace(settings.GymName) ? "GymAnnouncer" : settings.GymName;
        TelegramBotToken = settings.Notifications.TelegramBotToken ?? string.Empty;
        TelegramChatId = settings.Notifications.TelegramChatId ?? string.Empty;
        DiscordWebhookUrl = settings.Notifications.DiscordWebhookUrl ?? string.Empty;
        NotifyOnSilenceAlert = settings.Notifications.NotifyOnSilenceAlert;
        NotifyOnEmergency = settings.Notifications.NotifyOnEmergency;
        BranchSyncEnabled = settings.BranchSync.Enabled;
        BranchSyncSource = settings.BranchSync.ManifestSource;
        EmergencyAudioPath = settings.EmergencyAudioPath ?? string.Empty;
        EmergencyTtsText = settings.EmergencyTtsText ?? string.Empty;

        MissedPolicy = settings.MissedPolicy;
        Theme = settings.Theme;
        AccentColor = settings.AccentColor;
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
        if (_loading || e.PropertyName is nameof(NewProfileName) or nameof(NewPinInput) or nameof(StatusMessage) or nameof(HasPin) or nameof(NewHolidayDate) or nameof(NewHolidayDatePicker) or nameof(OpenHour) or nameof(OpenMinute) or nameof(CloseHour) or nameof(CloseMinute) or nameof(WebControlUrl) or nameof(WebControlQrImage) or nameof(UpdateStatusText) or nameof(UpdateReleaseUrl))
            return;
        _ = SaveAllAsync();
    }

    partial void OnOpenHourChanged(string value)
    {
        if (_loading) return;
        OpenTime = TimeSelectionHelper.CombineTime(value, OpenMinute);
    }

    partial void OnOpenMinuteChanged(string value)
    {
        if (_loading) return;
        OpenTime = TimeSelectionHelper.CombineTime(OpenHour, value);
    }

    partial void OnCloseHourChanged(string value)
    {
        if (_loading) return;
        CloseTime = TimeSelectionHelper.CombineTime(value, CloseMinute);
    }

    partial void OnCloseMinuteChanged(string value)
    {
        if (_loading) return;
        CloseTime = TimeSelectionHelper.CombineTime(CloseHour, value);
    }

    partial void OnNewHolidayDatePickerChanged(DateTime? value)
    {
        NewHolidayDate = value?.ToString("yyyy-MM-dd") ?? string.Empty;
    }

    partial void OnActiveProfileChanged(ProfileConfig? value)
    {
        if (_loading || value == null) return;
        _settings.ActiveProfileId = value.Id;
        _onSettingsReloaded(_settings);
    }

    public void SyncTheme(AppThemeMode mode)
    {
        _loading = true;
        Theme = mode;
        _loading = false;
    }

    partial void OnThemeChanged(AppThemeMode value)
    {
        if (_loading) return;
        ThemeManager.ApplyTheme(value, AccentColor, System.Windows.Application.Current.MainWindow);
        ThemeChanged?.Invoke(value);
    }

    partial void OnAccentColorChanged(AppAccentColor value)
    {
        if (_loading) return;
        ThemeManager.ApplyTheme(Theme, value, System.Windows.Application.Current.MainWindow);
    }

    partial void OnLanguageChanged(string value)
    {
        if (_loading) return;
        _settings.Language = value;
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

        var swDays = new List<DayOfWeek>();
        if (AutoSwitchMon) swDays.Add(DayOfWeek.Monday);
        if (AutoSwitchTue) swDays.Add(DayOfWeek.Tuesday);
        if (AutoSwitchWed) swDays.Add(DayOfWeek.Wednesday);
        if (AutoSwitchThu) swDays.Add(DayOfWeek.Thursday);
        if (AutoSwitchFri) swDays.Add(DayOfWeek.Friday);
        if (AutoSwitchSat) swDays.Add(DayOfWeek.Saturday);
        if (AutoSwitchSun) swDays.Add(DayOfWeek.Sunday);

        profile.AutoSwitch = new ProfileAutoSwitchConfig
        {
            Enabled = AutoSwitchEnabled,
            StartTime = TimeSelectionHelper.CombineTime(AutoSwitchHour, AutoSwitchMinute),
            DaysOfWeek = swDays
        };

        _settings.MissedPolicy = MissedPolicy;
        _settings.Theme = Theme;
        _settings.AccentColor = AccentColor;
        _settings.Language = Language;
        _settings.ReducedMotion = ReducedMotion;
        _settings.AutoStartWithWindows = AutoStartWithWindows;
        _settings.StartMinimizedToTray = StartMinimizedToTray;
        _settings.KioskMode = KioskMode;
        _settings.WebControlEnabled = WebControlEnabled;
        _settings.WebControlPort = WebControlPort > 0 ? WebControlPort : 5080;
        _settings.WebControlPin = string.IsNullOrWhiteSpace(WebControlPin) ? null : WebControlPin.Trim();
        _settings.WebControlApiToken = string.IsNullOrWhiteSpace(WebControlApiToken) ? null : WebControlApiToken.Trim();
        _settings.GymName = string.IsNullOrWhiteSpace(GymName) ? "GymAnnouncer" : GymName.Trim();
        _settings.Notifications.TelegramBotToken = string.IsNullOrWhiteSpace(TelegramBotToken) ? null : TelegramBotToken.Trim();
        _settings.Notifications.TelegramChatId = string.IsNullOrWhiteSpace(TelegramChatId) ? null : TelegramChatId.Trim();
        _settings.Notifications.DiscordWebhookUrl = string.IsNullOrWhiteSpace(DiscordWebhookUrl) ? null : DiscordWebhookUrl.Trim();
        _settings.Notifications.NotifyOnSilenceAlert = NotifyOnSilenceAlert;
        _settings.Notifications.NotifyOnEmergency = NotifyOnEmergency;
        _settings.BranchSync.Enabled = BranchSyncEnabled;
        _settings.BranchSync.ManifestSource = BranchSyncSource.Trim();
        _settings.EmergencyAudioPath = string.IsNullOrWhiteSpace(EmergencyAudioPath) ? null : EmergencyAudioPath.Trim();
        _settings.EmergencyTtsText = string.IsNullOrWhiteSpace(EmergencyTtsText) ? null : EmergencyTtsText.Trim();
        _settings.TtsRate = Math.Clamp(TtsRate, -5, 5);
        _settings.TtsVoiceName = TtsVoiceName;

        _webControlService.Configure(_settings);
        WebControlUrl = _webControlService.IsListening ? _webControlService.ActiveUrl : string.Empty;
        UpdateQrCode(WebControlUrl);

        _scheduler.UpdateSettings(_settings);
        await _settingsStore.SaveAsync(_settings);
    }

    private void UpdateQrCode(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            WebControlQrImage = null;
            return;
        }
        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
            using var qr = new PngByteQRCode(data);
            var bytes = qr.GetGraphic(6);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            WebControlQrImage = bmp;
        }
        catch
        {
            WebControlQrImage = null;
        }
    }

    partial void OnKioskModeChanged(bool value)
    {
        if (_loading) return;
        _settings.KioskMode = value;
        _onSettingsReloaded(_settings);
    }

    [RelayCommand]
    private async Task TestTtsVoiceAsync()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"gymann_voice_test_{Guid.NewGuid():N}.wav");
        var actualPath = await _ttsService.SynthesizeToWavAsync(
            "Merhaba, bu seslendirmen önizleme testidir.",
            tempPath,
            voiceName: TtsVoiceName,
            rate: TtsRate);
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
    private void OpenWebPanel()
    {
        if (string.IsNullOrWhiteSpace(WebControlUrl)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = WebControlUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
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

    [RelayCommand]
    private async Task ImportIcsHolidaysAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "iCalendar Files|*.ics|All Files|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        var content = await File.ReadAllTextAsync(dlg.FileName);
        var parsed = IcsCalendarParser.Parse(content);
        var profile = _settings.GetActiveProfile();
        int added = 0;
        foreach (var d in parsed.HolidayDates)
        {
            if (!profile.OperatingHours.HolidayDates.Contains(d))
            {
                profile.OperatingHours.HolidayDates.Add(d);
                HolidayDates.Add(d);
                added++;
            }
        }
        await _settingsStore.SaveAsync(_settings);
        StatusMessage = $"{added} tatil günü .ics dosyasından içe aktarıldı.";
    }

    [RelayCommand]
    private async Task SyncBranchNowAsync()
    {
        if (_branchSyncService == null) return;
        bool ok = await _branchSyncService.SyncAsync(_settings);
        if (ok)
        {
            await _settingsStore.SaveAsync(_settings);
            _onSettingsReloaded(_settings);
            StatusMessage = "Şube senkronizasyonu tamamlandı.";
        }
        else
        {
            StatusMessage = "Şube senkronizasyonu başarısız.";
        }
    }

    [RelayCommand]
    private void BrowseEmergencyAudio()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Audio Files|*.mp3;*.wav;*.m4a;*.ogg|All Files|*.*"
        };
        if (dlg.ShowDialog() == true)
            EmergencyAudioPath = dlg.FileName;
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (_updateCheckerService == null) return;
        UpdateStatusText = "Kontrol ediliyor...";
        var res = await _updateCheckerService.CheckForUpdatesAsync();
        if (!string.IsNullOrEmpty(res.ErrorMessage))
        {
            UpdateStatusText = $"Mevcut: v{res.CurrentVersion} (Kontrol hatası: {res.ErrorMessage})";
        }
        else if (res.UpdateAvailable)
        {
            UpdateStatusText = $"Yeni sürüm mevcut: v{res.LatestVersion} (Mevcut: v{res.CurrentVersion})";
            UpdateReleaseUrl = res.ReleaseUrl;
        }
        else
        {
            UpdateStatusText = $"Güncel: v{res.CurrentVersion}";
            UpdateReleaseUrl = string.Empty;
        }
    }

    [RelayCommand]
    private void OpenUpdateReleaseUrl()
    {
        if (string.IsNullOrWhiteSpace(UpdateReleaseUrl)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = UpdateReleaseUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch failures
        }
    }
}
