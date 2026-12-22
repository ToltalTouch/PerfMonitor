using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PerfMonitor.Helpers;
using PerfMonitor.Models;
using PerfMonitor.Services;

namespace PerfMonitor.Views;

public partial class HwMonitorCpuZView : UserControl
{
    private readonly ObservableCollection<HwMonitorRow> _sensorRows = [];
    private readonly Dictionary<string, HwMonitorRow> _sensorMap = [];
    private readonly ICollectionView _sensorsView;

    private string _activeTypeFilter = "All";
    private CpuZData? _cpuZData;
    private bool _cpuZLoaded;
    private bool _cpuZLoading;

    public event EventHandler<string>? StatusMessage;

    public HwMonitorCpuZView()
    {
        InitializeComponent();

        _sensorsView = CollectionViewSource.GetDefaultView(_sensorRows);
        _sensorsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HwMonitorRow.HardwareName)));
        _sensorsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HwMonitorRow.SensorGroup)));
        _sensorsView.Filter = FilterSensorRow;
        SensorsGrid.ItemsSource = _sensorsView;
    }

    public async Task EnsureCpuZLoadedAsync()
    {
        if (_cpuZLoaded || _cpuZLoading) return;
        _cpuZLoading = true;

        try
        {
            var data = await Task.Run(CpuZService.Collect);
            _cpuZData = data;
            _cpuZLoaded = true;
            BindStaticCpuZData(data);
        }
        catch (Exception ex)
        {
            StatusMessage?.Invoke(this, $"Erro ao coletar especificações CPU-Z: {ex.Message}");
        }
        finally
        {
            _cpuZLoading = false;
        }
    }

    public void UpdateLiveData(HardwareSnapshot snapshot, IReadOnlyList<RawSensorReading> rawSensors)
    {
        // 1. Update HWMonitor live sensor rows in-place (zero flicker, preserves scroll & groups)
        bool structureChanged = false;
        foreach (var r in rawSensors)
        {
            if (_sensorMap.TryGetValue(r.SensorId, out var existing))
            {
                existing.UpdateSample(r.Value);
            }
            else
            {
                var row = new HwMonitorRow
                {
                    SensorId = r.SensorId,
                    HardwareName = r.HardwareName,
                    HardwareCategory = r.HardwareCategory,
                    HardwareAccentHex = r.HardwareAccentHex,
                    SensorGroup = r.SensorGroup,
                    SensorTypeKey = r.SensorTypeKey,
                    SensorName = r.SensorName,
                    Unit = r.Unit,
                    FormatSpec = r.FormatSpec
                };
                row.UpdateSample(r.Value, resetMinMax: true);
                if (r.Min < row.MinValue) row.MinValue = r.Min;
                if (r.Max > row.MaxValue) row.MaxValue = r.Max;

                _sensorMap[r.SensorId] = row;
                _sensorRows.Add(row);
                structureChanged = true;
            }
        }

        if (structureChanged)
            UpdateSensorCountBadge();

        // 2. Update CPU-Z live clocks / voltage / GPU telemetry
        UpdateLiveCpuZFields(snapshot);
    }

    private void BindStaticCpuZData(CpuZData d)
    {
        var cpuColor = BrandHelper.GetCpuColor(d.CpuBrand);
        var cpuBrush = BrandHelper.CreateFrozenBrush(cpuColor);
        CpuZAccentBar.Background = cpuBrush;
        CpuZBrandLogo.Brand = d.CpuBrand;

        CzCpuName.Text = d.CpuName;
        CzCpuCodeName.Text = d.CpuCodeName;
        CzCpuCodeName.Foreground = cpuBrush;
        CzCpuSocket.Text = d.CpuPackage;
        CzCpuSpec.Text = d.CpuSpecification;
        CzFamily.Text = d.Family;
        CzModel.Text = d.Model;
        CzStepping.Text = d.Stepping;
        CzCoresThreads.Text = $"{d.PhysicalCores} Cores / {d.LogicalThreads} Threads";
        CzInstructions.Text = d.Instructions;
        CzCachesList.ItemsSource = d.Caches;

        // Mainboard
        CzBoardMfg.Text = d.BoardManufacturer;
        CzBoardModel.Text = d.BoardModel;
        CzBoardRev.Text = d.BoardRevision;
        CzSuperIo.Text = d.SuperIoChip;
        CzBiosVersion.Text = $"{d.BiosVersion} ({d.BiosBrand})";
        CzBiosDate.Text = d.BiosDate;

        // Memory General
        CzMemTypeSize.Text = $"{d.MemoryType} · {d.MemoryTotalSize}";
        CzMemChannels.Text = $"{d.MemoryChannels} ({d.MemorySlotsUsage})";
        CzMemFreq.Text = $"{d.MemoryDramFreq} ({d.MemoryEffectiveSpeed})";

        // SPD Slots
        SpdSlotCombo.Items.Clear();
        foreach (var slot in d.SpdSlots)
            SpdSlotCombo.Items.Add(slot.SlotTitle);
        if (SpdSlotCombo.Items.Count > 0)
            SpdSlotCombo.SelectedIndex = 0;

        // GPUs
        CzGpuCombo.Items.Clear();
        foreach (var g in d.Gpus)
            CzGpuCombo.Items.Add(g.Model);
        if (CzGpuCombo.Items.Count > 0)
            CzGpuCombo.SelectedIndex = 0;
    }

    private void UpdateLiveCpuZFields(HardwareSnapshot s)
    {
        if (!string.IsNullOrWhiteSpace(s.SuperIoName))
            CzSuperIo.Text = s.SuperIoName;

        double busMhz = s.CpuBusClockMhz ?? _cpuZData?.BaseBusMhz ?? 100.0;
        if (s.CpuClockMhz.HasValue && s.CpuClockMhz.Value > 100)
        {
            CzLiveCoreClock.Text = $"{s.CpuClockMhz.Value:F0} MHz ({s.CpuClockMhz.Value / 1000.0:F2} GHz)";
            double mult = s.CpuClockMhz.Value / Math.Max(50, busMhz);
            CzLiveMultiplier.Text = $"× {mult:F1}  @ {busMhz:F1} MHz Bus";
        }
        else
        {
            CzLiveCoreClock.Text = "N/D";
            CzLiveMultiplier.Text = $"Bus: {busMhz:F1} MHz";
        }

        double? vcore = s.CpuCoreVoltageV ?? _cpuZData?.FallbackVoltageV;
        CzLiveVcore.Text = vcore.HasValue ? $"{vcore.Value:F3} V" : "N/D";

        string pwr = s.CpuPowerWatts.HasValue ? $"{s.CpuPowerWatts.Value:F1} W" : "— W";
        string tmp = s.CpuTemperatureC.HasValue ? $"{s.CpuTemperatureC.Value:F1} °C" : "N/D";
        CzLivePowerTemp.Text = $"{pwr}  ·  {tmp}";

        // GPU live clocks & thermals
        string coreClk = s.GpuCoreClockMhz.HasValue ? $"{s.GpuCoreClockMhz.Value:F0} MHz" : "N/D";
        string memClk = s.GpuMemoryClockMhz.HasValue ? $"{s.GpuMemoryClockMhz.Value:F0} MHz" : "N/D";
        CzGpuLiveClocks.Text = $"{coreClk}  /  {memClk}";

        string gCore = s.GpuTemperatureC.HasValue ? $"{s.GpuTemperatureC.Value:F0}°C" : "N/D";
        string gHs = s.GpuHotspotTempC.HasValue ? $"HS {s.GpuHotspotTempC.Value:F0}°C" : "";
        string gPwr = s.GpuPowerWatts.HasValue ? $" · {s.GpuPowerWatts.Value:F1} W" : "";
        CzGpuLiveThermals.Text = string.IsNullOrEmpty(gHs)
            ? $"{gCore}{gPwr}"
            : $"{gCore} ({gHs}){gPwr}";
    }

    private void SpdSlotCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cpuZData is null || SpdSlotCombo.SelectedIndex < 0 || SpdSlotCombo.SelectedIndex >= _cpuZData.SpdSlots.Count)
            return;

        var slot = _cpuZData.SpdSlots[SpdSlotCombo.SelectedIndex];
        CzSpdMfgPart.Text = $"{slot.Manufacturer}  ·  {slot.PartNumber}";
        CzSpdBandwidth.Text = slot.MaxBandwidth;
        CzSpdSizeForm.Text = $"{slot.ModuleSize}  ({slot.MemoryType} · {slot.FormFactor})";
        CzSpdVoltWidth.Text = $"{slot.Voltage}  ·  {slot.DataWidth}  ·  S/N: {slot.SerialNumber}";
    }

    private void CzGpuCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cpuZData is null || CzGpuCombo.SelectedIndex < 0 || CzGpuCombo.SelectedIndex >= _cpuZData.Gpus.Count)
            return;

        var gpu = _cpuZData.Gpus[CzGpuCombo.SelectedIndex];
        var gpuBrush = BrandHelper.CreateFrozenBrush(BrandHelper.GetGpuColor(gpu.Brand));
        CzGpuAccentBar.Background = gpuBrush;
        CzGpuBrandLogo.Brand = gpu.Brand;
        CzGpuModel.Text = gpu.Model;
        CzGpuModel.Foreground = gpuBrush;
        CzGpuVramDriver.Text = $"{gpu.VramText}  ·  Driver {gpu.DriverVersion}";
    }

    private bool FilterSensorRow(object obj)
    {
        if (obj is not HwMonitorRow row) return false;

        if (_activeTypeFilter != "All")
        {
            if (_activeTypeFilter == "Fan")
            {
                if (row.SensorTypeKey is not ("Fan" or "Control"))
                    return false;
            }
            else if (!string.Equals(row.SensorTypeKey, _activeTypeFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        string q = SensorSearchBox.Text.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            return row.SensorName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   row.HardwareName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   row.SensorGroup.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private void UpdateSensorCountBadge()
    {
        int visible = _sensorsView.Cast<object>().Count();
        SensorCountText.Text = visible == _sensorRows.Count
            ? $"{_sensorRows.Count} sensores"
            : $"{visible} de {_sensorRows.Count} sensores";
    }

    private void SubTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;

        bool isHw = tag == "HwMonitor";
        HwMonitorPanel.Visibility = isHw ? Visibility.Visible : Visibility.Collapsed;
        CpuZPanel.Visibility = isHw ? Visibility.Collapsed : Visibility.Visible;
        ResetMinMaxBtn.Visibility = isHw ? Visibility.Visible : Visibility.Collapsed;

        if (!isHw)
            _ = EnsureCpuZLoadedAsync();
    }

    private void SensorFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is RadioButton rb && rb.Tag is string tag)
        {
            _activeTypeFilter = tag;
            _sensorsView.Refresh();
            UpdateSensorCountBadge();
        }
    }

    private void SensorSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SensorSearchPlaceholder.Visibility = string.IsNullOrEmpty(SensorSearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        _sensorsView.Refresh();
        UpdateSensorCountBadge();
    }

    private void ResetMinMaxBtn_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _sensorRows)
            row.ResetMinMax();
        StatusMessage?.Invoke(this, "Valores Mínimo e Máximo dos sensores foram zerados.");
    }

    private void CopyDataBtn_Click(object sender, RoutedEventArgs e)
    {
        var sb = new StringBuilder();

        if (HwMonitorPanel.Visibility == Visibility.Visible)
        {
            sb.AppendLine("=== PERFMONITOR — RELATÓRIO HWMONITOR (SENSORES) ===");
            sb.AppendLine($"Gerado em: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
            sb.AppendLine();

            foreach (var hwGroup in _sensorRows.GroupBy(r => r.HardwareName))
            {
                sb.AppendLine($"[{hwGroup.Key}]");
                foreach (var typeGroup in hwGroup.GroupBy(r => r.SensorGroup))
                {
                    sb.AppendLine($"  {typeGroup.Key}:");
                    foreach (var s in typeGroup)
                        sb.AppendLine($"    • {s.SensorName,-34} Atual: {s.CurrentText,12} | Mín: {s.MinText,12} | Máx: {s.MaxText,12}");
                }
                sb.AppendLine();
            }
            Clipboard.SetText(sb.ToString());
            StatusMessage?.Invoke(this, "Relatório completo de sensores (HWMonitor) copiado!");
        }
        else if (_cpuZData is not null)
        {
            sb.AppendLine("=== PERFMONITOR — RELATÓRIO CPU-Z ===");
            sb.AppendLine($"CPU: {_cpuZData.CpuSpecification} ({_cpuZData.CpuCodeName})");
            sb.AppendLine($"Soquete: {_cpuZData.CpuPackage} | Família: {_cpuZData.Family} | Modelo: {_cpuZData.Model} | Stepping: {_cpuZData.Stepping}");
            sb.AppendLine($"Núcleos/Threads: {_cpuZData.PhysicalCores}C / {_cpuZData.LogicalThreads}T | Clock: {CzLiveCoreClock.Text} | Vcore: {CzLiveVcore.Text}");
            sb.AppendLine($"Instruções: {_cpuZData.Instructions}");
            sb.AppendLine($"Placa-mãe: {_cpuZData.BoardManufacturer} {_cpuZData.BoardModel} | BIOS: {_cpuZData.BiosVersion} ({_cpuZData.BiosDate})");
            sb.AppendLine($"Memória: {_cpuZData.MemoryType} {_cpuZData.MemoryTotalSize} ({_cpuZData.MemoryChannels}) — {_cpuZData.MemoryDramFreq} ({_cpuZData.MemoryEffectiveSpeed})");
            foreach (var slot in _cpuZData.SpdSlots)
                sb.AppendLine($"  • {slot.SlotTitle}: {slot.ModuleSize} {slot.MaxBandwidth} | {slot.Manufacturer} | {slot.PartNumber}");
            Clipboard.SetText(sb.ToString());
            StatusMessage?.Invoke(this, "Relatório técnico CPU-Z copiado para a área de transferência!");
        }
    }
}
