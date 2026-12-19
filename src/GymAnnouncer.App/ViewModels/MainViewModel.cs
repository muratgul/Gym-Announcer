using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Audio;
using GymAnnouncer.Infrastructure.Platform;

namespace GymAnnouncer.App.ViewModels;

public enum NavPage
{
    Dashboard,
    Announcements,
    AudioSettings,
    History,
    Settings
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly AnnouncementSchedulerService _scheduler;
    private readonly DuckingEngine _duckingEngine;
    private readonly TrayNotificationService _trayService;
    private readonly LocalWebControlService _webControlService;
    private AppSettings _settings = new();

    public DashboardViewModel DashboardVm { get; }
    public AnnouncementsViewModel AnnouncementsVm { get; }
    public AudioSettingsViewModel AudioSettingsVm { get; }
    public HistoryViewModel HistoryVm { get; }
    public SettingsViewModel SettingsVm { get; }
    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty] private NavPage _currentPage = NavPage.Dashboard;
    [ObservableProperty] private object? _currentViewModel;
    [ObservableProperty] private string _pageTitle = string.Empty;
    [ObservableProperty] private AppThemeMode _currentTheme = AppThemeMode.System;

    [ObservableProperty] private bool _isKioskMode;
    [ObservableProperty] private bool _isPinPromptVisible;
    [ObservableProperty] private string _pinEntry = string.Empty;
    [ObservableProperty] private string _pinError = string.Empty;
    private NavPage? _pendingLockedPage;
    private bool _pendingExitKiosk;
    private bool _isUnlockedThisSession;

    public MainViewModel(
        ISettingsStore settingsStore,
        AnnouncementSchedulerService scheduler,
        DuckingEngine duckingEngine,
        TrayNotificationService trayService,
        IAudioSessionService sessionService,
        IAudioPlayerService playerService,
        IHistoryStore historyStore,
        WindowsStartupService startupService,
        ITtsService ttsService,
        PushToTalkService pushToTalkService,
        LocalWebControlService webControlService)
    {
        _settingsStore = settingsStore;
        _scheduler = scheduler;
        _duckingEngine = duckingEngine;
        _trayService = trayService;
        _webControlService = webControlService;

        DashboardVm = new DashboardViewModel(scheduler, duckingEngine, sessionService, settingsStore, ttsService, pushToTalkService, trayService);
        AnnouncementsVm = new AnnouncementsViewModel(scheduler, settingsStore, playerService, ttsService);
        AudioSettingsVm = new AudioSettingsViewModel(sessionService, duckingEngine, settingsStore, scheduler);
        HistoryVm = new HistoryViewModel(historyStore);
        SettingsVm = new SettingsViewModel(settingsStore, scheduler, startupService, webControlService, ttsService, playerService, OnSettingsReloaded);
        SettingsVm.ThemeChanged += mode => CurrentTheme = mode;

        _scheduler.ProfileAutoSwitched += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            ApplyLoadedSettings(_settings);
            _ = _settingsStore.SaveAsync(_settings);
        });

        CurrentViewModel = DashboardVm;
        PageTitle = Loc["NavDashboard"];
    }

    public AppSettings CurrentSettings => _settings;

    public async Task SaveWindowBoundsAsync(double left, double top, double width, double height, bool isMaximized)
    {
        _settings.WindowLeft = left;
        _settings.WindowTop = top;
        _settings.WindowWidth = width;
        _settings.WindowHeight = height;
        _settings.WindowMaximized = isMaximized;
        await _settingsStore.SaveAsync(_settings);
    }

    public async Task InitializeAsync()
    {
        await _duckingEngine.RecoverOnStartupAsync();
        var loaded = await _settingsStore.LoadAsync();
        ApplyLoadedSettings(loaded);
        _scheduler.Initialize(loaded);
        _scheduler.Start();
    }

    private void OnSettingsReloaded(AppSettings settings)
    {
        ApplyLoadedSettings(settings);
        _scheduler.UpdateSettings(settings);
    }

    private void ApplyLoadedSettings(AppSettings settings)
    {
        _settings = settings;
        IsKioskMode = settings.KioskMode;
        if (IsKioskMode) SwitchPage(NavPage.Dashboard);
        _webControlService.Configure(settings);
        LocalizationService.Instance.SetLanguage(settings.Language);
        CurrentTheme = settings.Theme;
        ThemeManager.ApplyTheme(settings.Theme, settings.AccentColor, System.Windows.Application.Current?.MainWindow);
        _trayService.RefreshLocalization();

        DashboardVm.LoadSettings(settings);
        AnnouncementsVm.LoadSettings(settings);
        AudioSettingsVm.LoadSettings(settings);
        SettingsVm.LoadSettings(settings);
        UpdatePageTitle();
    }

    [RelayCommand]
    private void Navigate(NavPage page)
    {
        if (page != NavPage.Dashboard && !string.IsNullOrEmpty(_settings.PinHash) && !_isUnlockedThisSession)
        {
            _pendingLockedPage = page;
            PinEntry = string.Empty;
            PinError = string.Empty;
            IsPinPromptVisible = true;
            return;
        }

        SwitchPage(page);
    }

    private void SwitchPage(NavPage page)
    {
        CurrentPage = page;
        CurrentViewModel = page switch
        {
            NavPage.Dashboard => DashboardVm,
            NavPage.Announcements => AnnouncementsVm,
            NavPage.AudioSettings => AudioSettingsVm,
            NavPage.History => HistoryVm,
            NavPage.Settings => SettingsVm,
            _ => DashboardVm
        };

        if (page == NavPage.History)
            _ = HistoryVm.RefreshAsync();
        else if (page == NavPage.AudioSettings)
            AudioSettingsVm.RefreshSessions();

        UpdatePageTitle();
    }

    private void UpdatePageTitle()
    {
        PageTitle = CurrentPage switch
        {
            NavPage.Dashboard => Loc["NavDashboard"],
            NavPage.Announcements => Loc["NavAnnouncements"],
            NavPage.AudioSettings => Loc["NavAudio"],
            NavPage.History => Loc["NavHistory"],
            NavPage.Settings => Loc["NavSettings"],
            _ => Loc["NavDashboard"]
        };
    }

    [RelayCommand]
    private async Task SetThemeAsync(AppThemeMode mode)
    {
        _settings.Theme = mode;
        CurrentTheme = mode;
        ThemeManager.ApplyTheme(mode, _settings.AccentColor, System.Windows.Application.Current?.MainWindow);
        SettingsVm.SyncTheme(mode);
        await _settingsStore.SaveAsync(_settings);
    }

    [RelayCommand]
    private void ExitKiosk()
    {
        if (!string.IsNullOrEmpty(_settings.PinHash) && !_isUnlockedThisSession)
        {
            _pendingExitKiosk = true;
            PinEntry = string.Empty;
            PinError = string.Empty;
            IsPinPromptVisible = true;
            return;
        }
        DisableKiosk();
    }

    private void DisableKiosk()
    {
        _settings.KioskMode = false;
        IsKioskMode = false;
        _ = _settingsStore.SaveAsync(_settings);
        SettingsVm.LoadSettings(_settings);
    }

    [RelayCommand]
    private void SubmitPin()
    {
        if (PinHelper.VerifyPin(PinEntry, _settings.PinHash))
        {
            _isUnlockedThisSession = true;
            IsPinPromptVisible = false;
            if (_pendingExitKiosk)
            {
                _pendingExitKiosk = false;
                DisableKiosk();
            }
            if (_pendingLockedPage.HasValue)
            {
                SwitchPage(_pendingLockedPage.Value);
                _pendingLockedPage = null;
            }
        }
        else
        {
            PinError = "Hatalı PIN.";
        }
    }

    [RelayCommand]
    private void CancelPin()
    {
        IsPinPromptVisible = false;
        _pendingLockedPage = null;
        _pendingExitKiosk = false;
    }
}
