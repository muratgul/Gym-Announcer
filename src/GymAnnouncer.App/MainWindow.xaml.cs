using System.ComponentModel;
using System.Windows;
using GymAnnouncer.App.Services;

namespace GymAnnouncer.App;

public partial class MainWindow : Window
{
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DwmBackdropHelper.ApplyBackdrop(this, ThemeManager.IsDarkActive);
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
        };
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaxRestoreButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e)
        => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
