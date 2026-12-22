using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using PerfMonitor.AvaloniaApp.Models;
using PerfMonitor.AvaloniaApp.Services;
using PerfMonitor.AvaloniaApp.Views;

namespace PerfMonitor.AvaloniaApp;

public partial class MainWindow : Window
{
    private readonly CrossSettings _settings;
    private readonly CrossHardwareService _hwService = new();
    private readonly CrossProcessService _procService = new();
    private readonly DispatcherTimer _timer;
    private readonly ObservableCollection<CrossFanChannel> _fans = [];
    private readonly ObservableCollection<CrossSensorEntry> _sensors = [];
    private readonly Dictionary<string, CrossSensorEntry> _sensorMap = [];

    private OverlayWindow? _overlay;
    private CrossRankFilter _activeFilter = CrossRankFilter.Cpu;
    private string _activePage = "Overview";
    private bool _procMinimized;
    private bool _isPolling;
    private bool _initializing = true;
    private bool _forceExit;

    public MainWindow() : this(CrossSettingsService.Load()) { }

    public MainWindow(CrossSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        PlatformBadgeText.Text = OperatingSystem.IsLinux() ? "Linux Native (Avalonia)" : "Windows (Avalonia)";
        FansItems.ItemsSource = _fans;
        SensorsDataGrid.ItemsSource = _sensors;

        // Restore saved settings to UI
        ChkOvCpu.IsChecked = _settings.ShowCpu;
        ChkOvGpu.IsChecked = _settings.ShowGpu;
        ChkOvRam.IsChecked = _settings.ShowRam;
        ChkOvDisk.IsChecked = _settings.ShowDisk;
        ChkOvNet.IsChecked = _settings.ShowNetwork;
        ChkOvTemp.IsChecked = _settings.ShowTemperatures;
        ChkOvHoriz.IsChecked = _settings.HorizontalLayout;
        OvOpacitySlider.Value = _settings.Opacity;
        ThemeCombo.SelectedIndex = (int)_settings.ThemeMode;
        RateCombo.SelectedIndex = _settings.RefreshIntervalMs switch { 500 => 0, 2000 => 2, 3000 => 3, _ => 1 };
        ChkTrayMin.IsChecked = _settings.HideToTrayOnMinimize;
        ChkTrayClose.IsChecked = _settings.HideToTrayOnClose;

        ApplyZoom(_settings.UiZoom, save: false);
        ApplySidebar(_settings.SidebarCollapsed, save: false);
        _initializing = false;

        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized && _settings.HideToTrayOnMinimize)
                HideToTray();
        };

        // Global Zoom shortcuts: Ctrl+Wheel, Ctrl+Plus/Minus/0
        AddHandler(PointerWheelChangedEvent, OnWindowPointerWheel, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.RefreshIntervalMs) };
        _timer.Tick += async (_, _) => await RefreshAsync();

        Opened += async (_, _) =>
        {
            await Task.Run(() => _hwService.Initialize());
            RescanFans();
            SpecsItems.ItemsSource = await Task.Run(() => _hwService.CollectHardwareSpecs());
            await RefreshAsync();
            _timer.Start();
        };

        Closing += (_, e) =>
        {
            if (!_forceExit && _settings.HideToTrayOnClose)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            _timer.Stop();
            CrossSettingsService.Save(_settings);
            _overlay?.Close();
        };
    }

    private void OnWindowPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        ApplyZoom(_settings.UiZoom + (e.Delta.Y > 0 ? 0.05 : -0.05), save: true);
        e.Handled = true;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (e.Key is Key.OemPlus or Key.Add) { ApplyZoom(_settings.UiZoom + 0.10, save: true); e.Handled = true; }
        else if (e.Key is Key.OemMinus or Key.Subtract) { ApplyZoom(_settings.UiZoom - 0.10, save: true); e.Handled = true; }
        else if (e.Key is Key.D0 or Key.NumPad0) { ApplyZoom(1.0, save: true); e.Handled = true; }
    }

    private void ApplyZoom(double zoom, bool save)
    {
        double clamped = Math.Round(Math.Clamp(zoom, 0.70, 1.60), 2);
        ZoomContainer.LayoutTransform = new ScaleTransform(clamped, clamped);
        ZoomLblBtn.Content = $"{Math.Round(clamped * 100):F0}%";
        if (save) { _settings.UiZoom = clamped; CrossSettingsService.Save(_settings); }
    }

    private void ZoomIn_Click(object? s, RoutedEventArgs e) => ApplyZoom(_settings.UiZoom + 0.10, true);
    private void ZoomOut_Click(object? s, RoutedEventArgs e) => ApplyZoom(_settings.UiZoom - 0.10, true);
    private void ZoomReset_Click(object? s, RoutedEventArgs e) => ApplyZoom(1.0, true);

    private void SidebarToggle_Click(object? s, RoutedEventArgs e) => ApplySidebar(!_settings.SidebarCollapsed, true);

    private void ApplySidebar(bool collapsed, bool save)
    {
        SidebarBorder.Width = collapsed ? 56 : 196;
        BrandTitleText.IsVisible = !collapsed;
        LblOverview.IsVisible = !collapsed;
        LblDashboard.IsVisible = !collapsed;
        LblProcesses.IsVisible = !collapsed;
        LblFans.IsVisible = !collapsed;
        LblHardware.IsVisible = !collapsed;
        LblSettings.IsVisible = !collapsed;
        if (save) { _settings.SidebarCollapsed = collapsed; CrossSettingsService.Save(_settings); }
    }

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string page }) return;
        _activePage = page;

        OverviewHostGrid.IsVisible = page is "Overview" or "Processes";
        DetailedDashPage.IsVisible = page == "Dashboard";
        FansPage.IsVisible = page == "Fans";
        HardwareSensorsPage.IsVisible = page == "Hardware";
        SettingsPage.IsVisible = page == "Settings";

        if (page == "Overview")
        {
            PageHeaderTitle.Text = "Visão Geral";
            OverviewCardsScroll.IsVisible = true;
            MinProcBtn.IsVisible = true;
            ApplyOverviewSplit();
        }
        else if (page == "Processes")
        {
            PageHeaderTitle.Text = "Processos e Ranking";
            OverviewCardsScroll.IsVisible = false;
            OvSplitter.IsVisible = false;
            MinProcBtn.IsVisible = false;
            ProcFilterBar.IsVisible = true;
            ProcessesGrid.IsVisible = true;
            OverviewHostGrid.RowDefinitions[0].Height = new GridLength(0);
            OverviewHostGrid.RowDefinitions[1].Height = new GridLength(0);
            OverviewHostGrid.RowDefinitions[2].Height = new GridLength(1, GridUnitType.Star);
        }
        else if (page == "Dashboard") PageHeaderTitle.Text = "Dashboard Detalhado";
        else if (page == "Fans") PageHeaderTitle.Text = "Controle de Fans";
        else if (page == "Hardware") PageHeaderTitle.Text = "Peças do PC & HWMonitor";
        else if (page == "Settings") PageHeaderTitle.Text = "Configurações";
    }

    private void MinProcBtn_Click(object? s, RoutedEventArgs e)
    {
        _procMinimized = !_procMinimized;
        ApplyOverviewSplit();
    }

    private void ApplyOverviewSplit()
    {
        if (_procMinimized)
        {
            ProcFilterBar.IsVisible = false;
            ProcessesGrid.IsVisible = false;
            OvSplitter.IsVisible = false;
            OverviewHostGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            OverviewHostGrid.RowDefinitions[1].Height = new GridLength(0);
            OverviewHostGrid.RowDefinitions[2].Height = GridLength.Auto;
            MinProcBtn.Content = "▴ Expandir Processos";
        }
        else
        {
            ProcFilterBar.IsVisible = true;
            ProcessesGrid.IsVisible = true;
            OvSplitter.IsVisible = true;
            OverviewHostGrid.RowDefinitions[0].Height = new GridLength(1.1, GridUnitType.Star);
            OverviewHostGrid.RowDefinitions[1].Height = new GridLength(8);
            OverviewHostGrid.RowDefinitions[2].Height = new GridLength(1, GridUnitType.Star);
            MinProcBtn.Content = "▾ Minimizar Processos";
        }
    }

    private async Task RefreshAsync()
    {
        if (_isPolling) return;
        _isPolling = true;
        try
        {
            var filter = _activeFilter;
            string search = ProcSearchBox.Text ?? "";
            bool group = GroupAppsCheck.IsChecked == true;

            var (snap, procs, rawSensors) = await Task.Run(() =>
            {
                var hw = _hwService.CollectSnapshot();
                var pr = _procService.CollectProcesses(filter, search, group, hw.RamTotalGb);
                var sn = _hwService.ReadAllSensors(hw);
                return (hw, pr, sn);
            });

            UpdateUi(snap, procs, rawSensors);
            _hwService.UpdateFanReadings(_fans, snap);
            if (_overlay is { IsVisible: true }) _overlay.UpdateMetrics(snap);
        }
        catch (Exception ex)
        {
            FooterStatusText.Text = $"Aviso: {ex.Message}";
        }
        finally { _isPolling = false; }
    }

    private void UpdateUi(CrossHardwareSnapshot s, List<CrossProcessInfo> procs,
        List<(string Id, string Hardware, string Group, string Name, double Value, string Unit, string Format)> rawSensors)
    {
        PageHeaderSubtitle.Text = $"Atualizado às {s.Timestamp:HH:mm:ss} • {RuntimeInformation.OSDescription}";

        // Brand colors for CPU & GPU
        var cpuColor = CrossHardwareSnapshot.DetectCpuBrand(s.CpuName) == CrossBrand.Amd ? Color.Parse("#EF4444") : Color.Parse("#00A2FF");
        var gpuColor = CrossHardwareSnapshot.DetectGpuBrand(s.GpuName) switch
        {
            CrossBrand.Nvidia => Color.Parse("#76B900"),
            CrossBrand.Amd => Color.Parse("#EF4444"),
            CrossBrand.Intel => Color.Parse("#00A2FF"),
            _ => Color.Parse("#0D9488")
        };

        OvCpuTitle.Foreground = new SolidColorBrush(cpuColor);
        OvCpuChart.AccentColor = cpuColor;
        DdCpuUseChart.AccentColor = cpuColor;
        OvGpuTitle.Foreground = new SolidColorBrush(gpuColor);
        OvGpuChart.AccentColor = gpuColor;
        DdGpuUseChart.AccentColor = gpuColor;

        // Overview Cards
        OvCpuName.Text = s.CpuName;
        OvCpuPct.Text = $"{s.CpuUsagePercent:F1}%";
        OvCpuTemp.Text = s.CpuTempC.HasValue ? $"{s.CpuTempC.Value:F1} °C" : "N/D";
        OvCpuChart.AddSample(s.CpuUsagePercent, s.CpuTempC);

        OvGpuName.Text = s.GpuName;
        OvGpuPct.Text = $"{s.GpuUsagePercent:F1}%";
        OvGpuTemp.Text = s.GpuTempC.HasValue ? $"{s.GpuTempC.Value:F1} °C" : "N/D";
        OvGpuChart.AddSample(s.GpuUsagePercent, s.GpuTempC);

        OvRamInfo.Text = s.RamHardwareInfo;
        OvRamGb.Text = $"{s.RamUsedGb:F1} / {s.RamTotalGb:F1} GB";
        OvRamPct.Text = $"{s.RamUsagePercent:F1}%";
        OvRamChart.AddSample(s.RamUsagePercent, s.RamTempC);

        OvDiskName.Text = s.DiskName;
        OvDiskPct.Text = $"{s.DiskUsagePercent:F1}%";
        OvDiskTemp.Text = s.DiskTempC.HasValue ? $"{s.DiskTempC.Value:F1} °C" : "N/D";
        OvDiskChart.AddSample(s.DiskUsagePercent, s.DiskTempC);

        OvNetName.Text = s.NetAdapterName;
        OvNetDown.Text = $"↓ {CrossHardwareSnapshot.FormatRate(s.NetDownKbSec)}";
        OvNetUp.Text = $"↑ {CrossHardwareSnapshot.FormatRate(s.NetUpKbSec)}";
        OvNetChart.AddSample(s.NetTotalKbSec);

        // Detailed Dashboard
        DdCpuHeader.Text = $"CPU — {s.CpuName} ({s.PhysicalCores}C / {s.LogicalThreads}T)";
        DdCpuUseLbl.Text = $"Uso CPU: {s.CpuUsagePercent:F1}%";
        DdCpuUseChart.AddSample(s.CpuUsagePercent);
        DdCpuTempLbl.Text = s.CpuTempC.HasValue ? $"Temperatura: {s.CpuTempC.Value:F1} °C" : "Temperatura: N/D";
        DdCpuTempChart.AddSample(s.CpuTempC ?? 0);
        DdCpuPwrLbl.Text = s.CpuPowerWatts.HasValue ? $"Consumo: {s.CpuPowerWatts.Value:F1} W" : "Consumo: N/D";
        DdCpuPwrChart.AddSample(s.CpuPowerWatts ?? 0);

        DdGpuHeader.Text = $"GPU — {s.GpuName}";
        DdGpuUseLbl.Text = $"Uso GPU: {s.GpuUsagePercent:F1}%";
        DdGpuUseChart.AddSample(s.GpuUsagePercent);
        DdGpuTempLbl.Text = s.GpuTempC.HasValue ? $"Temperatura GPU: {s.GpuTempC.Value:F1} °C" : "Temperatura GPU: N/D";
        DdGpuTempChart.AddSample(s.GpuTempC ?? 0);
        DdGpuVramLbl.Text = s.GpuVramTotalMb.HasValue ? $"VRAM: {s.GpuVramUsedMb:F0} / {s.GpuVramTotalMb:F0} MB ({s.GpuVramPercent:F0}%)" : "VRAM: N/D";
        DdGpuVramChart.AddSample(s.GpuVramPercent);
        DdGpuPwrLbl.Text = s.GpuPowerWatts.HasValue ? $"Consumo GPU: {s.GpuPowerWatts.Value:F1} W" : "Consumo GPU: N/D";
        DdGpuPwrChart.AddSample(s.GpuPowerWatts ?? 0);

        DdRamLbl.Text = $"Memória RAM: {s.RamUsagePercent:F1}% ({s.RamUsedGb:F1} / {s.RamTotalGb:F1} GB)";
        DdRamChart.AddSample(s.RamUsagePercent);
        DdDiskLbl.Text = $"Disco (L+E): {CrossHardwareSnapshot.FormatRate(s.DiskTotalKbSec)}";
        DdDiskChart.AddSample(s.DiskTotalKbSec);
        DdNetLbl.Text = $"Rede (↓+↑): {CrossHardwareSnapshot.FormatRate(s.NetTotalKbSec)}";
        DdNetChart.AddSample(s.NetTotalKbSec);

        // Processes
        ProcessesGrid.ItemsSource = procs;
        ProcHeaderLabel.Text = $"Processos ({procs.Count})";

        // HWMonitor live sensor rows
        foreach (var r in rawSensors)
        {
            if (_sensorMap.TryGetValue(r.Id, out var existing)) existing.Update(r.Value);
            else
            {
                var entry = new CrossSensorEntry { Id = r.Id, Hardware = r.Hardware, Group = r.Group, Name = r.Name, Unit = r.Unit, Format = r.Format };
                entry.Update(r.Value, reset: true);
                _sensorMap[r.Id] = entry;
                _sensors.Add(entry);
            }
        }
    }

    private void RankFilter_Click(object? s, RoutedEventArgs e)
    {
        if (s is RadioButton { Tag: string tag } && Enum.TryParse<CrossRankFilter>(tag, out var f))
        {
            _activeFilter = f;
            _ = RefreshAsync();
        }
    }

    private void GroupApps_Changed(object? s, RoutedEventArgs e) => _ = RefreshAsync();
    private void ProcSearch_Changed(object? s, TextChangedEventArgs e) => _ = RefreshAsync();
    private void ProcessesGrid_SelectionChanged(object? s, SelectionChangedEventArgs e) => EndTaskBtn.IsEnabled = ProcessesGrid.SelectedItem is CrossProcessInfo;

    private void EndTask_Click(object? s, RoutedEventArgs e)
    {
        if (ProcessesGrid.SelectedItem is not CrossProcessInfo info) return;
        var (_, msg) = CrossProcessService.TryKill(info);
        FooterStatusText.Text = msg;
        _ = RefreshAsync();
    }

    private void RescanFans()
    {
        _fans.Clear();
        foreach (var f in _hwService.DiscoverFans()) _fans.Add(f);
        FansSummaryText.Text = $"{_fans.Count} porta(s) de fan detectada(s)";
    }

    private void RescanFans_Click(object? s, RoutedEventArgs e) => RescanFans();

    private void FanAuto_Click(object? s, RoutedEventArgs e)
    {
        if (s is Button { Tag: CrossFanChannel ch }) { ch.Mode = CrossFanMode.Auto; var (_, err) = _hwService.ApplyFanControl(ch); if (err != null) FooterStatusText.Text = err; }
    }

    private void FanManual_Click(object? s, RoutedEventArgs e)
    {
        if (s is Button { Tag: CrossFanChannel ch }) { ch.Mode = CrossFanMode.Manual; var (_, err) = _hwService.ApplyFanControl(ch); if (err != null) FooterStatusText.Text = err; }
    }

    private void FanSlider_Changed(object? s, RangeBaseValueChangedEventArgs e)
    {
        if (s is Slider { Tag: CrossFanChannel ch } && ch.Mode == CrossFanMode.Manual)
        {
            var (_, err) = _hwService.ApplyFanControl(ch);
            if (err != null) FooterStatusText.Text = err;
        }
    }

    private void ResetSensors_Click(object? s, RoutedEventArgs e)
    {
        foreach (var entry in _sensors) entry.Update(entry.Current, reset: true);
        FooterStatusText.Text = "Mínimo e Máximo dos sensores zerados.";
    }

    private void ThemeCombo_Changed(object? s, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<CrossThemeMode>(tag, out var mode))
        {
            _settings.ThemeMode = mode;
            App.ApplyThemeVariant(mode);
            CrossSettingsService.Save(_settings);
        }
    }

    private void RateCombo_Changed(object? s, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (RateCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out int ms))
        {
            _settings.RefreshIntervalMs = ms;
            _timer.Interval = TimeSpan.FromMilliseconds(ms);
            CrossSettingsService.Save(_settings);
        }
    }

    private void OverlayToggle_Click(object? s, RoutedEventArgs e)
    {
        if (_overlay is null)
        {
            _overlay = new OverlayWindow(_settings);
            _overlay.ClosedByUser += (_, _) => OverlayToggleBtn.Content = "Janela Suspensa: OFF";
        }
        if (_overlay.IsVisible) { _overlay.Hide(); OverlayToggleBtn.Content = "Janela Suspensa: OFF"; }
        else { _overlay.Show(); OverlayToggleBtn.Content = "Janela Suspensa: ON"; }
    }

    private void OverlayOption_Changed(object? s, RoutedEventArgs e)
    {
        if (_initializing) return;
        _settings.ShowCpu = ChkOvCpu.IsChecked == true;
        _settings.ShowGpu = ChkOvGpu.IsChecked == true;
        _settings.ShowRam = ChkOvRam.IsChecked == true;
        _settings.ShowDisk = ChkOvDisk.IsChecked == true;
        _settings.ShowNetwork = ChkOvNet.IsChecked == true;
        _settings.ShowTemperatures = ChkOvTemp.IsChecked == true;
        _settings.HorizontalLayout = ChkOvHoriz.IsChecked == true;
        CrossSettingsService.Save(_settings);
    }

    private void HideToTray_Click(object? s, RoutedEventArgs e) => HideToTray();

    public void HideToTray()
    {
        ShowInTaskbar = false;
        Hide();
    }

    public void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    public void ToggleOverlayFromTray() => OverlayToggle_Click(null, new RoutedEventArgs());

    public void ExitFromTray()
    {
        _forceExit = true;
        Close();
    }

    private void TrayOption_Changed(object? s, RoutedEventArgs e)
    {
        if (_initializing) return;
        _settings.HideToTrayOnMinimize = ChkTrayMin.IsChecked == true;
        _settings.HideToTrayOnClose = ChkTrayClose.IsChecked == true;
        CrossSettingsService.Save(_settings);
    }

    private void OverlayOpacity_Changed(object? s, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing) return;
        _settings.Opacity = e.NewValue;
        CrossSettingsService.Save(_settings);
    }
}
