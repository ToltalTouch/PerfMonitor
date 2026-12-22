using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PerfMonitor.AvaloniaApp.Models;

public enum CrossThemeMode { System = 0, Dark = 1, Light = 2 }
public enum CrossRankFilter { Cpu, Memory, Disk, Name }
public enum CrossBrand { Unknown, Intel, Amd, Nvidia }
public enum CrossFanMode { Auto = 0, Manual = 1, Curve = 2 }

public sealed class CrossSettings : INotifyPropertyChanged
{
    private bool _showCpu = true;
    private bool _showGpu = true;
    private bool _showRam = true;
    private bool _showDisk = true;
    private bool _showNetwork = true;
    private bool _showTemperatures = true;
    private bool _horizontalLayout;
    private double _opacity = 0.92;
    private int _refreshIntervalMs = 1000;
    private double _uiZoom = 1.0;
    private bool _sidebarCollapsed;
    private CrossThemeMode _themeMode = CrossThemeMode.System;
    private bool _hideToTrayOnMinimize;
    private bool _hideToTrayOnClose;

    public bool ShowCpu { get => _showCpu; set => SetField(ref _showCpu, value); }
    public bool ShowGpu { get => _showGpu; set => SetField(ref _showGpu, value); }
    public bool ShowRam { get => _showRam; set => SetField(ref _showRam, value); }
    public bool ShowDisk { get => _showDisk; set => SetField(ref _showDisk, value); }
    public bool ShowNetwork { get => _showNetwork; set => SetField(ref _showNetwork, value); }
    public bool ShowTemperatures { get => _showTemperatures; set => SetField(ref _showTemperatures, value); }
    public bool HorizontalLayout { get => _horizontalLayout; set => SetField(ref _horizontalLayout, value); }
    public double Opacity { get => _opacity; set => SetField(ref _opacity, Math.Clamp(value, 0.35, 1.0)); }
    public int RefreshIntervalMs { get => _refreshIntervalMs; set => SetField(ref _refreshIntervalMs, Math.Clamp(value, 500, 5000)); }
    public double UiZoom { get => _uiZoom; set => SetField(ref _uiZoom, Math.Round(Math.Clamp(value, 0.70, 1.60), 2)); }
    public bool SidebarCollapsed { get => _sidebarCollapsed; set => SetField(ref _sidebarCollapsed, value); }
    public CrossThemeMode ThemeMode { get => _themeMode; set => SetField(ref _themeMode, value); }
    public bool HideToTrayOnMinimize { get => _hideToTrayOnMinimize; set => SetField(ref _hideToTrayOnMinimize, value); }
    public bool HideToTrayOnClose { get => _hideToTrayOnClose; set => SetField(ref _hideToTrayOnClose, value); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private bool SetField<T>(ref T field, T val, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, val)) return false;
        field = val;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

public sealed class CrossHardwareSnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string CpuName { get; set; } = "Processador";
    public int PhysicalCores { get; set; } = Math.Max(1, Environment.ProcessorCount / 2);
    public int LogicalThreads { get; set; } = Environment.ProcessorCount;
    public double CpuUsagePercent { get; set; }
    public double? CpuTempC { get; set; }
    public double? CpuClockMhz { get; set; }
    public double? CpuPowerWatts { get; set; }

    public string GpuName { get; set; } = "Placa de Vídeo";
    public double GpuUsagePercent { get; set; }
    public double? GpuTempC { get; set; }
    public double? GpuHotspotC { get; set; }
    public double? GpuVramUsedMb { get; set; }
    public double? GpuVramTotalMb { get; set; }
    public double? GpuCoreClockMhz { get; set; }
    public double? GpuMemClockMhz { get; set; }
    public double? GpuFanPercent { get; set; }
    public double? GpuFanRpm { get; set; }
    public double? GpuPowerWatts { get; set; }

    public double RamUsagePercent { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public double? RamTempC { get; set; }
    public string RamHardwareInfo { get; set; } = "Memória Física";

    public string DiskName { get; set; } = "Armazenamento";
    public double DiskUsagePercent { get; set; }
    public double DiskReadKbSec { get; set; }
    public double DiskWriteKbSec { get; set; }
    public double? DiskTempC { get; set; }

    public string NetAdapterName { get; set; } = "Rede";
    public double NetDownKbSec { get; set; }
    public double NetUpKbSec { get; set; }
    public double NetUsagePercent { get; set; }

    public double DiskTotalKbSec => DiskReadKbSec + DiskWriteKbSec;
    public double NetTotalKbSec => NetDownKbSec + NetUpKbSec;
    public double GpuVramPercent => (GpuVramUsedMb.HasValue && GpuVramTotalMb.HasValue && GpuVramTotalMb.Value > 0)
        ? Math.Clamp((GpuVramUsedMb.Value / GpuVramTotalMb.Value) * 100.0, 0, 100) : 0;

    public static string FormatRate(double kbSec) => kbSec >= 1024 * 1024
        ? $"{kbSec / (1024 * 1024):F2} GB/s"
        : kbSec >= 1024 ? $"{kbSec / 1024:F1} MB/s" : $"{kbSec:F0} KB/s";

    public static CrossBrand DetectCpuBrand(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return CrossBrand.Unknown;
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase) || name.Contains("Core", StringComparison.OrdinalIgnoreCase)) return CrossBrand.Intel;
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)) return CrossBrand.Amd;
        return CrossBrand.Unknown;
    }

    public static CrossBrand DetectGpuBrand(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return CrossBrand.Unknown;
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || name.Contains("RTX", StringComparison.OrdinalIgnoreCase) || name.Contains("GTX", StringComparison.OrdinalIgnoreCase)) return CrossBrand.Nvidia;
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return CrossBrand.Amd;
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase) || name.Contains("Arc", StringComparison.OrdinalIgnoreCase) || name.Contains("HD Graphics", StringComparison.OrdinalIgnoreCase)) return CrossBrand.Intel;
        return CrossBrand.Unknown;
    }
}

public sealed class CrossProcessInfo
{
    public int Pid { get; set; }
    public int[] GroupedPids { get; set; } = [];
    public string Name { get; set; } = string.Empty;
    public int InstanceCount { get; set; } = 1;
    public double CpuPercent { get; set; }
    public double MemoryMb { get; set; }
    public double MemoryPercent { get; set; }
    public double DiskKbSec { get; set; }

    public string PidText => InstanceCount > 1 ? $"{InstanceCount} inst." : Pid.ToString();
    public string CpuText => $"{CpuPercent:F1}%";
    public string MemoryText => MemoryMb >= 1024 ? $"{MemoryMb / 1024:F2} GB" : $"{MemoryMb:F1} MB";
    public string MemoryPctText => $"{MemoryPercent:F1}%";
    public string DiskText => CrossHardwareSnapshot.FormatRate(DiskKbSec);
}

public sealed class CrossFanChannel : INotifyPropertyChanged
{
    private double? _rpm;
    private double? _percent;
    private CrossFanMode _mode = CrossFanMode.Auto;
    private double _manualPercent = 50;

    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Hardware { get; init; } = string.Empty;
    public string Category { get; init; } = "Placa-mãe";
    public string? PwmPath { get; init; }
    public string? PwmEnablePath { get; init; }
    public string? RpmPath { get; init; }
    public bool IsControllable { get; init; }

    public double? Rpm { get => _rpm; set { _rpm = value; OnPropertyChanged(); OnPropertyChanged(nameof(RpmText)); } }
    public double? Percent { get => _percent; set { _percent = value; OnPropertyChanged(); OnPropertyChanged(nameof(PercentText)); OnPropertyChanged(nameof(BarValue)); } }
    public CrossFanMode Mode { get => _mode; set { _mode = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsManual)); OnPropertyChanged(nameof(StatusText)); } }
    public double ManualPercent { get => _manualPercent; set { _manualPercent = Math.Round(Math.Clamp(value, 0, 100)); OnPropertyChanged(); OnPropertyChanged(nameof(ManualText)); OnPropertyChanged(nameof(StatusText)); } }

    public bool IsManual => _mode == CrossFanMode.Manual;
    public double BarValue => Math.Clamp(Percent ?? (IsManual ? ManualPercent : 0), 0, 100);
    public string RpmText => Rpm.HasValue ? (Rpm.Value <= 0 ? "0 RPM (Parada)" : $"{Rpm.Value:N0} RPM") : "RPM N/D";
    public string PercentText => Percent.HasValue ? $"{Percent.Value:F0}%" : (IsManual ? $"{ManualPercent:F0}%" : "N/D");
    public string ManualText => $"{ManualPercent:F0}%";
    public string StatusText => !IsControllable ? "Somente leitura" : (_mode == CrossFanMode.Manual ? $"Manual · {ManualPercent:F0}%" : "Automático (Sistema/BIOS)");

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public sealed class CrossSensorEntry : INotifyPropertyChanged
{
    private double _current;
    private double _min;
    private double _max;

    public string Id { get; init; } = string.Empty;
    public string Hardware { get; init; } = string.Empty;
    public string Group { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public string Format { get; init; } = "F1";

    public double Current { get => _current; set { _current = value; OnPropertyChanged(); OnPropertyChanged(nameof(CurrentText)); } }
    public double Min { get => _min; set { _min = value; OnPropertyChanged(); OnPropertyChanged(nameof(MinText)); } }
    public double Max { get => _max; set { _max = value; OnPropertyChanged(); OnPropertyChanged(nameof(MaxText)); } }

    public string CurrentText => $"{_current.ToString(Format)} {Unit}".Trim();
    public string MinText => $"{_min.ToString(Format)} {Unit}".Trim();
    public string MaxText => $"{_max.ToString(Format)} {Unit}".Trim();

    public void Update(double val, bool reset = false)
    {
        Current = val;
        if (reset) { Min = val; Max = val; }
        else { if (val < Min) Min = val; if (val > Max) Max = val; }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public sealed class CrossSpecEntry
{
    public string Category { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
}
