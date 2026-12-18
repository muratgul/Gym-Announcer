using System.Windows;
using GymAnnouncer.Core.Models;
using Microsoft.Win32;

namespace GymAnnouncer.App.Services;

public static class ThemeManager
{
    public static bool IsDarkActive { get; private set; }

    public static void ApplyTheme(AppThemeMode mode, Window? mainWindow = null)
    {
        bool isDark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            AppThemeMode.System => IsSystemDarkTheme(),
            _ => false
        };

        IsDarkActive = isDark;
        var themeUri = new Uri(isDark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml", UriKind.Relative);
        var newDict = new ResourceDictionary { Source = themeUri };

        var merged = System.Windows.Application.Current.Resources.MergedDictionaries;
        // Keep iOSControls.xaml, replace theme dictionary at index 0
        var existingTheme = merged.FirstOrDefault(d =>
            d.Source != null && (d.Source.OriginalString.Contains("LightTheme.xaml") || d.Source.OriginalString.Contains("DarkTheme.xaml")));

        if (existingTheme != null)
        {
            var idx = merged.IndexOf(existingTheme);
            merged[idx] = newDict;
        }
        else
        {
            merged.Insert(0, newDict);
        }

        if (mainWindow != null)
        {
            DwmBackdropHelper.ApplyBackdrop(mainWindow, isDark);
        }
    }

    public static bool IsSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int intVal)
                return intVal == 0;
        }
        catch
        {
            // Default light
        }
        return false;
    }
}
