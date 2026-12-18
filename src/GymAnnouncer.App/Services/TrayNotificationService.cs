using System.Drawing;
using System.Windows.Forms;
using GymAnnouncer.Core.Interfaces;

namespace GymAnnouncer.App.Services;

public sealed class TrayNotificationService : INotificationService, IDisposable
{
    private NotifyIcon? _notifyIcon;
    private ToolStripMenuItem? _openItem;
    private ToolStripMenuItem? _pauseItem;
    private ToolStripMenuItem? _playNowItem;
    private ToolStripMenuItem? _exitItem;

    public event Action? OpenRequested;
    public event Action? TogglePauseRequested;
    public event Action? PlayFirstNowRequested;
    public event Action? ExitRequested;

    public void Initialize()
    {
        if (_notifyIcon != null) return;

        var menu = new ContextMenuStrip();
        _openItem = new ToolStripMenuItem(LocalizationService.Instance["TrayOpen"], null, (_, _) => OpenRequested?.Invoke());
        _pauseItem = new ToolStripMenuItem(LocalizationService.Instance["TrayPause"], null, (_, _) => TogglePauseRequested?.Invoke());
        _playNowItem = new ToolStripMenuItem(LocalizationService.Instance["TrayPlayNow"], null, (_, _) => PlayFirstNowRequested?.Invoke());
        _exitItem = new ToolStripMenuItem(LocalizationService.Instance["TrayExit"], null, (_, _) => ExitRequested?.Invoke());

        menu.Items.Add(_openItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(_playNowItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = CreateAppIcon(),
            Text = "GymAnnouncer",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public void UpdatePauseState(bool isPaused)
    {
        if (_pauseItem == null) return;
        _pauseItem.Text = isPaused
            ? LocalizationService.Instance["TrayResume"]
            : LocalizationService.Instance["TrayPause"];
    }

    public void RefreshLocalization()
    {
        if (_openItem != null) _openItem.Text = LocalizationService.Instance["TrayOpen"];
        if (_playNowItem != null) _playNowItem.Text = LocalizationService.Instance["TrayPlayNow"];
        if (_exitItem != null) _exitItem.Text = LocalizationService.Instance["TrayExit"];
    }

    public void ShowInfo(string title, string message)
        => ShowBalloon(title, message, ToolTipIcon.Info);

    public void ShowWarning(string title, string message)
        => ShowBalloon(title, message, ToolTipIcon.Warning);

    public void ShowError(string title, string message)
        => ShowBalloon(title, message, ToolTipIcon.Error);

    private void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        try
        {
            _notifyIcon?.ShowBalloonTip(4000, title, message, icon);
        }
        catch
        {
            // Ignore tray balloon failures
        }
    }

    private static Icon CreateAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo != null)
            {
                using var s = streamInfo.Stream;
                return new Icon(s);
            }
        }
        catch { /* fallback */ }

        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(Color.FromArgb(0, 122, 255));
        g.FillEllipse(bg, 1, 1, 30, 30);
        using var pen = new Pen(Color.White, 2.5f);
        g.DrawArc(pen, 8, 8, 16, 16, -45, 90);
        g.FillEllipse(Brushes.White, 10, 12, 6, 8);
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
    }
}
