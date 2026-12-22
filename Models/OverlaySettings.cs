using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PerfMonitor.Models;

public enum AppThemeMode
{
    System = 0,
    Dark = 1,
    Light = 2
}

public sealed class OverlaySettings : INotifyPropertyChanged
{
    private bool _showCpu = true;
    private bool _showGpu = true;
    private bool _showRam = true;
    private bool _showDisk = true;
    private bool _showNetwork = true;
    private bool _showTemperatures = true;
    private bool _horizontalLayout;
    private bool _clickThrough;
    private double _opacity = 0.92;
    private double _left = 24;
    private double _top = 24;
    private int _refreshIntervalMs = 1000;
    private double _uiZoom = 1.0;
    private bool _sidebarCollapsed;
    private bool _restoreFansOnExit = true;
    private bool _applySavedFanProfilesOnStartup = true;
    private List<FanProfileConfig> _fanProfiles = [];
    private AppThemeMode _themeMode = AppThemeMode.System;
    private bool _hideToTrayOnMinimize;
    private bool _hideToTrayOnClose;
    private bool _runAsAdminOnStartup;

    public bool ShowCpu
    {
        get => _showCpu;
        set => SetField(ref _showCpu, value);
    }

    public bool ShowGpu
    {
        get => _showGpu;
        set => SetField(ref _showGpu, value);
    }

    public bool ShowRam
    {
        get => _showRam;
        set => SetField(ref _showRam, value);
    }

    public bool ShowDisk
    {
        get => _showDisk;
        set => SetField(ref _showDisk, value);
    }

    public bool ShowNetwork
    {
        get => _showNetwork;
        set => SetField(ref _showNetwork, value);
    }

    public bool ShowTemperatures
    {
        get => _showTemperatures;
        set => SetField(ref _showTemperatures, value);
    }

    public bool HorizontalLayout
    {
        get => _horizontalLayout;
        set => SetField(ref _horizontalLayout, value);
    }

    public bool ClickThrough
    {
        get => _clickThrough;
        set => SetField(ref _clickThrough, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => SetField(ref _opacity, Math.Clamp(value, 0.35, 1.0));
    }

    public double Left
    {
        get => _left;
        set => SetField(ref _left, value);
    }

    public double Top
    {
        get => _top;
        set => SetField(ref _top, value);
    }

    public int RefreshIntervalMs
    {
        get => _refreshIntervalMs;
        set => SetField(ref _refreshIntervalMs, Math.Clamp(value, 500, 5000));
    }

    public double UiZoom
    {
        get => _uiZoom;
        set => SetField(ref _uiZoom, Math.Round(Math.Clamp(value, 0.70, 1.60), 2));
    }

    public bool SidebarCollapsed
    {
        get => _sidebarCollapsed;
        set => SetField(ref _sidebarCollapsed, value);
    }

    public bool RestoreFansOnExit
    {
        get => _restoreFansOnExit;
        set => SetField(ref _restoreFansOnExit, value);
    }

    public bool ApplySavedFanProfilesOnStartup
    {
        get => _applySavedFanProfilesOnStartup;
        set => SetField(ref _applySavedFanProfilesOnStartup, value);
    }

    public List<FanProfileConfig> FanProfiles
    {
        get => _fanProfiles;
        set => SetField(ref _fanProfiles, value ?? []);
    }

    public AppThemeMode ThemeMode
    {
        get => _themeMode;
        set => SetField(ref _themeMode, value);
    }

    public bool HideToTrayOnMinimize
    {
        get => _hideToTrayOnMinimize;
        set => SetField(ref _hideToTrayOnMinimize, value);
    }

    public bool HideToTrayOnClose
    {
        get => _hideToTrayOnClose;
        set => SetField(ref _hideToTrayOnClose, value);
    }

    public bool RunAsAdminOnStartup
    {
        get => _runAsAdminOnStartup;
        set => SetField(ref _runAsAdminOnStartup, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}
