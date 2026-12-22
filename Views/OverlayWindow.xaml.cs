using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Views;

public partial class OverlayWindow : Window
{
    private readonly OverlaySettings _settings;
    private readonly DispatcherTimer _topmostEnforcerTimer;
    private bool _isInitializing = true;
    private HardwareBrand _cpuBrand = HardwareBrand.Unknown;
    private HardwareBrand _gpuBrand = HardwareBrand.Unknown;

    public event EventHandler? OverlayClosedByUser;

    public OverlayWindow(OverlaySettings settings)
    {
        InitializeComponent();
        _settings = settings;
        DataContext = _settings;

        Left = Math.Max(0, Math.Min(settings.Left, SystemParameters.VirtualScreenWidth - 220));
        Top = Math.Max(0, Math.Min(settings.Top, SystemParameters.VirtualScreenHeight - 120));
        Opacity = _settings.Opacity;

        _settings.PropertyChanged += Settings_PropertyChanged;
        ApplyLayoutMode();
        UpdateEmptyHint();

        // Periodically re-assert HWND_TOPMOST without stealing focus so overlay stays over other windows
        _topmostEnforcerTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _topmostEnforcerTimer.Tick += (_, _) => EnforceTopMost();

        Loaded += (_, _) =>
        {
            _isInitializing = false;
            ThemeManager.ApplyWindowChrome(this);
            ApplyExtendedWindowStyles();
            EnforceTopMost();
            _topmostEnforcerTimer.Start();
        };

        Closed += (_, _) =>
        {
            _topmostEnforcerTimer.Stop();
            _settings.PropertyChanged -= Settings_PropertyChanged;
        };
    }

    public void UpdateMetrics(HardwareSnapshot s)
    {
        var cpuBrand = BrandHelper.DetectCpuBrand(s.CpuName);
        if (cpuBrand != _cpuBrand)
        {
            _cpuBrand = cpuBrand;
            var b = BrandHelper.CreateFrozenBrush(BrandHelper.GetCpuColor(cpuBrand));
            CpuLabel.Foreground = b;
            CpuBar.Foreground = b;
        }

        var gpuBrand = BrandHelper.DetectGpuBrand(s.GpuName);
        if (gpuBrand != _gpuBrand)
        {
            _gpuBrand = gpuBrand;
            var b = BrandHelper.CreateFrozenBrush(BrandHelper.GetGpuColor(gpuBrand));
            GpuLabel.Foreground = b;
            GpuBar.Foreground = b;
        }

        CpuUsageText.Text = $"{s.CpuUsagePercent:F0}%";
        CpuBar.Value = s.CpuUsagePercent;
        CpuTempText.Text = s.CpuTemperatureC.HasValue ? $" · {s.CpuTemperatureC.Value:F0}°C" : " · N/D";
        CpuTempText.Foreground = GetTempBrush(s.CpuTemperatureC);

        GpuUsageText.Text = $"{s.GpuUsagePercent:F0}%";
        GpuBar.Value = s.GpuUsagePercent;
        if (s.GpuTemperatureC.HasValue && s.GpuHotspotTempC.HasValue)
            GpuTempText.Text = $" · {s.GpuTemperatureC.Value:F0}°C (HS {s.GpuHotspotTempC.Value:F0}°C)";
        else if (s.GpuTemperatureC.HasValue)
            GpuTempText.Text = $" · {s.GpuTemperatureC.Value:F0}°C";
        else
            GpuTempText.Text = " · N/D";
        GpuTempText.Foreground = GetTempBrush(s.GpuHotspotTempC ?? s.GpuTemperatureC);

        RamUsageText.Text = $"{s.RamUsagePercent:F0}%";
        RamDetailText.Text = $" ({s.RamUsedGb:F1}/{s.RamTotalGb:F1} GB)";
        RamBar.Value = s.RamUsagePercent;

        DiskUsageText.Text = $"{s.DiskUsagePercent:F0}%";
        DiskBar.Value = s.DiskUsagePercent;
        DiskTempText.Text = s.DiskTemperatureC.HasValue ? $" · {s.DiskTemperatureC.Value:F0}°C" : " · N/D";
        DiskTempText.Foreground = GetTempBrush(s.DiskTemperatureC);

        NetUsageText.Text = $"↓ {HardwareSnapshot.FormatRate(s.NetworkDownloadKbPerSec)}  ↑ {HardwareSnapshot.FormatRate(s.NetworkUploadKbPerSec)}";
        NetBar.Value = s.NetworkUsagePercent;
    }

    private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(OverlaySettings.Opacity):
                Opacity = _settings.Opacity;
                break;
            case nameof(OverlaySettings.HorizontalLayout):
                ApplyLayoutMode();
                break;
            case nameof(OverlaySettings.ClickThrough):
                ApplyExtendedWindowStyles();
                break;
            case nameof(OverlaySettings.ShowCpu):
            case nameof(OverlaySettings.ShowGpu):
            case nameof(OverlaySettings.ShowRam):
            case nameof(OverlaySettings.ShowDisk):
            case nameof(OverlaySettings.ShowNetwork):
                UpdateEmptyHint();
                Dispatcher.BeginInvoke(ApplyLayoutMode, DispatcherPriority.Loaded);
                break;
        }
    }

    private void ApplyLayoutMode()
    {
        bool horizontal = _settings.HorizontalLayout;
        MetricsPanel.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;

        var tiles = new[] { CpuTile, GpuTile, RamTile, DiskTile, NetTile };
        var visibleTiles = tiles.Where(t => t.Visibility == Visibility.Visible).ToList();

        for (int i = 0; i < tiles.Length; i++)
        {
            var tile = tiles[i];
            bool isLastVisible = visibleTiles.Count > 0 && tile == visibleTiles[^1];
            tile.Margin = horizontal
                ? new Thickness(0, 0, isLastVisible ? 0 : 6, 0)
                : new Thickness(0, 0, 0, isLastVisible ? 0 : 5);
            tile.MinWidth = horizontal ? 112 : 210;
        }
    }

    private void UpdateEmptyHint()
    {
        bool anyVisible = _settings.ShowCpu || _settings.ShowGpu || _settings.ShowRam ||
                          _settings.ShowDisk || _settings.ShowNetwork;
        EmptyHintText.Visibility = anyVisible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyExtendedWindowStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;

        if (_settings.ClickThrough)
            exStyle |= NativeMethods.WS_EX_TRANSPARENT;
        else
            exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;

        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
    }

    public void EnforceTopMost()
    {
        if (!IsVisible) return;
        Topmost = true;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private static readonly SolidColorBrush MutedTempBrush = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly SolidColorBrush HotTempBrush = Freeze(Color.FromRgb(255, 118, 118));
    private static readonly SolidColorBrush WarmTempBrush = Freeze(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush CoolTempBrush = Freeze(Color.FromRgb(108, 203, 95));

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static SolidColorBrush GetTempBrush(double? tempC)
    {
        if (!tempC.HasValue || tempC.Value <= 0)
            return MutedTempBrush;
        if (tempC.Value >= 80)
            return HotTempBrush;
        if (tempC.Value >= 65)
            return WarmTempBrush;
        return CoolTempBrush;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_settings.ClickThrough) return;
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch { }
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        EnforceTopMost();
    }

    private void Window_LocationChanged(object sender, EventArgs e)
    {
        if (_isInitializing) return;
        _settings.Left = Left;
        _settings.Top = Top;
    }

    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        QuickSettingsPanel.Visibility = QuickSettingsPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        OverlayClosedByUser?.Invoke(this, EventArgs.Empty);
    }
}
