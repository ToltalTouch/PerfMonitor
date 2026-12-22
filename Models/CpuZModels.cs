using PerfMonitor.Helpers;

namespace PerfMonitor.Models;

public sealed class CacheLevelInfo
{
    public string Level { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
}

public sealed class SpdSlotInfo
{
    public string SlotTitle { get; init; } = string.Empty;
    public string DeviceLocator { get; init; } = string.Empty;
    public string ModuleSize { get; init; } = "N/D";
    public string MemoryType { get; init; } = "N/D";
    public string MaxBandwidth { get; init; } = "N/D";
    public string Manufacturer { get; init; } = "N/D";
    public string PartNumber { get; init; } = "N/D";
    public string SerialNumber { get; init; } = "N/D";
    public string FormFactor { get; init; } = "DIMM";
    public string Voltage { get; init; } = "N/D";
    public string DataWidth { get; init; } = "64 bits";
}

public sealed class CpuZData
{
    // CPU Identification
    public HardwareBrand CpuBrand { get; set; } = HardwareBrand.Unknown;
    public string CpuName { get; set; } = "Não identificado";
    public string CpuCodeName { get; set; } = "N/D";
    public string CpuPackage { get; set; } = "N/D";
    public string CpuVendor { get; set; } = "N/D";
    public string CpuSpecification { get; set; } = "N/D";
    public string Family { get; set; } = "N/D";
    public string Model { get; set; } = "N/D";
    public string Stepping { get; set; } = "N/D";
    public string Revision { get; set; } = "N/D";
    public string Instructions { get; set; } = "N/D";
    public int PhysicalCores { get; set; }
    public int LogicalThreads { get; set; }
    public double BaseBusMhz { get; set; } = 100.0;
    public double? FallbackVoltageV { get; set; }
    public List<CacheLevelInfo> Caches { get; set; } = [];

    // Mainboard
    public string BoardManufacturer { get; set; } = "N/D";
    public string BoardModel { get; set; } = "N/D";
    public string BoardRevision { get; set; } = "N/D";
    public string SuperIoChip { get; set; } = "N/D";
    public string BiosBrand { get; set; } = "N/D";
    public string BiosVersion { get; set; } = "N/D";
    public string BiosDate { get; set; } = "N/D";

    // Memory General
    public string MemoryType { get; set; } = "N/D";
    public string MemoryTotalSize { get; set; } = "N/D";
    public string MemoryChannels { get; set; } = "N/D";
    public string MemoryDramFreq { get; set; } = "N/D";
    public string MemoryEffectiveSpeed { get; set; } = "N/D";
    public string MemorySlotsUsage { get; set; } = "N/D";
    public List<SpdSlotInfo> SpdSlots { get; set; } = [];

    // Graphics
    public List<GpuSpec> Gpus { get; set; } = [];
}
