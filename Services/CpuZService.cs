using System.Management;
using System.Runtime.Intrinsics.X86;
using System.Text.RegularExpressions;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public static partial class CpuZService
{
    public static CpuZData Collect()
    {
        var data = new CpuZData
        {
            Instructions = DetectSupportedInstructions(),
            PhysicalCores = Math.Max(1, Environment.ProcessorCount / 2),
            LogicalThreads = Environment.ProcessorCount
        };

        CollectCpuDetails(data);
        CollectCaches(data);
        CollectMainboardAndBios(data);
        CollectMemoryAndSpd(data);

        // Reuse SystemInventoryService for accurate 64-bit VRAM GPUs
        var inv = SystemInventoryService.CollectInventory();
        data.Gpus = inv.Gpus;

        return data;
    }

    private static void CollectCpuDetails(CpuZData data)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Manufacturer, Description, SocketDesignation, NumberOfCores, NumberOfLogicalProcessors, ExtClock, CurrentVoltage, Revision FROM Win32_Processor");

            foreach (var obj in searcher.Get())
            {
                string spec = Clean(obj["Name"]) ?? "Processador não identificado";
                string vendor = Clean(obj["Manufacturer"]) ?? "N/D";
                string desc = Clean(obj["Description"]) ?? string.Empty;
                string socket = Clean(obj["SocketDesignation"]) ?? "N/D";

                data.CpuSpecification = spec;
                data.CpuName = SimplifyCpuShortName(spec);
                data.CpuVendor = vendor;
                data.CpuBrand = BrandHelper.DetectCpuBrand(spec);
                data.CpuPackage = socket;

                int cores = ToInt(obj["NumberOfCores"]);
                int threads = ToInt(obj["NumberOfLogicalProcessors"]);
                if (cores > 0) data.PhysicalCores = cores;
                if (threads > 0) data.LogicalThreads = threads;

                int extClock = ToInt(obj["ExtClock"]);
                if (extClock > 50 && extClock < 500)
                    data.BaseBusMhz = extClock;

                int rawVolt = ToInt(obj["CurrentVoltage"]);
                if (rawVolt > 0 && rawVolt < 30)
                    data.FallbackVoltageV = rawVolt / 10.0;

                int rev = ToInt(obj["Revision"]);
                if (rev > 0)
                    data.Revision = $"0x{rev:X4}";

                // Parse "Intel64 Family 6 Model 60 Stepping 3" or "AMD64 Family 25 Model 33 Stepping 0"
                var match = FamilyModelSteppingRegex().Match(desc);
                if (match.Success)
                {
                    int fam = int.Parse(match.Groups[1].Value);
                    int mod = int.Parse(match.Groups[2].Value);
                    int stp = int.Parse(match.Groups[3].Value);

                    data.Family = $"{fam} (0x{fam:X})";
                    data.Model = $"{mod} (0x{mod:X2})";
                    data.Stepping = stp.ToString();
                    data.CpuCodeName = ResolveMicroarchitecture(data.CpuBrand, fam, mod, spec);
                }
                else
                {
                    data.CpuCodeName = ResolveMicroarchitectureByName(data.CpuBrand, spec);
                }

                break;
            }
        }
        catch { }
    }

    private static void CollectCaches(CpuZData data)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Purpose, Level, InstalledSize, MaxCacheSize FROM Win32_CacheMemory");

            foreach (var obj in searcher.Get())
            {
                int sizeKb = ToInt(obj["InstalledSize"]);
                if (sizeKb <= 0) sizeKb = ToInt(obj["MaxCacheSize"]);
                if (sizeKb <= 0) continue;

                int levelCode = ToInt(obj["Level"]);
                string purpose = Clean(obj["Purpose"]) ?? string.Empty;

                string levelLabel = levelCode switch
                {
                    3 => "Cache L1",
                    4 => "Cache L2",
                    5 => "Cache L3",
                    6 => "Cache L4",
                    _ => string.IsNullOrWhiteSpace(purpose) ? "Cache" : purpose
                };

                string sizeText = sizeKb >= 1024 ? $"{sizeKb / 1024.0:0.#} MB" : $"{sizeKb} KB";
                string desc = levelCode switch
                {
                    3 when data.PhysicalCores > 1 => $"{sizeKb / data.PhysicalCores} KB por núcleo ({data.PhysicalCores}×)",
                    4 when data.PhysicalCores > 1 => $"{sizeKb / data.PhysicalCores} KB por núcleo ({data.PhysicalCores}×)",
                    5 => "Compartilhado entre todos os núcleos",
                    _ => purpose
                };

                data.Caches.Add(new CacheLevelInfo
                {
                    Level = levelLabel,
                    SizeText = sizeText,
                    Description = desc
                });
            }
        }
        catch { }
    }

    private static void CollectMainboardAndBios(CpuZData data)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard");
            foreach (var obj in searcher.Get())
            {
                data.BoardManufacturer = Clean(obj["Manufacturer"]) ?? "N/D";
                data.BoardModel = Clean(obj["Product"]) ?? "N/D";
                string ver = Clean(obj["Version"]) ?? "N/D";
                data.BoardRevision = ver.Equals("Default string", StringComparison.OrdinalIgnoreCase) ? "N/D" : ver;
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
                data.BiosBrand = Clean(obj["Manufacturer"]) ?? "N/D";
                data.BiosVersion = Clean(obj["SMBIOSBIOSVersion"]) ?? "N/D";
                data.BiosDate = FormatWmiDate(obj["ReleaseDate"]?.ToString());
                break;
            }
        }
        catch { }
    }

    private static void CollectMemoryAndSpd(CpuZData data)
    {
        int totalSlots = 0;
        try
        {
            using var arr = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
            foreach (var obj in arr.Get())
                totalSlots += ToInt(obj["MemoryDevices"]);
        }
        catch { }

        double totalGb = 0;
        int maxSpeedMhz = 0;
        string detectedType = "N/D";
        var channels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int slotIdx = 0;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceLocator, BankLabel, Capacity, ConfiguredClockSpeed, Speed, Manufacturer, PartNumber, SerialNumber, MemoryType, SMBIOSMemoryType, ConfiguredVoltage, DataWidth, FormFactor FROM Win32_PhysicalMemory");

            foreach (var obj in searcher.Get())
            {
                slotIdx++;
                ulong capBytes = obj["Capacity"] is not null ? Convert.ToUInt64(obj["Capacity"]) : 0;
                double capGb = capBytes / (1024.0 * 1024.0 * 1024.0);
                totalGb += capGb;

                int cfgSpeed = ToInt(obj["ConfiguredClockSpeed"]);
                int ratedSpeed = ToInt(obj["Speed"]);
                int speed = cfgSpeed > 0 ? cfgSpeed : ratedSpeed;
                if (speed > maxSpeedMhz) maxSpeedMhz = speed;

                int smbiosType = ToInt(obj["SMBIOSMemoryType"]);
                int legacyType = ToInt(obj["MemoryType"]);
                string memType = DecodeMemoryType(smbiosType > 0 ? smbiosType : legacyType);
                if (detectedType == "N/D" && memType != "N/D")
                    detectedType = memType;

                string locator = Clean(obj["DeviceLocator"]) ?? Clean(obj["BankLabel"]) ?? $"Slot #{slotIdx}";
                DetectChannelTag(locator, channels);

                string mfg = DecodeRamManufacturer(Clean(obj["Manufacturer"]) ?? "N/D");
                string part = Clean(obj["PartNumber"]) ?? "N/D";
                string serial = Clean(obj["SerialNumber"]) ?? "N/D";
                if (serial is "00000000" or "0" or "None") serial = "Não informado";

                int dataWidth = ToInt(obj["DataWidth"]);
                int formCode = ToInt(obj["FormFactor"]);
                int voltMv = ToInt(obj["ConfiguredVoltage"]);

                string pcRating = BuildPcBandwidthRating(memType, speed);
                string maxBw = speed > 0 ? $"{pcRating} ({speed} MT/s)" : "N/D";
                string voltText = voltMv > 0
                    ? $"{voltMv / 1000.0:F2} V"
                    : EstimateStandardVoltage(memType);

                data.SpdSlots.Add(new SpdSlotInfo
                {
                    SlotTitle = $"Slot #{slotIdx} — {locator}",
                    DeviceLocator = locator,
                    ModuleSize = capGb >= 1 ? $"{capGb:F0} GB" : $"{capBytes / (1024.0 * 1024.0):F0} MB",
                    MemoryType = memType,
                    MaxBandwidth = maxBw,
                    Manufacturer = mfg,
                    PartNumber = part,
                    SerialNumber = serial,
                    FormFactor = DecodeFormFactor(formCode),
                    Voltage = voltText,
                    DataWidth = dataWidth > 0 ? $"{dataWidth} bits" : "64 bits"
                });
            }
        }
        catch { }

        data.MemoryType = detectedType;
        data.MemoryTotalSize = totalGb > 0 ? $"{totalGb:F0} GB" : "N/D";
        data.MemorySlotsUsage = totalSlots > 0 ? $"{data.SpdSlots.Count} de {totalSlots} slots usados" : $"{data.SpdSlots.Count} módulo(s)";

        data.MemoryChannels = channels.Count switch
        {
            >= 4 => "Quad Channel",
            2 or 3 => "Dual Channel",
            1 => "Single Channel",
            _ => data.SpdSlots.Count >= 2 ? "Dual Channel (estimado)" : "Single Channel"
        };

        if (maxSpeedMhz > 0)
        {
            // DDR transfers twice per clock cycle; CPU-Z displays real DRAM frequency = MT/s / 2
            data.MemoryDramFreq = $"{maxSpeedMhz / 2.0:F1} MHz";
            data.MemoryEffectiveSpeed = $"{maxSpeedMhz} MT/s (efetivo)";
        }
        else
        {
            data.MemoryDramFreq = "N/D";
            data.MemoryEffectiveSpeed = "N/D";
        }
    }

    private static string DetectSupportedInstructions()
    {
        var list = new List<string>(20);
        if (Environment.Is64BitOperatingSystem) list.Add("x86-64");
        if (Sse.IsSupported) list.Add("SSE");
        if (Sse2.IsSupported) list.Add("SSE2");
        if (Sse3.IsSupported) list.Add("SSE3");
        if (Ssse3.IsSupported) list.Add("SSSE3");
        if (Sse41.IsSupported) list.Add("SSE4.1");
        if (Sse42.IsSupported) list.Add("SSE4.2");
        if (Popcnt.IsSupported) list.Add("POPCNT");
        if (Aes.IsSupported) list.Add("AES-NI");
        if (Pclmulqdq.IsSupported) list.Add("PCLMULQDQ");
        if (Avx.IsSupported) list.Add("AVX");
        if (Avx2.IsSupported) list.Add("AVX2");
        if (Fma.IsSupported) list.Add("FMA3");
        if (Bmi1.IsSupported) list.Add("BMI1");
        if (Bmi2.IsSupported) list.Add("BMI2");
        if (Lzcnt.IsSupported) list.Add("LZCNT");
        if (Avx512F.IsSupported) list.Add("AVX-512F");
        if (Avx512BW.IsSupported) list.Add("AVX-512BW");
        if (Avx512Vbmi.IsSupported) list.Add("AVX-512VBMI");

        return list.Count > 0 ? string.Join(", ", list) : "N/D";
    }

    private static string ResolveMicroarchitecture(HardwareBrand brand, int family, int model, string spec)
    {
        if (brand == HardwareBrand.Intel && family == 6)
        {
            return model switch
            {
                0x2A or 0x2D => "Sandy Bridge (32 nm)",
                0x3A or 0x3E => "Ivy Bridge (22 nm)",
                0x3C or 0x3F or 0x45 or 0x46 => "Haswell (22 nm)",
                0x3D or 0x47 or 0x4F or 0x56 => "Broadwell (14 nm)",
                0x4E or 0x5E => "Skylake (14 nm)",
                0x8E or 0x9E => spec.Contains("9", StringComparison.Ordinal) || spec.Contains("8", StringComparison.Ordinal)
                    ? "Coffee Lake (14 nm)" : "Kaby Lake (14 nm)",
                0xA5 or 0xA6 => "Comet Lake (14 nm)",
                0x7D or 0x7E => "Ice Lake (10 nm)",
                0x8C or 0x8D => "Tiger Lake (10 nm)",
                0xA7 => "Rocket Lake (14 nm)",
                0x97 or 0x9A => "Alder Lake (Intel 7)",
                0xB7 or 0xBA or 0xBF => "Raptor Lake (Intel 7)",
                0xAA => "Meteor Lake (Intel 4)",
                0xC6 => "Arrow Lake",
                _ => ResolveMicroarchitectureByName(brand, spec)
            };
        }

        if (brand == HardwareBrand.Amd)
        {
            return family switch
            {
                21 => "Bulldozer / Piledriver",
                23 => model switch
                {
                    0x01 or 0x11 or 0x18 => "Zen (14 nm)",
                    0x08 => "Zen+ (12 nm)",
                    0x31 or 0x60 or 0x71 => "Zen 2 (7 nm)",
                    _ => "Zen / Zen 2"
                },
                25 => model switch
                {
                    0x21 or 0x50 => "Zen 3 (7 nm)",
                    0x61 or 0x74 => "Zen 4 (5 nm)",
                    _ => "Zen 3 / Zen 4"
                },
                26 => "Zen 5 (4 nm)",
                _ => ResolveMicroarchitectureByName(brand, spec)
            };
        }

        return ResolveMicroarchitectureByName(brand, spec);
    }

    private static string ResolveMicroarchitectureByName(HardwareBrand brand, string spec)
    {
        if (brand == HardwareBrand.Intel) return "Intel Core Architecture";
        if (brand == HardwareBrand.Amd) return "AMD Zen Architecture";
        return "x86-64";
    }

    private static string SimplifyCpuShortName(string spec)
    {
        int atIdx = spec.IndexOf('@');
        string trimmed = atIdx > 0 ? spec[..atIdx].Trim() : spec;
        return trimmed
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("CPU", "", StringComparison.OrdinalIgnoreCase)
            .Replace("  ", " ")
            .Trim();
    }

    private static void DetectChannelTag(string locator, HashSet<string> channels)
    {
        var m = ChannelRegex().Match(locator);
        if (m.Success)
            channels.Add(m.Groups[1].Value.ToUpperInvariant());
    }

    private static string BuildPcBandwidthRating(string memType, int speedMhz)
    {
        int bw = speedMhz * 8;
        string prefix = memType switch
        {
            "DDR3" => "PC3",
            "DDR4" => "PC4",
            "DDR5" => "PC5",
            "DDR2" => "PC2",
            _ => "PC"
        };
        return $"{prefix}-{bw}";
    }

    private static string EstimateStandardVoltage(string memType) => memType switch
    {
        "DDR3" => "~1,50 V (padrão DDR3)",
        "DDR4" => "~1,20 V (padrão DDR4)",
        "DDR5" => "~1,10 V (padrão DDR5)",
        _ => "N/D"
    };

    private static string DecodeMemoryType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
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

    private static string DecodeFormFactor(int code) => code switch
    {
        8 => "DIMM (Desktop)",
        12 => "SO-DIMM (Notebook)",
        13 => "SRIMM",
        _ => "DIMM"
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
            "0502" => "Patriot",
            "04EF" => "Team Group",
            "0000" or "UNKNOWN" => "Não informado",
            _ => raw
        };
    }

    private static string? Clean(object? val)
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

    private static string FormatWmiDate(string? dmtf)
    {
        if (string.IsNullOrWhiteSpace(dmtf) || dmtf.Length < 8) return "N/D";
        try { return ManagementDateTimeConverter.ToDateTime(dmtf).ToString("dd/MM/yyyy"); }
        catch { return $"{dmtf[6..8]}/{dmtf[4..6]}/{dmtf[..4]}"; }
    }

    [GeneratedRegex(@"Family\s+(\d+)\s+Model\s+(\d+)\s+Stepping\s+(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FamilyModelSteppingRegex();

    [GeneratedRegex(@"Channel\s*([A-D])|DIMM[_\s]*([A-D])\d", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ChannelRegex();
}
