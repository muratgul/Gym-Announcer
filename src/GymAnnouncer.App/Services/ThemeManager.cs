using System.Windows;
using System.Windows.Media;
using GymAnnouncer.Core.Models;
using Microsoft.Win32;

namespace GymAnnouncer.App.Services;

public static class ThemeManager
{
    private static AppThemeMode _currentMode = AppThemeMode.System;
    private static AppAccentColor _currentAccent = AppAccentColor.Blue;
    private static bool _systemEventsSubscribed;

    public static bool IsDarkActive { get; private set; }

    public static void ApplyTheme(AppThemeMode mode, Window? mainWindow = null)
        => ApplyTheme(mode, _currentAccent, mainWindow);

    public static void ApplyTheme(AppThemeMode mode, AppAccentColor accent, Window? mainWindow = null)
    {
        _currentMode = mode;
        _currentAccent = accent;
        EnsureSystemThemeSubscription();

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

        ApplyAccentOverrides(newDict, accent, isDark);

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

    private static void ApplyAccentOverrides(ResourceDictionary dict, AppAccentColor accent, bool isDark)
    {
        var accentColor = GetAccentColor(accent, isDark);
        var tintedColor = System.Windows.Media.Color.FromArgb(isDark ? (byte)0x26 : (byte)0x18, accentColor.R, accentColor.G, accentColor.B);

        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();
        var tintedBrush = new SolidColorBrush(tintedColor);
        tintedBrush.Freeze();

        dict["IosBlueColor"] = accentColor;
        dict["IosBlueBrush"] = accentBrush;
        dict["TintedBlueBrush"] = tintedBrush;
    }

    public static System.Windows.Media.Color GetAccentColor(AppAccentColor accent, bool isDark) => accent switch
    {
        AppAccentColor.Purple => isDark ? System.Windows.Media.Color.FromRgb(0xBF, 0x5A, 0xF2) : System.Windows.Media.Color.FromRgb(0xAF, 0x52, 0xDE),
        AppAccentColor.Green => isDark ? System.Windows.Media.Color.FromRgb(0x30, 0xD1, 0x58) : System.Windows.Media.Color.FromRgb(0x34, 0xC7, 0x59),
        AppAccentColor.Orange => isDark ? System.Windows.Media.Color.FromRgb(0xFF, 0x9F, 0x0A) : System.Windows.Media.Color.FromRgb(0xFF, 0x95, 0x00),
        AppAccentColor.Red => isDark ? System.Windows.Media.Color.FromRgb(0xFF, 0x45, 0x3A) : System.Windows.Media.Color.FromRgb(0xFF, 0x3B, 0x30),
        AppAccentColor.Teal => isDark ? System.Windows.Media.Color.FromRgb(0x40, 0xCB, 0xE0) : System.Windows.Media.Color.FromRgb(0x30, 0xB0, 0xC7),
        _ => isDark ? System.Windows.Media.Color.FromRgb(0x0A, 0x84, 0xFF) : System.Windows.Media.Color.FromRgb(0x00, 0x7A, 0xFF)
    };

    private static void EnsureSystemThemeSubscription()
    {
        if (_systemEventsSubscribed) return;
        _systemEventsSubscribed = true;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || _currentMode != AppThemeMode.System)
            return;

        var app = System.Windows.Application.Current;
        if (app == null) return;

        app.Dispatcher.InvokeAsync(() =>
        {
            if (_currentMode == AppThemeMode.System)
            {
                ApplyTheme(AppThemeMode.System, _currentAccent, app.MainWindow);
            }
        });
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
