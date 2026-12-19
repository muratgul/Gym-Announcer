using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GymAnnouncer.App.Services;
using GymAnnouncer.Core.Models;

namespace GymAnnouncer.App;

public partial class MainWindow : Window
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const int HOTKEY_PTT_ID = 9001;
    private const int HOTKEY_STOP_ID = 9002;
    private const int HOTKEY_PAUSE_ID = 9003;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public event Action? HotKeyPushToTalkPressed;
    public event Action? HotKeyStopPressed;
    public event Action? HotKeyTogglePausePressed;

    public bool AllowClose { get; set; }
    private Func<double, double, double, double, bool, Task>? _saveBoundsCallback;
    private DispatcherTimer? _boundsSaveTimer;
    private bool _isRestoringBounds;
    private HwndSource? _hwndSource;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            DwmBackdropHelper.ApplyBackdrop(this, ThemeManager.IsDarkActive);
            RegisterGlobalHotKeys();
        };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Maximized)
            {
                RootGrid.Margin = new Thickness(7);
                MaxRestoreButton.Content = "❐";
            }
            else
            {
                RootGrid.Margin = new Thickness(0);
                MaxRestoreButton.Content = "☐";
            }
            ScheduleSaveBounds();
        };
        SizeChanged += (_, _) => ScheduleSaveBounds();
        LocationChanged += (_, _) => ScheduleSaveBounds();
    }

    public void AttachWindowPersistence(AppSettings settings, Func<double, double, double, double, bool, Task> saveBoundsCallback)
    {
        _saveBoundsCallback = saveBoundsCallback;
        _isRestoringBounds = true;
        try
        {
            if (settings.WindowWidth is double w && settings.WindowHeight is double h &&
                w >= MinWidth && h >= MinHeight &&
                w <= SystemParameters.VirtualScreenWidth && h <= SystemParameters.VirtualScreenHeight)
            {
                Width = w;
                Height = h;
            }

            if (settings.WindowLeft is double left && settings.WindowTop is double top)
            {
                var vLeft = SystemParameters.VirtualScreenLeft;
                var vTop = SystemParameters.VirtualScreenTop;
                var vRight = vLeft + SystemParameters.VirtualScreenWidth;
                var vBottom = vTop + SystemParameters.VirtualScreenHeight;

                if (left >= vLeft - 50 && left + 100 <= vRight && top >= vTop - 20 && top + 100 <= vBottom)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = left;
                    Top = top;
                }
            }

            if (settings.WindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }
        finally
        {
            _isRestoringBounds = false;
        }
    }

    private void ScheduleSaveBounds()
    {
        if (_isRestoringBounds || _saveBoundsCallback == null || WindowState == WindowState.Minimized)
            return;

        if (_boundsSaveTimer == null)
        {
            _boundsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _boundsSaveTimer.Tick += async (_, _) =>
            {
                _boundsSaveTimer.Stop();
                await SaveBoundsNowAsync();
            };
        }

        _boundsSaveTimer.Stop();
        _boundsSaveTimer.Start();
    }

    private async Task SaveBoundsNowAsync()
    {
        if (_saveBoundsCallback == null || WindowState == WindowState.Minimized)
            return;

        var isMaximized = WindowState == WindowState.Maximized;
        var rect = isMaximized ? RestoreBounds : new Rect(Left, Top, Width, Height);
        if (rect.Width >= MinWidth && rect.Height >= MinHeight)
        {
            await _saveBoundsCallback(rect.Left, rect.Top, rect.Width, rect.Height, isMaximized);
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaxRestoreButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e)
        => Close();

    private void RegisterGlobalHotKeys()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(HwndHook);

        RegisterHotKey(hwnd, HOTKEY_PTT_ID, MOD_CONTROL | MOD_SHIFT, 0x4D);   // Ctrl+Shift+M
        RegisterHotKey(hwnd, HOTKEY_STOP_ID, MOD_CONTROL | MOD_SHIFT, 0x53);  // Ctrl+Shift+S
        RegisterHotKey(hwnd, HOTKEY_PAUSE_ID, MOD_CONTROL | MOD_SHIFT, 0x50); // Ctrl+Shift+P
    }

    private void UnregisterGlobalHotKeys()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(hwnd, HOTKEY_PTT_ID);
            UnregisterHotKey(hwnd, HOTKEY_STOP_ID);
            UnregisterHotKey(hwnd, HOTKEY_PAUSE_ID);
        }
        _hwndSource?.RemoveHook(HwndHook);
    }

    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HOTKEY_PTT_ID) { HotKeyPushToTalkPressed?.Invoke(); handled = true; }
            else if (id == HOTKEY_STOP_ID) { HotKeyStopPressed?.Invoke(); handled = true; }
            else if (id == HOTKEY_PAUSE_ID) { HotKeyTogglePausePressed?.Invoke(); handled = true; }
        }
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        UnregisterGlobalHotKeys();
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _boundsSaveTimer?.Stop();
        _ = SaveBoundsNowAsync();

        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
