namespace PerfMonitor.Models;

public sealed class HardwareSnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.Now;

    // CPU
    public string CpuName { get; set; } = "Processador";
    public double CpuUsagePercent { get; set; }
    public double? CpuTemperatureC { get; set; }
    public double? CpuMaxCoreTempC { get; set; }
    public double? CpuClockMhz { get; set; }
    public double? CpuBusClockMhz { get; set; }
    public double? CpuCoreVoltageV { get; set; }
    public double? CpuPowerWatts { get; set; }
    public string? SuperIoName { get; set; }
    public int PhysicalCores { get; set; } = Math.Max(1, Environment.ProcessorCount / 2);
    public int LogicalProcessors { get; set; } = Environment.ProcessorCount;

    // GPU
    public string GpuName { get; set; } = "Placa de Vídeo";
    public double GpuUsagePercent { get; set; }
    public double? GpuTemperatureC { get; set; }
    public double? GpuHotspotTempC { get; set; }
    public double? GpuMemoryUsedMb { get; set; }
    public double? GpuMemoryTotalMb { get; set; }
    public double? GpuMemoryLoadPercent { get; set; }
    public double? GpuCoreClockMhz { get; set; }
    public double? GpuMemoryClockMhz { get; set; }
    public double? GpuFanPercent { get; set; }
    public double? GpuFanRpm { get; set; }
    public double? GpuPowerWatts { get; set; }

    // RAM
    public double RamUsagePercent { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public double RamInstalledGb { get; set; }
    public int RamModuleCount { get; set; }
    public int RamTotalSlots { get; set; }
    public int? RamConfiguredSpeedMhz { get; set; }
    public string RamModulesSummary { get; set; } = string.Empty;
    public double? RamTemperatureC { get; set; }

    // Disk
    public string DiskName { get; set; } = "Armazenamento";
    public double DiskUsagePercent { get; set; }
    public double DiskReadKbPerSec { get; set; }
    public double DiskWriteKbPerSec { get; set; }
    public double? DiskTemperatureC { get; set; }

    // Network
    public string NetworkAdapterName { get; set; } = "Rede";
    public double NetworkDownloadKbPerSec { get; set; }
    public double NetworkUploadKbPerSec { get; set; }
    public double NetworkUsagePercent { get; set; }

    // Extra
    public double? MotherboardTemperatureC { get; set; }

    public double DiskTotalKbPerSec => DiskReadKbPerSec + DiskWriteKbPerSec;
    public double NetworkTotalKbPerSec => NetworkDownloadKbPerSec + NetworkUploadKbPerSec;

    public double GpuVramPercent
    {
        get
        {
            if (GpuMemoryUsedMb.HasValue && GpuMemoryTotalMb.HasValue && GpuMemoryTotalMb.Value > 0)
                return Math.Clamp((GpuMemoryUsedMb.Value / GpuMemoryTotalMb.Value) * 100.0, 0, 100);
            return Math.Clamp(GpuMemoryLoadPercent ?? 0, 0, 100);
        }
    }

    public static string FormatTemp(double? tempC) =>
        tempC.HasValue && tempC.Value > 0 && tempC.Value < 150
            ? $"{tempC.Value:F1} °C"
            : "N/D";

    public static string FormatRate(double kbPerSec)
    {
        if (kbPerSec >= 1024 * 1024)
            return $"{kbPerSec / (1024 * 1024):F2} GB/s";
        if (kbPerSec >= 1024)
            return $"{kbPerSec / 1024:F1} MB/s";
        return $"{kbPerSec:F0} KB/s";
    }
}
