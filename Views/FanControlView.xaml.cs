using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using PerfMonitor.Models;
using PerfMonitor.Services;

namespace PerfMonitor.Views;

public partial class FanControlView : UserControl
{
    private readonly ObservableCollection<FanChannelInfo> _channels = [];
    private HardwareMonitorService? _hardwareService;
    private OverlaySettings? _settings;
    private HardwareSnapshot? _lastSnapshot;
    private bool _suppressEvents;

    public event EventHandler? RequestAdminElevation;
    public event EventHandler<string>? StatusMessage;
    public event EventHandler<int>? FanCountChanged;

    public int DetectedFanCount => _channels.Count;

    public FanControlView()
    {
        InitializeComponent();
        FansItemsControl.ItemsSource = _channels;
    }

    public void Initialize(HardwareMonitorService hardwareService, OverlaySettings settings)
    {
        _hardwareService = hardwareService;
        _settings = settings;

        _suppressEvents = true;
        RestoreOnExitCheck.IsChecked = settings.RestoreFansOnExit;
        ApplyOnStartupCheck.IsChecked = settings.ApplySavedFanProfilesOnStartup;
        _suppressEvents = false;

        AdminNoticeBanner.Visibility = hardwareService.IsAdministrator
            ? Visibility.Collapsed
            : Visibility.Visible;

        RescanFans(applySavedProfiles: settings.ApplySavedFanProfilesOnStartup);
    }

    public void RescanFans(bool applySavedProfiles = false)
    {
        if (_hardwareService is null || _settings is null)
            return;

        _suppressEvents = true;
        try
        {
            var discovered = _hardwareService.DiscoverFanChannels();
            _channels.Clear();

            var savedMap = _settings.FanProfiles
                .Where(p => !string.IsNullOrWhiteSpace(p.ChannelId))
                .GroupBy(p => p.ChannelId)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var ch in discovered)
            {
                if (savedMap.TryGetValue(ch.ChannelId, out var saved))
                {
                    ch.ApplyProfile(saved);
                    if (!applySavedProfiles)
                        ch.Mode = FanControlMode.Auto;
                }
                _channels.Add(ch);
            }

            UpdateSummaryUi();
        }
        finally
        {
            _suppressEvents = false;
        }

        if (applySavedProfiles)
        {
            foreach (var ch in _channels.Where(c => c.IsControllable && c.Mode != FanControlMode.Auto))
            {
                ApplyChannelControl(ch);
            }
        }
    }

    public void UpdateLiveTelemetry(
        HardwareSnapshot snapshot,
        Dictionary<string, (double? Rpm, double? Percent)> telemetry)
    {
        _lastSnapshot = snapshot;

        foreach (var ch in _channels)
        {
            if (telemetry.TryGetValue(ch.ChannelId, out var sample))
            {
                ch.CurrentRpm = sample.Rpm;
                ch.CurrentPercent = sample.Percent;
            }

            // Drive Curve mode dynamically based on latest temperature snapshot
            if (ch.IsControllable && ch.Mode == FanControlMode.Curve && _hardwareService is not null)
            {
                double? temp = GetSourceTemperature(snapshot, ch.TempSource);
                ch.LastSourceTempC = temp;
                double target = ch.ComputeCurveTarget(temp);

                if (!ch.AppliedTargetPercent.HasValue || Math.Abs(ch.AppliedTargetPercent.Value - target) >= 1.0)
                {
                    var (ok, _) = _hardwareService.ApplyFanControl(ch.ChannelId, FanControlMode.Curve, target);
                    if (ok)
                        ch.AppliedTargetPercent = target;
                }
            }
        }
    }

    public void OnApplicationClosing()
    {
        SaveFanProfiles();
        if (_settings?.RestoreFansOnExit == true && _hardwareService is not null)
        {
            _hardwareService.ResetAllFansToDefault();
        }
    }

    private void UpdateSummaryUi()
    {
        int total = _channels.Count;
        int controllable = _channels.Count(c => c.IsControllable);
        int mbCount = _channels.Count(c => c.Category == "Placa-mãe");
        int gpuCount = _channels.Count(c => c.Category == "GPU");
        int ctrlCount = _channels.Count(c => c.Category == "Controlador");

        PortsSummaryText.Text = total == 1
            ? $"1 porta detectada ({controllable} controlável)"
            : $"{total} portas detectadas ({controllable} controláveis)";

        var parts = new List<string>();
        if (mbCount > 0) parts.Add($"Placa-mãe: {mbCount}");
        if (gpuCount > 0) parts.Add($"GPU: {gpuCount}");
        if (ctrlCount > 0) parts.Add($"Controladores: {ctrlCount}");

        PortsBreakdownText.Text = parts.Count > 0
            ? string.Join("  •  ", parts)
            : "Nenhuma porta de fan exposta atualmente";

        EmptyFansPanel.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        FanCountChanged?.Invoke(this, total);
    }

    private void ApplyChannelControl(FanChannelInfo ch)
    {
        if (_hardwareService is null || !ch.IsControllable)
            return;

        double target = ch.Mode switch
        {
            FanControlMode.Manual => ch.ManualPercent,
            FanControlMode.Curve => ch.ComputeCurveTarget(
                _lastSnapshot is not null ? GetSourceTemperature(_lastSnapshot, ch.TempSource) : null),
            _ => 0
        };

        var (ok, err) = _hardwareService.ApplyFanControl(ch.ChannelId, ch.Mode, target);
        if (ok)
        {
            ch.AppliedTargetPercent = ch.Mode == FanControlMode.Auto ? null : target;
            if (_lastSnapshot is not null && ch.Mode == FanControlMode.Curve)
                ch.LastSourceTempC = GetSourceTemperature(_lastSnapshot, ch.TempSource);

            string msg = ch.Mode switch
            {
                FanControlMode.Auto => $"{ch.DisplayName}: restaurado para Automático (BIOS/Driver).",
                FanControlMode.Manual => $"{ch.DisplayName}: velocidade manual definida para {target:F0}%.",
                FanControlMode.Curve => $"{ch.DisplayName}: curva por {FanChannelInfo.GetSourceLabel(ch.TempSource)} ativa ({target:F0}%).",
                _ => string.Empty
            };
            StatusMessage?.Invoke(this, msg);
        }
        else if (!string.IsNullOrWhiteSpace(err))
        {
            StatusMessage?.Invoke(this, $"Erro ao controlar {ch.DisplayName}: {err}");
        }

        SaveFanProfiles();
    }

    private void SaveFanProfiles()
    {
        if (_settings is null) return;
        _settings.FanProfiles = _channels.Select(c => c.ToProfile()).ToList();
        SettingsService.Save(_settings);
    }

    private static double? GetSourceTemperature(HardwareSnapshot s, FanTempSource source) => source switch
    {
        FanTempSource.Cpu => s.CpuTemperatureC,
        FanTempSource.GpuCore => s.GpuTemperatureC,
        FanTempSource.GpuHotspot => s.GpuHotspotTempC ?? s.GpuTemperatureC,
        FanTempSource.Disk => s.DiskTemperatureC,
        FanTempSource.Motherboard => s.MotherboardTemperatureC,
        _ => s.CpuTemperatureC
    };

    private void ModeAuto_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || sender is not FrameworkElement { Tag: FanChannelInfo ch }) return;
        ch.Mode = FanControlMode.Auto;
        ApplyChannelControl(ch);
    }

    private void ModeManual_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || sender is not FrameworkElement { Tag: FanChannelInfo ch }) return;
        ch.Mode = FanControlMode.Manual;
        ApplyChannelControl(ch);
    }

    private void ModeCurve_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || sender is not FrameworkElement { Tag: FanChannelInfo ch }) return;
        ch.Mode = FanControlMode.Curve;
        ApplyChannelControl(ch);
    }

    private void ManualSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || sender is not FrameworkElement { Tag: FanChannelInfo ch }) return;
        if (ch.Mode == FanControlMode.Manual)
            ApplyChannelControl(ch);
    }

    private void PresetSpeedBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.DataContext is not FanChannelInfo ch) return;
        if (!double.TryParse(btn.Tag?.ToString(), out double pct)) return;

        _suppressEvents = true;
        ch.Mode = FanControlMode.Manual;
        ch.ManualPercent = pct;
        _suppressEvents = false;

        ApplyChannelControl(ch);
    }

    private void CurveSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || sender is not FrameworkElement { Tag: FanChannelInfo ch }) return;
        if (ch.Mode == FanControlMode.Curve)
            ApplyChannelControl(ch);
    }

    private void CurveConfig_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || sender is not FrameworkElement { Tag: FanChannelInfo ch }) return;
        if (ch.Mode == FanControlMode.Curve)
            ApplyChannelControl(ch);
    }

    private void RenameFanBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FanChannelInfo ch }) return;

        var dialog = new Window
        {
            Title = "Renomear Porta de Fan",
            Width = 360,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this),
            ResizeMode = ResizeMode.NoResize,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(32, 32, 32)),
            Foreground = System.Windows.Media.Brushes.White
        };

        var input = new TextBox
        {
            Text = ch.CustomName,
            Style = (Style)Application.Current.FindResource("DarkTextBoxStyle"),
            Height = 30,
            Margin = new Thickness(0, 6, 0, 12)
        };

        var okBtn = new Button
        {
            Content = "Salvar",
            IsDefault = true,
            Width = 82,
            Style = (Style)Application.Current.FindResource("ModernButtonStyle"),
            Margin = new Thickness(6, 0, 0, 0)
        };
        var cancelBtn = new Button
        {
            Content = "Cancelar",
            IsCancel = true,
            Width = 82,
            Style = (Style)Application.Current.FindResource("ModernButtonStyle")
        };

        okBtn.Click += (_, _) => dialog.DialogResult = true;

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        btns.Children.Add(cancelBtn);
        btns.Children.Add(okBtn);

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = $"Nome personalizado para '{ch.DefaultPortName}' (vazio = padrão):",
            FontSize = 12,
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(200, 200, 200)),
            TextWrapping = TextWrapping.Wrap
        });
        root.Children.Add(input);
        root.Children.Add(btns);
        dialog.Content = root;

        input.Focus();
        input.SelectAll();

        if (dialog.ShowDialog() == true)
        {
            ch.CustomName = input.Text.Trim();
            SaveFanProfiles();
        }
    }

    private void RescanBtn_Click(object sender, RoutedEventArgs e)
    {
        RescanFans(applySavedProfiles: false);
        StatusMessage?.Invoke(this, $"Escaneamento concluído: {_channels.Count} porta(s) de fan detectada(s).");
    }

    private void ResetAllAutoBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_hardwareService is null) return;
        _hardwareService.ResetAllFansToDefault();

        _suppressEvents = true;
        foreach (var ch in _channels)
        {
            ch.Mode = FanControlMode.Auto;
            ch.AppliedTargetPercent = null;
        }
        _suppressEvents = false;

        SaveFanProfiles();
        StatusMessage?.Invoke(this, "Todas as ventoinhas foram restauradas para o modo Automático (BIOS/Driver).");
    }

    private void FanOptionCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || _settings is null) return;
        _settings.RestoreFansOnExit = RestoreOnExitCheck.IsChecked == true;
        _settings.ApplySavedFanProfilesOnStartup = ApplyOnStartupCheck.IsChecked == true;
        SettingsService.Save(_settings);
    }

    private void RequestAdminBtn_Click(object sender, RoutedEventArgs e)
    {
        RequestAdminElevation?.Invoke(this, EventArgs.Empty);
    }
}
