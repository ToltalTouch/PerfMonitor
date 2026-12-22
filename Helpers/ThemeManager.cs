using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PerfMonitor.Models;

namespace PerfMonitor.Helpers;

public static class ThemeManager
{
    private static readonly Uri DarkThemeUri = new("Themes/DarkTheme.xaml", UriKind.Relative);
    private static readonly Uri LightThemeUri = new("Themes/LightTheme.xaml", UriKind.Relative);
    public static readonly Uri DarkIconUri = new("pack://application:,,,/Assets/app_icon.ico", UriKind.Absolute);
    public static readonly Uri LightIconUri = new("pack://application:,,,/Assets/app_icon_light.ico", UriKind.Absolute);

    private static ResourceDictionary? _currentThemeDictionary;
    private static AppThemeMode _currentMode = AppThemeMode.System;
    private static bool _listeningSystem;
    private static ImageSource? _darkIconCache;
    private static ImageSource? _lightIconCache;

    public static bool IsDarkActive { get; private set; } = true;

    public static event EventHandler<bool>? ThemeChanged;

    public static ImageSource GetCurrentWindowIcon()
    {
        if (IsDarkActive)
        {
            if (_darkIconCache is null)
            {
                _darkIconCache = BitmapFrame.Create(DarkIconUri);
                _darkIconCache.Freeze();
            }
            return _darkIconCache;
        }
        else
        {
            if (_lightIconCache is null)
            {
                _lightIconCache = BitmapFrame.Create(LightIconUri);
                _lightIconCache.Freeze();
            }
            return _lightIconCache;
        }
    }

    public static Uri GetCurrentIconUri() => IsDarkActive ? DarkIconUri : LightIconUri;

    public static void ApplyWindowChrome(Window window)
    {
        try
        {
            window.Icon = GetCurrentWindowIcon();
        }
        catch { }

        ApplyTitleBarToWindow(window);
    }

    public static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? val = key?.GetValue("AppsUseLightTheme");
            if (val is int intVal)
                return intVal == 0;
        }
        catch { }

        return true; // Default to dark if key unavailable
    }

    public static void ApplyTheme(AppThemeMode mode)
    {
        _currentMode = mode;

        if (!_listeningSystem)
        {
            _listeningSystem = true;
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        }

        bool useDark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => IsWindowsDarkMode()
        };

        ApplyResolvedTheme(useDark);
    }

    public static void ApplyTitleBarToWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
            NativeMethods.EnableDarkTitleBar(hwnd, IsDarkActive);
    }

    public static void Cleanup()
    {
        if (_listeningSystem)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _listeningSystem = false;
        }
    }

    private static void OnSystemPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_currentMode != AppThemeMode.System)
            return;

        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            bool useDark = IsWindowsDarkMode();
            if (useDark != IsDarkActive)
            {
                Application.Current?.Dispatcher.BeginInvoke(() => ApplyResolvedTheme(useDark));
            }
        }
    }

    private static void ApplyResolvedTheme(bool useDark)
    {
        IsDarkActive = useDark;

        var app = Application.Current;
        if (app is null) return;

        var newDict = new ResourceDictionary { Source = useDark ? DarkThemeUri : LightThemeUri };
        var merged = app.Resources.MergedDictionaries;

        if (_currentThemeDictionary is not null)
        {
            merged.Remove(_currentThemeDictionary);
        }
        else
        {
            // Remove initial theme dictionary loaded from App.xaml if present
            var existing = merged.FirstOrDefault(d =>
                d.Source is not null &&
                (d.Source.OriginalString.Contains("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                 d.Source.OriginalString.Contains("LightTheme.xaml", StringComparison.OrdinalIgnoreCase)));
            if (existing is not null)
                merged.Remove(existing);
        }

        merged.Insert(0, newDict);
        _currentThemeDictionary = newDict;

        foreach (Window win in app.Windows)
        {
            ApplyWindowChrome(win);
        }

        ThemeChanged?.Invoke(null, useDark);
    }
}
