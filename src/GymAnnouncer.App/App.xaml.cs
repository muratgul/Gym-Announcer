using System.Windows;
using GymAnnouncer.App.Services;
using GymAnnouncer.App.ViewModels;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Audio;
using GymAnnouncer.Infrastructure.Storage;
using GymAnnouncer.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace GymAnnouncer.App;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;
    private SingleInstanceManager? _singleInstance;
    private DuckingEngine? _duckingEngine;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        int ssArgIndex = Array.FindIndex(e.Args, a => a.Equals("--screenshots", StringComparison.OrdinalIgnoreCase));
        if (ssArgIndex < 0)
        {
            _singleInstance = new SingleInstanceManager();
            if (!_singleInstance.TryAcquireOrNotifyExisting())
            {
                Shutdown();
                return;
            }
        }

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                System.IO.Path.Combine(AppPaths.LogsDirectory, "gym-announcer-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14)
            .CreateLogger();

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        _duckingEngine = _serviceProvider.GetRequiredService<DuckingEngine>();
        RegisterEmergencyRestoreHooks();

        var tray = _serviceProvider.GetRequiredService<TrayNotificationService>();
        tray.Initialize();

        var mainVm = _serviceProvider.GetRequiredService<MainViewModel>();
        var mainWindow = new MainWindow { DataContext = mainVm };
        MainWindow = mainWindow;

        if (_singleInstance != null)
            _singleInstance.ActivateRequested += () => Dispatcher.Invoke(ShowMainWindow);
        tray.OpenRequested += () => Dispatcher.Invoke(ShowMainWindow);
        tray.ExitRequested += () => Dispatcher.Invoke(ExitApplication);
        tray.TogglePauseRequested += () => Dispatcher.Invoke(() =>
        {
            var scheduler = _serviceProvider.GetRequiredService<AnnouncementSchedulerService>();
            if (scheduler.IsPaused) scheduler.Resume();
            else scheduler.PauseFor(TimeSpan.FromMinutes(15));
            tray.UpdatePauseState(scheduler.IsPaused);
        });
        tray.PlayFirstNowRequested += () => Dispatcher.Invoke(() =>
        {
            _ = mainVm.DashboardVm.PlayNextNowCommand.ExecuteAsync(null);
        });

        mainWindow.HotKeyPushToTalkPressed += () => Dispatcher.Invoke(() =>
        {
            _ = mainVm.DashboardVm.TogglePushToTalkCommand.ExecuteAsync(null);
        });
        mainWindow.HotKeyStopPressed += () => Dispatcher.Invoke(() =>
        {
            mainVm.DashboardVm.CancelCurrentAnnouncementCommand.Execute(null);
        });
        mainWindow.HotKeyTogglePausePressed += () => Dispatcher.Invoke(() =>
        {
            var scheduler = _serviceProvider.GetRequiredService<AnnouncementSchedulerService>();
            if (scheduler.IsPaused) scheduler.Resume();
            else scheduler.PauseFor(TimeSpan.FromMinutes(15));
            tray.UpdatePauseState(scheduler.IsPaused);
            mainVm.DashboardVm.RefreshAll();
        });

        await mainVm.InitializeAsync();
        mainWindow.AttachWindowPersistence(mainVm.CurrentSettings, mainVm.SaveWindowBoundsAsync);

        bool startMinimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        int ssIndex = Array.FindIndex(e.Args, a => a.Equals("--screenshots", StringComparison.OrdinalIgnoreCase));
        if (ssIndex >= 0 && ssIndex + 1 < e.Args.Length)
        {
            mainWindow.Show();
            await CaptureScreenshotsAsync(mainWindow, mainVm, e.Args[ssIndex + 1]);
            ExitApplication();
            return;
        }

        if (!startMinimized)
        {
            mainWindow.Show();
        }
    }

    private static async Task CaptureScreenshotsAsync(MainWindow window, MainViewModel vm, string outDir)
    {
        System.IO.Directory.CreateDirectory(outDir);
        var pages = new (NavPage Page, string File)[]
        {
            (NavPage.Dashboard, "01-dashboard.png"),
            (NavPage.Announcements, "02-announcements.png"),
            (NavPage.AudioSettings, "03-audio-settings.png"),
            (NavPage.History, "04-history.png"),
            (NavPage.Settings, "05-settings.png")
        };

        foreach (var (page, file) in pages)
        {
            vm.NavigateCommand.Execute(page);
            await Task.Delay(350);
            window.UpdateLayout();

            var width = (int)window.ActualWidth;
            var height = (int)window.ActualHeight;
            if (width <= 0 || height <= 0) { width = 1040; height = 700; }

            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(window);

            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = System.IO.File.Create(System.IO.Path.Combine(outDir, file));
            encoder.Save(fs);
        }
    }

    private void ConfigureServices(IServiceCollection services)
    {
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(dispose: true);
        });

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<AudioFileSelector>();
        services.AddSingleton<IAudioSessionService, AudioSessionService>();
        services.AddSingleton<IAudioPlayerService, AudioPlayerService>();
        services.AddSingleton<IMediaTransportService, MediaTransportService>();
        services.AddSingleton<IAudioRecorderService, AudioRecorderService>();
        services.AddSingleton<ITtsService, TtsService>();
        services.AddSingleton<PushToTalkService>();
        services.AddSingleton<WorkoutTimerService>();
        services.AddSingleton<LocalWebControlService>();
        services.AddSingleton<IExternalNotificationService, ExternalNotificationService>();
        services.AddSingleton<BranchSyncService>();
        services.AddSingleton<UpdateCheckerService>();
        services.AddSingleton<ISettingsStore, JsonSettingsStore>();
        services.AddSingleton<IDuckingRecoveryStore, DuckingRecoveryStore>();
        services.AddSingleton<IHistoryStore, JsonHistoryStore>();
        services.AddSingleton<WindowsStartupService>();

        services.AddSingleton<TrayNotificationService>();
        services.AddSingleton<INotificationService>(sp => sp.GetRequiredService<TrayNotificationService>());

        services.AddSingleton<DuckingEngine>();
        services.AddSingleton<AnnouncementSchedulerService>();
        services.AddSingleton<MainViewModel>();
    }

    private void RegisterEmergencyRestoreHooks()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _duckingEngine?.RestoreImmediatelySync();
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            _duckingEngine?.RestoreImmediatelySync();
            Log.Fatal(args.ExceptionObject as Exception, "Unhandled domain exception");
            Log.CloseAndFlush();
        };
        DispatcherUnhandledException += (_, args) =>
        {
            _duckingEngine?.RestoreImmediatelySync();
            Log.Error(args.Exception, "Unhandled dispatcher exception");
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };
    }

    private void ShowMainWindow()
    {
        if (MainWindow == null) return;
        if (!MainWindow.IsVisible) MainWindow.Show();
        if (MainWindow.WindowState == WindowState.Minimized)
            MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    private void ExitApplication()
    {
        _duckingEngine?.RestoreImmediatelySync();
        if (MainWindow is MainWindow mw)
            mw.AllowClose = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _duckingEngine?.RestoreImmediatelySync();
        _serviceProvider?.Dispose();
        _singleInstance?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
