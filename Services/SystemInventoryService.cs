using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using Microsoft.Win32;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public static class SystemInventoryService
{
    public static SystemInventory CollectInventory()
    {
        var inv = new SystemInventory { CollectedAt = DateTime.Now };

        CollectCpu(inv);
        CollectMotherboardAndBios(inv);
        CollectGpus(inv);
        CollectRam(inv);
        CollectDisks(inv);
        CollectNetwork(inv);
        CollectAudio(inv);
        CollectMonitors(inv);
        CollectSystemInfo(inv);

        return inv;
    }

    private static void CollectCpu(SystemInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Manufacturer, SocketDesignation, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, Architecture FROM Win32_Processor");
            foreach (var obj in searcher.Get())
            {
                inv.CpuModel = CleanString(obj["Name"]) ?? "Não identificado";
                string manufacturer = CleanString(obj["Manufacturer"]) ?? "N/D";
                string socket = CleanString(obj["SocketDesignation"]) ?? "N/D";
                int cores = ToInt(obj["NumberOfCores"]);
                int threads = ToInt(obj["NumberOfLogicalProcessors"]);
                int maxMhz = ToInt(obj["MaxClockSpeed"]);
                int l2Kb = ToInt(obj["L2CacheSize"]);
                int l3Kb = ToInt(obj["L3CacheSize"]);
                string arch = DecodeArchitecture(ToInt(obj["Architecture"]));

                inv.CpuRows.Add(new SpecRow { Label = "Fabricante", Value = manufacturer });
                inv.CpuRows.Add(new SpecRow { Label = "Soquete", Value = socket });
                inv.CpuRows.Add(new SpecRow { Label = "Núcleos / Threads", Value = $"{cores} núcleos / {threads} threads" });
                if (maxMhz > 0)
                    inv.CpuRows.Add(new SpecRow { Label = "Clock Base / Máx", Value = $"{maxMhz / 1000.0:F2} GHz ({maxMhz} MHz)" });
                if (l2Kb > 0 || l3Kb > 0)
                    inv.CpuRows.Add(new SpecRow { Label = "Cache L2 / L3", Value = $"L2: {FormatCacheKb(l2Kb)}  •  L3: {FormatCacheKb(l3Kb)}" });
                inv.CpuRows.Add(new SpecRow { Label = "Arquitetura", Value = arch });
                break;
            }
        }
        catch { }
    }

    private static void CollectMotherboardAndBios(SystemInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Manufacturer, Product, Version, SerialNumber FROM Win32_BaseBoard");
            foreach (var obj in searcher.Get())
            {
                string mfg = CleanString(obj["Manufacturer"]) ?? "N/D";
                string prod = CleanString(obj["Product"]) ?? "Não identificada";
                string ver = CleanString(obj["Version"]) ?? string.Empty;
                string serial = CleanString(obj["SerialNumber"]) ?? string.Empty;

                inv.MotherboardModel = prod;
                inv.MotherboardRows.Add(new SpecRow { Label = "Fabricante", Value = mfg });
                inv.MotherboardRows.Add(new SpecRow { Label = "Modelo", Value = prod });
                if (!string.IsNullOrWhiteSpace(ver) && !ver.Equals("Default string", StringComparison.OrdinalIgnoreCase))
                    inv.MotherboardRows.Add(new SpecRow { Label = "Revisão / Versão", Value = ver });
                if (!string.IsNullOrWhiteSpace(serial) &&
                    !serial.Contains("Default", StringComparison.OrdinalIgnoreCase) &&
                    !serial.Contains("To be filled", StringComparison.OrdinalIgnoreCase))
                {
                    inv.MotherboardRows.Add(new SpecRow { Label = "Nº de Série", Value = serial });
                }
                break;
            }
        }
        catch { }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
            foreach (var obj in searcher.Get())
            {
                string biosMfg = CleanString(obj["Manufacturer"]) ?? "N/D";
                string biosVer = CleanString(obj["SMBIOSBIOSVersion"]) ?? "N/D";
                string dateText = FormatWmiDate(obj["ReleaseDate"]?.ToString());

                inv.MotherboardRows.Add(new SpecRow { Label = "BIOS / UEFI", Value = $"{biosVer} ({biosMfg})" });
                if (!string.IsNullOrWhiteSpace(dateText))
                    inv.MotherboardRows.Add(new SpecRow { Label = "Data da BIOS", Value = dateText });
                break;
            }
        }
        catch { }
    }

    private static void CollectGpus(SystemInventory inv)
    {
        var regVramMap = ReadGpuRegistryVramMap();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, AdapterCompatibility, AdapterRAM, DriverVersion, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                string model = CleanString(obj["Name"]) ?? "GPU não identificada";
                string mfg = CleanString(obj["AdapterCompatibility"]) ?? "N/D";
                string driver = CleanString(obj["DriverVersion"]) ?? "N/D";

                ulong vramBytes = 0;
                if (regVramMap.TryGetValue(model, out ulong exactBytes) && exactBytes > 0)
                    vramBytes = exactBytes;
                else if (obj["AdapterRAM"] is not null)
                    vramBytes = Convert.ToUInt64(obj["AdapterRAM"]);

                string vramText = vramBytes > 0 ? FormatBytes(vramBytes) : "N/D";

                int w = ToInt(obj["CurrentHorizontalResolution"]);
                int h = ToInt(obj["CurrentVerticalResolution"]);
                int hz = ToInt(obj["CurrentRefreshRate"]);
                string resText = w > 0 && h > 0
                    ? (hz > 0 ? $"{w} × {h} @ {hz} Hz" : $"{w} × {h}")
                    : "Sem monitor ativo";

                var gpuBrand = BrandHelper.DetectGpuBrand(model);
                var gpuColor = BrandHelper.GetGpuColor(gpuBrand);

                inv.Gpus.Add(new GpuSpec
                {
                    Model = model,
                    Manufacturer = mfg,
                    VramText = vramText,
                    DriverVersion = driver,
                    ResolutionText = resText,
                    Brand = gpuBrand,
                    BrandColorHex = $"#{gpuColor.R:X2}{gpuColor.G:X2}{gpuColor.B:X2}"
                });
            }
        }
        catch { }
    }

    private static Dictionary<string, ulong> ReadGpuRegistryVramMap()
    {
        var map = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey is null) return map;

            foreach (string subName in classKey.GetSubKeyNames())
            {
                if (subName.Length != 4) continue;
                try
                {
                    using var sub = classKey.OpenSubKey(subName);
                    if (sub is null) continue;

                    string? desc = sub.GetValue("DriverDesc")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(desc)) continue;

                    object? qwObj = sub.GetValue("HardwareInformation.qwMemorySize");
                    if (qwObj is long lVal && lVal > 0)
                    {
                        map[desc] = (ulong)lVal;
                    }
                    else if (qwObj is ulong ulVal && ulVal > 0)
                    {
                        map[desc] = ulVal;
                    }
                    else if (sub.GetValue("HardwareInformation.MemorySize") is byte[] bytes && bytes.Length >= 4)
                    {
                        ulong val = bytes.Length >= 8 ? BitConverter.ToUInt64(bytes, 0) : BitConverter.ToUInt32(bytes, 0);
                        if (val > 0) map[desc] = val;
                    }
                }
                catch { }
            }
        }
        catch { }
        return map;
    }

    private static void CollectRam(SystemInventory inv)
    {
        int totalSlots = 0;
        try
        {
            using var arrSearcher = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
            foreach (var obj in arrSearcher.Get())
                totalSlots += ToInt(obj["MemoryDevices"]);
        }
        catch { }

        double totalGb = 0;
        int maxSpeed = 0;
        string commonType = string.Empty;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT BankLabel, DeviceLocator, Capacity, ConfiguredClockSpeed, Speed, Manufacturer, PartNumber, MemoryType, SMBIOSMemoryType FROM Win32_PhysicalMemory");
            foreach (var obj in searcher.Get())
            {
                ulong capBytes = obj["Capacity"] is not null ? Convert.ToUInt64(obj["Capacity"]) : 0;
                double capGb = capBytes / (1024.0 * 1024.0 * 1024.0);
                totalGb += capGb;

                int cfgSpeed = ToInt(obj["ConfiguredClockSpeed"]);
                int ratedSpeed = ToInt(obj["Speed"]);
                int speed = cfgSpeed > 0 ? cfgSpeed : ratedSpeed;
                if (speed > maxSpeed) maxSpeed = speed;

                int smbiosType = ToInt(obj["SMBIOSMemoryType"]);
                int legacyType = ToInt(obj["MemoryType"]);
                string memType = DecodeMemoryType(smbiosType > 0 ? smbiosType : legacyType);
                if (string.IsNullOrEmpty(commonType) && memType != "N/D")
                    commonType = memType;

                string slot = CleanString(obj["DeviceLocator"]) ?? CleanString(obj["BankLabel"]) ?? "Slot";
                string rawMfg = CleanString(obj["Manufacturer"]) ?? "N/D";
                string decodedMfg = DecodeRamManufacturer(rawMfg);
                string partNumber = CleanString(obj["PartNumber"]) ?? "N/D";

                inv.RamSticks.Add(new RamStickSpec
                {
                    Slot = slot,
                    CapacityText = capGb >= 1 ? $"{capGb:F0} GB" : $"{capBytes / (1024.0 * 1024.0):F0} MB",
                    SpeedText = speed > 0 ? $"{speed} MHz" : "N/D",
                    MemoryTypeText = memType,
                    Manufacturer = decodedMfg,
                    PartNumber = partNumber
                });
            }
        }
        catch { }

        string slotsPart = totalSlots > 0 ? $"{inv.RamSticks.Count}/{totalSlots} slots" : $"{inv.RamSticks.Count} pente(s)";
        string speedPart = maxSpeed > 0 ? $" • {maxSpeed} MHz" : string.Empty;
        string typePart = !string.IsNullOrEmpty(commonType) ? $" {commonType}" : string.Empty;
        inv.RamSummary = $"{totalGb:F0} GB{typePart} ({slotsPart}){speedPart}";
    }

    private static void CollectDisks(SystemInventory inv)
    {
        // Try MSFT_PhysicalDisk (Storage namespace) for accurate SSD vs HDD MediaType & BusType
        var storageMediaMap = new Dictionary<string, (string Media, string Bus)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var storageSearcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT FriendlyName, Model, MediaType, BusType FROM MSFT_PhysicalDisk");
            foreach (var obj in storageSearcher.Get())
            {
                string key = CleanString(obj["Model"]) ?? CleanString(obj["FriendlyName"]) ?? string.Empty;
                if (string.IsNullOrEmpty(key)) continue;

                int mt = ToInt(obj["MediaType"]);
                string media = mt switch
                {
                    3 => "HDD",
                    4 => "SSD",
                    5 => "SCM",
                    _ => string.Empty
                };

                int bt = ToInt(obj["BusType"]);
                string bus = bt switch
                {
                    17 => "NVMe",
                    11 => "SATA",
                    7 => "USB",
                    8 => "RAID",
                    3 => "ATA",
                    _ => string.Empty
                };

                storageMediaMap[key] = (media, bus);
            }
        }
        catch { }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Model, Size, InterfaceType, MediaType, FirmwareRevision FROM Win32_DiskDrive");
            foreach (var obj in searcher.Get())
            {
                string model = CleanString(obj["Model"]) ?? "Disco não identificado";
                ulong sizeBytes = obj["Size"] is not null ? Convert.ToUInt64(obj["Size"]) : 0;
                if (sizeBytes == 0 && model.Contains("Mass Storage", StringComparison.OrdinalIgnoreCase))
                    continue; // Skip empty card reader slots

                string iface = CleanString(obj["InterfaceType"]) ?? "N/D";
                string mediaType = CleanString(obj["MediaType"]) ?? "N/D";
                string fw = CleanString(obj["FirmwareRevision"]) ?? "N/D";

                if (storageMediaMap.TryGetValue(model, out var extra))
                {
                    if (!string.IsNullOrEmpty(extra.Bus)) iface = extra.Bus;
                    if (!string.IsNullOrEmpty(extra.Media)) mediaType = extra.Media;
                }
                else
                {
                    if (model.Contains("NVMe", StringComparison.OrdinalIgnoreCase))
                    {
                        iface = "NVMe";
                        mediaType = "SSD";
                    }
                    else if (model.Contains("SSD", StringComparison.OrdinalIgnoreCase))
                    {
                        mediaType = "SSD";
                    }
                    else if (mediaType.Contains("Fixed", StringComparison.OrdinalIgnoreCase))
                    {
                        mediaType = "Disco Interno (HDD/SSD)";
                    }
                    else if (mediaType.Contains("Removable", StringComparison.OrdinalIgnoreCase))
                    {
                        mediaType = "Removível (USB)";
                    }
                }

                inv.Disks.Add(new DiskSpec
                {
                    Model = model,
                    CapacityText = sizeBytes > 0 ? FormatDiskSize(sizeBytes) : "Sem mídia",
                    InterfaceText = iface,
                    MediaTypeText = mediaType,
                    Firmware = fw
                });
            }
        }
        catch { }
    }

    private static void CollectNetwork(SystemInventory inv)
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                if (nic.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
                    nic.OperationalStatus != OperationalStatus.Up)
                    continue;

                string speed = nic.Speed > 0
                    ? (nic.Speed >= 1_000_000_000 ? $"{nic.Speed / 1_000_000_000.0:0.#} Gbps" : $"{nic.Speed / 1_000_000.0:0} Mbps")
                    : "N/D";

                string mac = string.Join(":", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
                string status = nic.OperationalStatus == OperationalStatus.Up ? "Conectado" : "Desconectado";

                inv.NetworkAdapters.Add(new NetworkSpec
                {
                    Name = $"{nic.Description} ({nic.Name})",
                    Manufacturer = nic.NetworkInterfaceType.ToString(),
                    SpeedText = speed,
                    MacAddress = string.IsNullOrEmpty(mac) ? "N/D" : mac,
                    Status = status
                });
            }
        }
        catch { }
    }

    private static void CollectAudio(SystemInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, Manufacturer FROM Win32_SoundDevice");
            foreach (var obj in searcher.Get())
            {
                string name = CleanString(obj["Name"]) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name)) continue;
                string mfg = CleanString(obj["Manufacturer"]) ?? "N/D";
                inv.AudioDevices.Add(new AudioSpec { Name = name, Manufacturer = mfg });
            }
        }
        catch { }
    }

    private static void CollectMonitors(SystemInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\WMI",
                "SELECT ManufacturerName, UserFriendlyName FROM WmiMonitorID");
            foreach (var obj in searcher.Get())
            {
                string name = DecodeUshortString(obj["UserFriendlyName"] as ushort[]);
                string mfgCode = DecodeUshortString(obj["ManufacturerName"] as ushort[]);
                string mfg = DecodeMonitorManufacturer(mfgCode);

                if (string.IsNullOrWhiteSpace(name))
                    name = "Monitor Genérico PnP";

                inv.Monitors.Add(new MonitorSpec
                {
                    Name = name,
                    Manufacturer = mfg,
                    Resolution = string.Empty
                });
            }
        }
        catch { }
    }

    private static void CollectSystemInfo(SystemInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem");
            foreach (var obj in searcher.Get())
            {
                inv.SystemRows.Add(new SpecRow { Label = "Sistema Operacional", Value = CleanString(obj["Caption"]) ?? Environment.OSVersion.ToString() });
                inv.SystemRows.Add(new SpecRow { Label = "Versão / Build", Value = $"{CleanString(obj["Version"])} (Build {CleanString(obj["BuildNumber"])})" });
                inv.SystemRows.Add(new SpecRow { Label = "Arquitetura", Value = CleanString(obj["OSArchitecture"]) ?? (Environment.Is64BitOperatingSystem ? "64 bits" : "32 bits") });
                break;
            }
        }
        catch { }

        inv.SystemRows.Add(new SpecRow { Label = "Nome do Computador", Value = Environment.MachineName });
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        inv.SystemRows.Add(new SpecRow
        {
            Label = "Tempo Ligado",
            Value = uptime.Days > 0
                ? $"{uptime.Days}d {uptime.Hours}h {uptime.Minutes}m"
                : $"{uptime.Hours}h {uptime.Minutes}m"
        });
    }

    private static string? CleanString(object? val)
    {
        string? s = val?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static int ToInt(object? val)
    {
        if (val is null) return 0;
        try { return Convert.ToInt32(val); }
        catch { return 0; }
    }

    private static string DecodeArchitecture(int code) => code switch
    {
        0 => "x86 (32 bits)",
        5 => "ARM",
        9 => "x64 (64 bits)",
        12 => "ARM64",
        _ => Environment.Is64BitOperatingSystem ? "x64 (64 bits)" : "x86"
    };

    private static string DecodeMemoryType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        22 => "DDR2 FB-DIMM",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => "N/D"
    };

    private static string DecodeRamManufacturer(string raw)
    {
        string upper = raw.Trim().ToUpperInvariant();
        return upper switch
        {
            "0215" or "029E" => "Corsair",
            "0198" or "8098" => "Kingston",
            "04CD" => "G.Skill",
            "802C" or "002C" or "059B" => "Micron / Crucial",
            "80CE" or "00CE" => "Samsung",
            "80AD" or "00AD" => "SK Hynix",
            "014F" => "Transcend",
            "04CB" => "ADATA",
            "017A" => "Apacer",
            "0502" => "Patriot",
            "04EF" => "Team Group",
            "0000" or "UNKNOWN" => "Não informado",
            _ => raw
        };
    }

    private static string DecodeMonitorManufacturer(string code) => code.ToUpperInvariant() switch
    {
        "SAM" => "Samsung",
        "GSM" or "LGD" => "LG",
        "AOC" => "AOC",
        "DEL" => "Dell",
        "ACI" or "AUS" => "ASUS",
        "ACR" => "Acer",
        "BNQ" => "BenQ",
        "HWP" or "HPN" => "HP",
        "LEN" => "Lenovo",
        "MSI" => "MSI",
        "PHL" => "Philips",
        "GBT" => "Gigabyte",
        "VSC" => "ViewSonic",
        "" => "N/D",
        _ => code
    };

    private static string DecodeUshortString(ushort[]? arr)
    {
        if (arr is null || arr.Length == 0) return string.Empty;
        var sb = new StringBuilder(arr.Length);
        foreach (ushort ch in arr)
        {
            if (ch == 0) break;
            if (ch >= 32 && ch <= 126)
                sb.Append((char)ch);
        }
        return sb.ToString().Trim();
    }

    private static string FormatCacheKb(int kb)
    {
        if (kb <= 0) return "N/D";
        return kb >= 1024 ? $"{kb / 1024.0:0.#} MB" : $"{kb} KB";
    }

    private static string FormatBytes(ulong bytes)
    {
        double gb = bytes / (1024.0 * 1024.0 * 1024.0);
        if (gb >= 1.0) return $"{gb:F1} GB";
        return $"{bytes / (1024.0 * 1024.0):F0} MB";
    }

    private static string FormatDiskSize(ulong bytes)
    {
        // Storage manufacturers use decimal GB/TB (1000^3), show practical readable size
        double tb = bytes / 1_000_000_000_000.0;
        if (tb >= 1.0) return $"{tb:F2} TB ({bytes / (1024.0 * 1024.0 * 1024.0):F0} GiB)";
        double gb = bytes / 1_000_000_000.0;
        return $"{gb:F0} GB";
    }

    private static string FormatWmiDate(string? dmtf)
    {
        if (string.IsNullOrWhiteSpace(dmtf) || dmtf.Length < 8) return string.Empty;
        try
        {
            var dt = ManagementDateTimeConverter.ToDateTime(dmtf);
            return dt.ToString("dd/MM/yyyy");
        }
        catch
        {
            return $"{dmtf[6..8]}/{dmtf[4..6]}/{dmtf[..4]}";
        }
    }
}
