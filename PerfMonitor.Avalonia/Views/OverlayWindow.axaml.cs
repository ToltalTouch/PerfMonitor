using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PerfMonitor.AvaloniaApp.Models;

namespace PerfMonitor.AvaloniaApp.Views;

public partial class OverlayWindow : Window
{
    private readonly CrossSettings _settings;

    public event EventHandler? ClosedByUser;

    public OverlayWindow() : this(new CrossSettings()) { }

    public OverlayWindow(CrossSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        _settings.PropertyChanged += OnSettingsChanged;
        ApplySettings();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e) => ApplySettings();

    public void ApplySettings()
    {
        Opacity = _settings.Opacity;
        MetricsPanel.Orientation = _settings.HorizontalLayout ? Orientation.Horizontal : Orientation.Vertical;
        CpuTile.IsVisible = _settings.ShowCpu;
        GpuTile.IsVisible = _settings.ShowGpu;
        RamTile.IsVisible = _settings.ShowRam;
        DiskTile.IsVisible = _settings.ShowDisk;
        NetTile.IsVisible = _settings.ShowNetwork;
    }

    public void UpdateMetrics(CrossHardwareSnapshot s)
    {
        var cpuColor = CrossHardwareSnapshot.DetectCpuBrand(s.CpuName) switch
        {
            CrossBrand.Amd => Color.Parse("#EF4444"),
            _ => Color.Parse("#00A2FF")
        };
        CpuLbl.Foreground = new SolidColorBrush(cpuColor);
        CpuBar.Foreground = new SolidColorBrush(cpuColor);

        var gpuColor = CrossHardwareSnapshot.DetectGpuBrand(s.GpuName) switch
        {
            CrossBrand.Nvidia => Color.Parse("#76B900"),
            CrossBrand.Amd => Color.Parse("#EF4444"),
            CrossBrand.Intel => Color.Parse("#00A2FF"),
            _ => Color.Parse("#0D9488")
        };
        GpuLbl.Foreground = new SolidColorBrush(gpuColor);
        GpuBar.Foreground = new SolidColorBrush(gpuColor);

        string cpuTemp = _settings.ShowTemperatures && s.CpuTempC.HasValue ? $" · {s.CpuTempC.Value:F0}°C" : "";
        CpuVal.Text = $"{s.CpuUsagePercent:F0}%{cpuTemp}";
        CpuBar.Value = s.CpuUsagePercent;

        string gpuTemp = _settings.ShowTemperatures && s.GpuTempC.HasValue ? $" · {s.GpuTempC.Value:F0}°C" : "";
        GpuVal.Text = $"{s.GpuUsagePercent:F0}%{gpuTemp}";
        GpuBar.Value = s.GpuUsagePercent;

        RamVal.Text = $"{s.RamUsagePercent:F0}% ({s.RamUsedGb:F1}/{s.RamTotalGb:F1} GB)";
        RamBar.Value = s.RamUsagePercent;

        string diskTemp = _settings.ShowTemperatures && s.DiskTempC.HasValue ? $" · {s.DiskTempC.Value:F0}°C" : "";
        DiskVal.Text = $"{s.DiskUsagePercent:F0}%{diskTemp}";
        DiskBar.Value = s.DiskUsagePercent;

        NetVal.Text = $"↓ {CrossHardwareSnapshot.FormatRate(s.NetDownKbSec)}  ↑ {CrossHardwareSnapshot.FormatRate(s.NetUpKbSec)}";
        NetBar.Value = s.NetUsagePercent;
    }

    private void Window_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void CloseBtn_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Hide();
        ClosedByUser?.Invoke(this, EventArgs.Empty);
    }
}
