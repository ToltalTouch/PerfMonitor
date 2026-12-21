namespace PerfMonitor.Models;

public sealed class ProcessUsageInfo
{
    public int Pid { get; set; }
    public int[] GroupedPids { get; set; } = [];
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int InstanceCount { get; set; } = 1;
    public double CpuPercent { get; set; }
    public double MemoryMb { get; set; }
    public double MemoryPercent { get; set; }
    public double DiskKbPerSec { get; set; }
    public double GpuPercent { get; set; }
    public string? ExecutablePath { get; set; }

    /// <summary>
    /// Normalized 0..100 bar width for the currently active ranking filter.
    /// </summary>
    public double RankBarPercent { get; set; }

    public string RankBarColor { get; set; } = "#38BDF8";

    public string PidText => InstanceCount > 1 ? $"{InstanceCount} inst." : Pid.ToString();
    public string CpuText => $"{CpuPercent:0.0}%";
    public string MemoryText => MemoryMb >= 1024 ? $"{MemoryMb / 1024:0.00} GB" : $"{MemoryMb:0.0} MB";
    public string MemoryPercentText => $"{MemoryPercent:0.0}%";
    public string DiskText => DiskKbPerSec >= 1024
        ? $"{DiskKbPerSec / 1024:0.0} MB/s"
        : $"{DiskKbPerSec:0} KB/s";
    public string GpuText => $"{GpuPercent:0.0}%";
}
