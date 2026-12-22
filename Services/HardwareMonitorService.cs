using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using LibreHardwareMonitor.Hardware;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private sealed class FanBinding
    {
        public required string ChannelId { get; init; }
        public required string HardwareName { get; init; }
        public required string Category { get; init; }
        public required string AccentHex { get; init; }
        public required string DefaultPortName { get; init; }
        public ISensor? ControlSensor { get; init; }
        public ISensor? RpmSensor { get; init; }
        public IControl? Control => ControlSensor?.Control;
    }

    private readonly object _lhmLock = new();
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private readonly Dictionary<string, FanBinding> _fanBindings = [];
    private bool _computerOpened;
    private volatile bool _initialized;

    private PerformanceCounter? _cpuCounter;
    private PerformanceCounter? _diskTimeCounter;
    private PerformanceCounter? _diskReadCounter;
    private PerformanceCounter? _diskWriteCounter;

    private long _lastNetBytesReceived;
    private long _lastNetBytesSent;
    private DateTime _lastNetSampleTime = DateTime.MinValue;

    // Cached static hardware specs (queried once off UI thread)
    private string _cachedCpuName = "Processador";
    private int _cachedPhysicalCores = Math.Max(1, Environment.ProcessorCount / 2);
    private int _cachedLogicalProcessors = Environment.ProcessorCount;
    private double? _cachedCpuFallbackClockMhz;

    private string _cachedGpuName = "Placa de Vídeo";
    private double? _cachedGpuFallbackVramMb;

    private int _cachedRamModuleCount;
    private int _cachedRamTotalSlots;
    private int? _cachedRamConfiguredSpeedMhz;
    private double _cachedRamInstalledGb;
    private string _cachedRamModulesSummary = string.Empty;

    private string _cachedDiskName = "Armazenamento";
    private bool _disposed;

    public bool IsAdministrator { get; } = NativeMethods.IsRunningAsAdministrator();

    public HardwareMonitorService()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsNetworkEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsPsuEnabled = false,
            IsBatteryEnabled = false
        };
    }

    public void Initialize()
    {
        if (_initialized || _disposed) return;

        try
        {
            _computer.Open();
            _computerOpened = true;
        }
        catch
        {
            _computerOpened = false;
        }

        InitializePerformanceCounters();
        InitializeStaticHardwareSpecs();
        SampleNetworkTotals(out _lastNetBytesReceived, out _lastNetBytesSent, out _, out _);
        _lastNetSampleTime = DateTime.UtcNow;
        _initialized = true;
    }

    private void InitializePerformanceCounters()
    {
        try
        {
            _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
            _ = _cpuCounter.NextValue();
        }
        catch
        {
            _cpuCounter = null;
        }

        try
        {
            _diskTimeCounter = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total", true);
            _ = _diskTimeCounter.NextValue();
        }
        catch
        {
            _diskTimeCounter = null;
        }

        try
        {
            _diskReadCounter = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true);
            _ = _diskReadCounter.NextValue();
        }
        catch
        {
            _diskReadCounter = null;
        }

        try
        {
            _diskWriteCounter = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true);
            _ = _diskWriteCounter.NextValue();
        }
        catch
        {
            _diskWriteCounter = null;
        }
    }

    private void InitializeStaticHardwareSpecs()
    {
        // CPU name, physical cores, logical threads, clock speed
        try
        {
            int totalCores = 0;
            int totalThreads = 0;
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, CurrentClockSpeed, MaxClockSpeed FROM Win32_Processor");
            foreach (var obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(name) && _cachedCpuName == "Processador")
                    _cachedCpuName = name;

                if (obj["NumberOfCores"] is not null)
                    totalCores += Convert.ToInt32(obj["NumberOfCores"]);
                if (obj["NumberOfLogicalProcessors"] is not null)
                    totalThreads += Convert.ToInt32(obj["NumberOfLogicalProcessors"]);

                if (!_cachedCpuFallbackClockMhz.HasValue)
                {
                    if (obj["CurrentClockSpeed"] is not null && Convert.ToDouble(obj["CurrentClockSpeed"]) > 100)
                        _cachedCpuFallbackClockMhz = Convert.ToDouble(obj["CurrentClockSpeed"]);
                    else if (obj["MaxClockSpeed"] is not null && Convert.ToDouble(obj["MaxClockSpeed"]) > 100)
                        _cachedCpuFallbackClockMhz = Convert.ToDouble(obj["MaxClockSpeed"]);
                }
            }

            if (totalCores > 0) _cachedPhysicalCores = totalCores;
            if (totalThreads > 0) _cachedLogicalProcessors = totalThreads;
        }
        catch { }

        // GPU name & fallback VRAM
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    _cachedGpuName = name;
                    if (obj["AdapterRAM"] is not null)
                    {
                        double bytes = Convert.ToDouble(obj["AdapterRAM"]);
                        if (bytes > 0)
                            _cachedGpuFallbackVramMb = bytes / (1024.0 * 1024.0);
                    }
                    if (!name.Contains("Basic", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
                        break;
                }
            }
        }
        catch { }

        // RAM Physical Modules (sticks, capacity per stick, configured speed MHz)
        try
        {
            var stickCapacitiesGb = new List<double>();
            int? configuredSpeed = null;
            int? ratedSpeed = null;

            using var searcher = new ManagementObjectSearcher(
                "SELECT Capacity, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory");
            foreach (var obj in searcher.Get())
            {
                if (obj["Capacity"] is not null)
                {
                    double bytes = Convert.ToDouble(obj["Capacity"]);
                    if (bytes > 0)
                        stickCapacitiesGb.Add(bytes / (1024.0 * 1024.0 * 1024.0));
                }

                if (obj["ConfiguredClockSpeed"] is not null)
                {
                    int cfg = Convert.ToInt32(obj["ConfiguredClockSpeed"]);
                    if (cfg > 0)
                        configuredSpeed = configuredSpeed.HasValue ? Math.Max(configuredSpeed.Value, cfg) : cfg;
                }

                if (obj["Speed"] is not null)
                {
                    int spd = Convert.ToInt32(obj["Speed"]);
                    if (spd > 0)
                        ratedSpeed = ratedSpeed.HasValue ? Math.Max(ratedSpeed.Value, spd) : spd;
                }
            }

            _cachedRamModuleCount = stickCapacitiesGb.Count;
            _cachedRamInstalledGb = stickCapacitiesGb.Sum();
            _cachedRamConfiguredSpeedMhz = configuredSpeed ?? ratedSpeed;

            if (stickCapacitiesGb.Count > 0)
            {
                var grouped = stickCapacitiesGb
                    .GroupBy(c => Math.Round(c, 0))
                    .Select(g => $"{g.Count()}× {g.Key:F0} GB");
                _cachedRamModulesSummary = string.Join(" + ", grouped);
            }
        }
        catch { }

        // Total Motherboard RAM Slots
        try
        {
            int slots = 0;
            using var searcher = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
            foreach (var obj in searcher.Get())
            {
                if (obj["MemoryDevices"] is not null)
                    slots += Convert.ToInt32(obj["MemoryDevices"]);
            }
            if (slots > 0)
                _cachedRamTotalSlots = slots;
        }
        catch { }

        // Primary Disk Model
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Model FROM Win32_DiskDrive");
            foreach (var obj in searcher.Get())
            {
                var model = obj["Model"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(model))
                {
                    _cachedDiskName = model;
                    break;
                }
            }
        }
        catch { }
    }

    public HardwareSnapshot CollectSnapshot(double? fallbackGpuPercentFromProcesses = null)
    {
        var snapshot = new HardwareSnapshot
        {
            Timestamp = DateTime.Now,
            CpuName = _cachedCpuName,
            PhysicalCores = _cachedPhysicalCores,
            LogicalProcessors = _cachedLogicalProcessors,
            CpuClockMhz = _cachedCpuFallbackClockMhz,
            GpuName = _cachedGpuName,
            GpuMemoryTotalMb = _cachedGpuFallbackVramMb,
            RamModuleCount = _cachedRamModuleCount,
            RamTotalSlots = _cachedRamTotalSlots,
            RamConfiguredSpeedMhz = _cachedRamConfiguredSpeedMhz,
            RamInstalledGb = _cachedRamInstalledGb,
            RamModulesSummary = _cachedRamModulesSummary,
            DiskName = _cachedDiskName
        };

        // 1. RAM from Win32 GlobalMemoryStatusEx (always accurate physical OS-visible memory)
        var (usedGb, totalGb, ramPercent) = NativeMethods.GetMemoryInfo();
        snapshot.RamUsedGb = usedGb;
        snapshot.RamTotalGb = totalGb;
        snapshot.RamUsagePercent = ramPercent;
        if (snapshot.RamInstalledGb <= 0)
            snapshot.RamInstalledGb = totalGb;

        // 2. LibreHardwareMonitor sensors (Usage, Clocks, Fans, Hotspot, Temperatures)
        double? lhmCpuLoad = null;
        double? lhmGpuLoad = null;
        double? lhmDiskLoad = null;

        if (_computerOpened)
        {
            lock (_lhmLock)
            {
                try
                {
                    _computer.Accept(_visitor);
                    ExtractLibreHardwareData(snapshot, ref lhmCpuLoad, ref lhmGpuLoad, ref lhmDiskLoad);
                }
                catch
                {
                    // Keep fallbacks working if a sensor fails
                }
            }
        }

        // 3. CPU Usage fallback / blend
        double? perfCpu = TryReadCounter(_cpuCounter);
        snapshot.CpuUsagePercent = Math.Clamp(perfCpu ?? lhmCpuLoad ?? 0, 0, 100);

        // 4. CPU Temperature fallback via WMI ThermalZone if LHM couldn't read ring0
        if (!snapshot.CpuTemperatureC.HasValue)
        {
            snapshot.CpuTemperatureC = TryReadWmiThermalTemperature();
        }

        // 5. GPU Usage
        if (lhmGpuLoad.HasValue)
        {
            snapshot.GpuUsagePercent = Math.Clamp(lhmGpuLoad.Value, 0, 100);
        }
        else if (fallbackGpuPercentFromProcesses.HasValue)
        {
            snapshot.GpuUsagePercent = Math.Clamp(fallbackGpuPercentFromProcesses.Value, 0, 100);
        }

        // 6. Disk Usage & Throughput
        double? perfDiskTime = TryReadCounter(_diskTimeCounter);
        snapshot.DiskUsagePercent = Math.Clamp(perfDiskTime ?? lhmDiskLoad ?? 0, 0, 100);
        snapshot.DiskReadKbPerSec = Math.Max(0, (TryReadCounter(_diskReadCounter) ?? 0) / 1024.0);
        snapshot.DiskWriteKbPerSec = Math.Max(0, (TryReadCounter(_diskWriteCounter) ?? 0) / 1024.0);

        // 7. Network throughput
        UpdateNetworkSnapshot(snapshot);

        return snapshot;
    }

    private void ExtractLibreHardwareData(
        HardwareSnapshot snapshot,
        ref double? lhmCpuLoad,
        ref double? lhmGpuLoad,
        ref double? lhmDiskLoad)
    {
        double? bestGpuScore = null;
        var cpuClocks = new List<double>();
        var cpuCoreTemps = new List<double>();
        double? cpuPackageTemp = null;
        double? cpuMaxTemp = null;
        double? maxDiskTemp = null;

        foreach (var hardware in _computer.Hardware)
        {
            switch (hardware.HardwareType)
            {
                case HardwareType.Cpu:
                    if (!string.IsNullOrWhiteSpace(hardware.Name))
                        snapshot.CpuName = hardware.Name;

                    foreach (var sensor in EnumerateSensors(hardware))
                    {
                        if (!sensor.Value.HasValue || float.IsNaN(sensor.Value.Value))
                            continue;

                        double val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Load &&
                            sensor.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                        {
                            lhmCpuLoad = val;
                        }
                        else if (sensor.SensorType == SensorType.Temperature && val > 5 && val < 130 &&
                                 !sensor.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase))
                        {
                            if (sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("Average", StringComparison.OrdinalIgnoreCase))
                            {
                                cpuPackageTemp = val;
                            }
                            else if (sensor.Name.Contains("Max", StringComparison.OrdinalIgnoreCase))
                            {
                                cpuMaxTemp = val;
                            }
                            else
                            {
                                cpuCoreTemps.Add(val);
                            }
                        }
                        else if (sensor.SensorType == SensorType.Clock && val > 50)
                        {
                            if (sensor.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
                                snapshot.CpuBusClockMhz = val;
                            else if (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) && val > 100)
                                cpuClocks.Add(val);
                        }
                        else if (sensor.SensorType == SensorType.Voltage && val > 0.2 && val < 2.2)
                        {
                            if (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("VID", StringComparison.OrdinalIgnoreCase) ||
                                !snapshot.CpuCoreVoltageV.HasValue)
                            {
                                snapshot.CpuCoreVoltageV = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Power &&
                                 sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) &&
                                 val > 0.1)
                        {
                            snapshot.CpuPowerWatts = val;
                        }
                    }
                    break;

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                    double? gpuLoad = null;
                    double? gpuD3dLoad = null;
                    double? gpuCoreTemp = null;
                    double? gpuHotspotTemp = null;
                    double? gpuMemUsed = null;
                    double? gpuMemTotal = null;
                    double? gpuMemLoad = null;
                    double? gpuCoreClock = null;
                    double? gpuMemClock = null;
                    double? gpuFanRpm = null;
                    double? gpuFanPercent = null;
                    double? gpuPower = null;

                    foreach (var sensor in EnumerateSensors(hardware))
                    {
                        if (!sensor.Value.HasValue || float.IsNaN(sensor.Value.Value))
                            continue;

                        double val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Load)
                        {
                            if (sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                                gpuLoad = val;
                            else if (sensor.Name.Equals("D3D 3D", StringComparison.OrdinalIgnoreCase))
                                gpuD3dLoad = val;
                            else if (!gpuLoad.HasValue && sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                                gpuLoad = val;
                            else if (sensor.Name.Equals("GPU Memory", StringComparison.OrdinalIgnoreCase))
                                gpuMemLoad = val;
                        }
                        else if (sensor.SensorType == SensorType.Temperature && val > 5 && val < 135)
                        {
                            if (sensor.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("Hotspot", StringComparison.OrdinalIgnoreCase))
                            {
                                gpuHotspotTemp = val;
                            }
                            else if (sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                     sensor.Name.Equals("GPU Temperature", StringComparison.OrdinalIgnoreCase))
                            {
                                gpuCoreTemp = val;
                            }
                            else if (!gpuCoreTemp.HasValue && !sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                            {
                                gpuCoreTemp = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Clock && val > 0)
                        {
                            if (sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                (!gpuCoreClock.HasValue && sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)))
                            {
                                gpuCoreClock = val;
                            }
                            else if (sensor.Name.Equals("GPU Memory", StringComparison.OrdinalIgnoreCase) ||
                                     (!gpuMemClock.HasValue && sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase)))
                            {
                                gpuMemClock = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Fan && val >= 0)
                        {
                            gpuFanRpm = gpuFanRpm.HasValue ? Math.Max(gpuFanRpm.Value, val) : val;
                        }
                        else if (sensor.SensorType == SensorType.Control &&
                                 sensor.Name.Contains("Fan", StringComparison.OrdinalIgnoreCase) &&
                                 val >= 0 && val <= 100)
                        {
                            gpuFanPercent = gpuFanPercent.HasValue ? Math.Max(gpuFanPercent.Value, val) : val;
                        }
                        else if (sensor.SensorType == SensorType.SmallData)
                        {
                            if (sensor.Name.Equals("GPU Memory Used", StringComparison.OrdinalIgnoreCase))
                                gpuMemUsed = val;
                            else if (!gpuMemUsed.HasValue && sensor.Name.Contains("D3D Dedicated Memory Used", StringComparison.OrdinalIgnoreCase))
                                gpuMemUsed = val;
                            else if (sensor.Name.Equals("GPU Memory Total", StringComparison.OrdinalIgnoreCase))
                                gpuMemTotal = val;
                        }
                        else if (sensor.SensorType == SensorType.Power && val > 0.1)
                        {
                            if (sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || !gpuPower.HasValue)
                                gpuPower = val;
                        }
                    }

                    double? chosenGpuLoad = (gpuLoad.HasValue && gpuD3dLoad.HasValue)
                        ? Math.Max(gpuLoad.Value, gpuD3dLoad.Value)
                        : (gpuLoad ?? gpuD3dLoad);

                    // Prefer discrete GPUs (Nvidia/AMD) and ones with active sensors
                    double score = (hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd ? 100 : 10)
                                   + (gpuCoreTemp.HasValue ? 50 : 0)
                                   + (gpuHotspotTemp.HasValue ? 20 : 0)
                                   + (gpuCoreClock.HasValue ? 20 : 0)
                                   + (chosenGpuLoad ?? 0);

                    if (!bestGpuScore.HasValue || score > bestGpuScore.Value)
                    {
                        bestGpuScore = score;
                        if (!string.IsNullOrWhiteSpace(hardware.Name))
                            snapshot.GpuName = hardware.Name;
                        if (chosenGpuLoad.HasValue)
                            lhmGpuLoad = chosenGpuLoad;
                        snapshot.GpuTemperatureC = gpuCoreTemp;
                        snapshot.GpuHotspotTempC = gpuHotspotTemp;
                        snapshot.GpuMemoryUsedMb = gpuMemUsed;
                        snapshot.GpuMemoryTotalMb = gpuMemTotal ?? _cachedGpuFallbackVramMb;
                        snapshot.GpuMemoryLoadPercent = gpuMemLoad;
                        snapshot.GpuCoreClockMhz = gpuCoreClock;
                        snapshot.GpuMemoryClockMhz = gpuMemClock;
                        snapshot.GpuFanRpm = gpuFanRpm;
                        snapshot.GpuFanPercent = gpuFanPercent;
                        snapshot.GpuPowerWatts = gpuPower;
                    }
                    break;

                case HardwareType.Memory:
                    foreach (var sensor in EnumerateSensors(hardware))
                    {
                        if (sensor.SensorType == SensorType.Temperature &&
                            sensor.Value.HasValue &&
                            sensor.Value.Value > 5 &&
                            sensor.Value.Value < 120)
                        {
                            snapshot.RamTemperatureC = sensor.Value.Value;
                            break;
                        }
                    }
                    break;

                case HardwareType.Storage:
                    if (snapshot.DiskName == "Armazenamento" && !string.IsNullOrWhiteSpace(hardware.Name))
                        snapshot.DiskName = hardware.Name;

                    foreach (var sensor in EnumerateSensors(hardware))
                    {
                        if (!sensor.Value.HasValue || float.IsNaN(sensor.Value.Value))
                            continue;

                        double val = sensor.Value.Value;
                        if (sensor.SensorType == SensorType.Temperature && val > 5 && val < 110)
                        {
                            if (!maxDiskTemp.HasValue || val > maxDiskTemp.Value)
                                maxDiskTemp = val;
                        }
                        else if (sensor.SensorType == SensorType.Load &&
                                 sensor.Name.Contains("Total Activity", StringComparison.OrdinalIgnoreCase))
                        {
                            lhmDiskLoad = Math.Max(lhmDiskLoad ?? 0, val);
                        }
                    }
                    break;

                case HardwareType.Motherboard:
                    foreach (var sub in hardware.SubHardware)
                    {
                        if (!string.IsNullOrWhiteSpace(sub.Name))
                            snapshot.SuperIoName ??= sub.Name;
                    }
                    foreach (var sensor in EnumerateSensors(hardware))
                    {
                        if (sensor.SensorType == SensorType.Temperature &&
                            sensor.Value.HasValue &&
                            sensor.Value.Value > 10 &&
                            sensor.Value.Value < 115)
                        {
                            snapshot.MotherboardTemperatureC ??= sensor.Value.Value;
                        }
                        else if (sensor.SensorType == SensorType.Voltage &&
                                 !snapshot.CpuCoreVoltageV.HasValue &&
                                 sensor.Value.HasValue &&
                                 sensor.Value.Value > 0.4 &&
                                 sensor.Value.Value < 1.8 &&
                                 (sensor.Name.Contains("Vcore", StringComparison.OrdinalIgnoreCase) ||
                                  sensor.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase)))
                        {
                            snapshot.CpuCoreVoltageV = sensor.Value.Value;
                        }
                    }
                    break;
            }
        }

        snapshot.CpuTemperatureC = cpuPackageTemp ?? (cpuCoreTemps.Count > 0 ? cpuCoreTemps.Average() : cpuMaxTemp);
        snapshot.CpuMaxCoreTempC = cpuMaxTemp ?? (cpuCoreTemps.Count > 0 ? cpuCoreTemps.Max() : null);
        if (cpuClocks.Count > 0)
            snapshot.CpuClockMhz = cpuClocks.Average();
        snapshot.DiskTemperatureC = maxDiskTemp;
    }

    private static IEnumerable<ISensor> EnumerateSensors(IHardware hardware)
    {
        foreach (var sensor in hardware.Sensors)
            yield return sensor;

        foreach (var sub in hardware.SubHardware)
        {
            foreach (var sensor in EnumerateSensors(sub))
                yield return sensor;
        }
    }

    private void UpdateNetworkSnapshot(HardwareSnapshot snapshot)
    {
        var now = DateTime.UtcNow;
        SampleNetworkTotals(out long rx, out long tx, out long maxSpeedBps, out string adapterName);

        snapshot.NetworkAdapterName = adapterName;

        double elapsedSec = (now - _lastNetSampleTime).TotalSeconds;
        if (elapsedSec > 0.1 && _lastNetSampleTime != DateTime.MinValue)
        {
            long deltaRx = Math.Max(0, rx - _lastNetBytesReceived);
            long deltaTx = Math.Max(0, tx - _lastNetBytesSent);

            snapshot.NetworkDownloadKbPerSec = (deltaRx / elapsedSec) / 1024.0;
            snapshot.NetworkUploadKbPerSec = (deltaTx / elapsedSec) / 1024.0;

            double totalBitsPerSec = ((deltaRx + deltaTx) * 8.0) / elapsedSec;
            double linkCap = maxSpeedBps > 0 ? maxSpeedBps : 100_000_000.0;
            snapshot.NetworkUsagePercent = Math.Clamp((totalBitsPerSec / linkCap) * 100.0, 0, 100);
        }

        _lastNetBytesReceived = rx;
        _lastNetBytesSent = tx;
        _lastNetSampleTime = now;
    }

    private static void SampleNetworkTotals(out long bytesReceived, out long bytesSent, out long maxSpeedBps, out string primaryName)
    {
        bytesReceived = 0;
        bytesSent = 0;
        maxSpeedBps = 0;
        primaryName = "Rede";

        try
        {
            long highestTraffic = -1;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var stats = nic.GetIPStatistics();
                bytesReceived += stats.BytesReceived;
                bytesSent += stats.BytesSent;

                long traffic = stats.BytesReceived + stats.BytesSent;
                if (traffic > highestTraffic)
                {
                    highestTraffic = traffic;
                    primaryName = nic.Name;
                    if (nic.Speed > 0)
                        maxSpeedBps = nic.Speed;
                }
            }
        }
        catch { }
    }

    private static double? TryReadWmiThermalTemperature()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\cimv2",
                "SELECT Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            double? maxTemp = null;
            foreach (var obj in searcher.Get())
            {
                if (obj["Temperature"] is not null)
                {
                    double kelvin = Convert.ToDouble(obj["Temperature"]);
                    double celsius = kelvin > 200 ? kelvin - 273.15 : kelvin;
                    if (celsius > 10 && celsius < 120)
                        maxTemp = maxTemp.HasValue ? Math.Max(maxTemp.Value, celsius) : celsius;
                }
            }
            if (maxTemp.HasValue)
                return maxTemp;
        }
        catch { }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\WMI",
                "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            double? maxTemp = null;
            foreach (var obj in searcher.Get())
            {
                if (obj["CurrentTemperature"] is not null)
                {
                    double raw = Convert.ToDouble(obj["CurrentTemperature"]);
                    double celsius = (raw / 10.0) - 273.15;
                    if (celsius > 10 && celsius < 120)
                        maxTemp = maxTemp.HasValue ? Math.Max(maxTemp.Value, celsius) : celsius;
                }
            }
            if (maxTemp.HasValue)
                return maxTemp;
        }
        catch { }

        return null;
    }

    private static double? TryReadCounter(PerformanceCounter? counter)
    {
        if (counter is null) return null;
        try
        {
            return counter.NextValue();
        }
        catch
        {
            return null;
        }
    }

    public List<FanChannelInfo> DiscoverFanChannels()
    {
        var result = new List<FanChannelInfo>();
        if (!_computerOpened)
            return result;

        lock (_lhmLock)
        {
            _fanBindings.Clear();
            try
            {
                _computer.Accept(_visitor);
                foreach (var hardware in _computer.Hardware)
                {
                    CollectHardwareFans(hardware, hardware.Name, result);
                }
            }
            catch { }
        }

        // Sort: GPU fans first or Motherboard then GPU? Put Motherboard first, then GPU, then Controllers
        return result
            .OrderBy(f => f.Category switch
            {
                "Placa-mãe" => 0,
                "GPU" => 1,
                _ => 2
            })
            .ThenBy(f => f.DefaultPortName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void CollectHardwareFans(IHardware hardware, string rootName, List<FanChannelInfo> output)
    {
        var controls = hardware.Sensors
            .Where(s => s.SensorType == SensorType.Control)
            .OrderBy(s => s.Index)
            .ToList();

        var rpmSensors = hardware.Sensors
            .Where(s => s.SensorType == SensorType.Fan)
            .OrderBy(s => s.Index)
            .ToList();

        if (controls.Count > 0 || rpmSensors.Count > 0)
        {
            var (category, accentHex) = ClassifyFanHardware(hardware.HardwareType);
            string hwDisplay = string.Equals(rootName, hardware.Name, StringComparison.OrdinalIgnoreCase)
                ? hardware.Name
                : $"{rootName} ({hardware.Name})";

            var usedRpm = new HashSet<ISensor>();

            for (int i = 0; i < controls.Count; i++)
            {
                var ctrlSensor = controls[i];
                // 1. Try exact index match
                var matchedRpm = rpmSensors.FirstOrDefault(r => !usedRpm.Contains(r) && r.Index == ctrlSensor.Index);
                // 2. Fallback: positional match (e.g. NVIDIA GPU Control idx=0 <-> Fan idx=1)
                matchedRpm ??= rpmSensors.FirstOrDefault(r => !usedRpm.Contains(r));

                if (matchedRpm is not null)
                    usedRpm.Add(matchedRpm);

                string id = ctrlSensor.Identifier.ToString();
                var ctrl = ctrlSensor.Control;
                double minVal = ctrl is not null ? Math.Clamp(ctrl.MinSoftwareValue, 0, 100) : 0;
                double maxVal = ctrl is not null ? Math.Clamp(ctrl.MaxSoftwareValue, 1, 100) : 100;

                var binding = new FanBinding
                {
                    ChannelId = id,
                    HardwareName = hwDisplay,
                    Category = category,
                    AccentHex = accentHex,
                    DefaultPortName = FormatFanPortName(ctrlSensor.Name, matchedRpm?.Name, category, i + 1),
                    ControlSensor = ctrlSensor,
                    RpmSensor = matchedRpm
                };
                _fanBindings[id] = binding;

                output.Add(new FanChannelInfo
                {
                    ChannelId = id,
                    HardwareName = hwDisplay,
                    Category = category,
                    AccentHex = accentHex,
                    DefaultPortName = binding.DefaultPortName,
                    IsControllable = ctrl is not null,
                    MinHardwarePercent = minVal,
                    MaxHardwarePercent = maxVal,
                    CurrentRpm = ReadValidSensor(matchedRpm),
                    CurrentPercent = ReadValidSensor(ctrlSensor),
                    ManualPercent = Math.Clamp(ReadValidSensor(ctrlSensor) ?? 50, minVal, maxVal),
                    TempSource = category == "GPU" ? FanTempSource.GpuCore : FanTempSource.Cpu
                });
            }

            // Include read-only RPM-only fan ports (no PWM control sensor)
            int orphanIdx = 0;
            foreach (var rpmSensor in rpmSensors)
            {
                if (usedRpm.Contains(rpmSensor)) continue;
                orphanIdx++;

                string id = rpmSensor.Identifier.ToString();
                var binding = new FanBinding
                {
                    ChannelId = id,
                    HardwareName = hwDisplay,
                    Category = category,
                    AccentHex = accentHex,
                    DefaultPortName = FormatFanPortName(null, rpmSensor.Name, category, controls.Count + orphanIdx),
                    ControlSensor = null,
                    RpmSensor = rpmSensor
                };
                _fanBindings[id] = binding;

                output.Add(new FanChannelInfo
                {
                    ChannelId = id,
                    HardwareName = hwDisplay,
                    Category = category,
                    AccentHex = accentHex,
                    DefaultPortName = binding.DefaultPortName,
                    IsControllable = false,
                    MinHardwarePercent = 0,
                    MaxHardwarePercent = 100,
                    CurrentRpm = ReadValidSensor(rpmSensor),
                    CurrentPercent = null,
                    TempSource = category == "GPU" ? FanTempSource.GpuCore : FanTempSource.Cpu
                });
            }
        }

        foreach (var sub in hardware.SubHardware)
        {
            CollectHardwareFans(sub, rootName, output);
        }
    }

    /// <summary>
    /// Reads the complete live sensor tree across all LibreHardwareMonitor hardware nodes (HWMonitor mode).
    /// </summary>
    public List<RawSensorReading> ReadAllSensors()
    {
        var readings = new List<RawSensorReading>(128);
        if (!_computerOpened)
            return readings;

        lock (_lhmLock)
        {
            foreach (var hardware in _computer.Hardware)
            {
                AppendHardwareSensors(hardware, hardware.Name, readings);
            }
        }

        return readings;
    }

    private static void AppendHardwareSensors(IHardware hardware, string rootName, List<RawSensorReading> output)
    {
        var (hwCategory, accentHex) = ClassifySensorHardware(hardware.HardwareType, hardware.Name);
        string hwDisplay = string.Equals(rootName, hardware.Name, StringComparison.OrdinalIgnoreCase)
            ? hardware.Name
            : $"{rootName}  ›  {hardware.Name}";

        foreach (var sensor in hardware.Sensors)
        {
            if (!sensor.Value.HasValue || float.IsNaN(sensor.Value.Value) || float.IsInfinity(sensor.Value.Value))
                continue;

            var (groupLabel, typeKey, unit, fmt, scale) = DescribeSensorType(sensor.SensorType);
            double val = sensor.Value.Value * scale;
            double min = (sensor.Min.HasValue && !float.IsNaN(sensor.Min.Value)) ? sensor.Min.Value * scale : val;
            double max = (sensor.Max.HasValue && !float.IsNaN(sensor.Max.Value)) ? sensor.Max.Value * scale : val;

            output.Add(new RawSensorReading
            {
                SensorId = sensor.Identifier.ToString(),
                HardwareName = hwDisplay,
                HardwareCategory = hwCategory,
                HardwareAccentHex = accentHex,
                SensorGroup = groupLabel,
                SensorTypeKey = typeKey,
                SensorName = sensor.Name,
                Value = val,
                Min = min,
                Max = max,
                Unit = unit,
                FormatSpec = fmt
            });
        }

        foreach (var sub in hardware.SubHardware)
        {
            AppendHardwareSensors(sub, rootName, output);
        }
    }

    private static (string Category, string AccentHex) ClassifySensorHardware(HardwareType type, string name)
    {
        switch (type)
        {
            case HardwareType.Cpu:
                var cpuC = BrandHelper.GetCpuColor(BrandHelper.DetectCpuBrand(name));
                return ("CPU", $"#{cpuC.R:X2}{cpuC.G:X2}{cpuC.B:X2}");
            case HardwareType.GpuNvidia:
            case HardwareType.GpuAmd:
            case HardwareType.GpuIntel:
                var gpuC = BrandHelper.GetGpuColor(BrandHelper.DetectGpuBrand(name));
                return ("GPU", $"#{gpuC.R:X2}{gpuC.G:X2}{gpuC.B:X2}");
            case HardwareType.Memory:
                return ("Memória", "#B469F5");
            case HardwareType.Storage:
                return ("Armazenamento", "#6CCB5F");
            case HardwareType.Network:
                return ("Rede", "#E08B3E");
            case HardwareType.Motherboard:
            case HardwareType.SuperIO:
                return ("Placa-mãe", "#60CDFF");
            default:
                return ("Controlador", "#94A3B8");
        }
    }

    private static (string GroupLabel, string TypeKey, string Unit, string FormatSpec, double Scale) DescribeSensorType(SensorType type) => type switch
    {
        SensorType.Voltage => ("Voltagens", "Voltage", "V", "F3", 1.0),
        SensorType.Temperature => ("Temperaturas", "Temperature", "°C", "F1", 1.0),
        SensorType.Clock => ("Clocks", "Clock", "MHz", "F0", 1.0),
        SensorType.Load => ("Uso / Carga", "Load", "%", "F1", 1.0),
        SensorType.Fan => ("Ventoinhas (RPM)", "Fan", "RPM", "N0", 1.0),
        SensorType.Control => ("Controle PWM", "Control", "%", "F0", 1.0),
        SensorType.Power => ("Energia (Potência)", "Power", "W", "F1", 1.0),
        SensorType.Current => ("Corrente", "Current", "A", "F2", 1.0),
        SensorType.Data => ("Dados (GB)", "Data", "GB", "F2", 1.0),
        SensorType.SmallData => ("Memória (MB)", "Data", "MB", "F0", 1.0),
        SensorType.Throughput => ("Throughput", "Throughput", "KB/s", "F1", 1.0 / 1024.0),
        SensorType.Factor => ("Multiplicador / Fator", "Other", "×", "F2", 1.0),
        SensorType.Frequency => ("Frequência", "Clock", "Hz", "F0", 1.0),
        SensorType.Level => ("Nível", "Load", "%", "F1", 1.0),
        _ => (type.ToString(), "Other", string.Empty, "F1", 1.0)
    };

    public Dictionary<string, (double? Rpm, double? Percent)> ReadFanTelemetry()
    {
        var telemetry = new Dictionary<string, (double? Rpm, double? Percent)>();
        if (!_computerOpened)
            return telemetry;

        lock (_lhmLock)
        {
            foreach (var (id, binding) in _fanBindings)
            {
                double? rpm = ReadValidSensor(binding.RpmSensor);
                double? pct = ReadValidSensor(binding.ControlSensor);
                telemetry[id] = (rpm, pct);
            }
        }

        return telemetry;
    }

    public (bool Ok, string? Error) ApplyFanControl(string channelId, FanControlMode mode, double targetPercent)
    {
        if (!_computerOpened)
            return (false, "Monitor de hardware não inicializado.");

        lock (_lhmLock)
        {
            if (!_fanBindings.TryGetValue(channelId, out var binding) || binding.Control is null)
                return (false, "Esta porta de fan é somente leitura ou não foi encontrada.");

            try
            {
                if (mode == FanControlMode.Auto)
                {
                    binding.Control.SetDefault();
                }
                else
                {
                    float minV = binding.Control.MinSoftwareValue;
                    float maxV = binding.Control.MaxSoftwareValue;
                    float clamped = Math.Clamp((float)targetPercent, minV, maxV);
                    binding.Control.SetSoftware(clamped);
                }
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }
    }

    public void ResetAllFansToDefault()
    {
        if (!_computerOpened) return;

        lock (_lhmLock)
        {
            foreach (var binding in _fanBindings.Values)
            {
                try
                {
                    binding.Control?.SetDefault();
                }
                catch { }
            }
        }
    }

    private static (string Category, string AccentHex) ClassifyFanHardware(HardwareType type) => type switch
    {
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => ("GPU", "#00B7C3"),
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => ("Placa-mãe", "#4CC2FF"),
        _ => ("Controlador", "#B469F5")
    };

    private static string FormatFanPortName(string? controlName, string? rpmName, string category, int number)
    {
        string? raw = !string.IsNullOrWhiteSpace(controlName) ? controlName : rpmName;
        if (string.IsNullOrWhiteSpace(raw))
            return $"{category} Fan #{number}";
        return raw.Trim();
    }

    private static double? ReadValidSensor(ISensor? sensor)
    {
        if (sensor?.Value is not float val || float.IsNaN(val) || float.IsInfinity(val))
            return null;
        return val >= 0 ? val : null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cpuCounter?.Dispose();
        _diskTimeCounter?.Dispose();
        _diskReadCounter?.Dispose();
        _diskWriteCounter?.Dispose();

        if (_computerOpened)
        {
            lock (_lhmLock)
            {
                try
                {
                    _computer.Close();
                }
                catch { }
            }
        }
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware)
                sub.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
