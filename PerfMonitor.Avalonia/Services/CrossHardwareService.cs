using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using PerfMonitor.AvaloniaApp.Models;

namespace PerfMonitor.AvaloniaApp.Services;

public sealed class CrossHardwareService
{
    // Linux /proc/stat delta tracking
    private long _prevCpuTotal;
    private long _prevCpuIdle;

    // Disk /proc/diskstats delta tracking
    private long _prevDiskReadSectors;
    private long _prevDiskWriteSectors;
    private DateTime _prevDiskTime = DateTime.MinValue;

    // Network delta tracking (works on both Linux & Windows!)
    private long _prevNetRx;
    private long _prevNetTx;
    private DateTime _prevNetTime = DateTime.MinValue;

    // Windows GetSystemTimes delta tracking
    private ulong _prevWinIdle;
    private ulong _prevWinKernel;
    private ulong _prevWinUser;

    private string _cachedCpuName = "Processador";
    private string _cachedGpuName = "Placa de Vídeo";
    private string _cachedDiskName = "Armazenamento";
    private string _cachedRamInfo = "Memória Física";
    private bool _initialized;

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        if (OperatingSystem.IsLinux())
            InitLinuxStaticInfo();
        else if (OperatingSystem.IsWindows())
            InitWindowsStaticInfo();

        SampleNetwork(out _prevNetRx, out _prevNetTx, out _, out _);
        _prevNetTime = DateTime.UtcNow;
    }

    public CrossHardwareSnapshot CollectSnapshot()
    {
        if (!_initialized) Initialize();

        var snap = new CrossHardwareSnapshot
        {
            Timestamp = DateTime.Now,
            CpuName = _cachedCpuName,
            GpuName = _cachedGpuName,
            DiskName = _cachedDiskName,
            RamHardwareInfo = _cachedRamInfo,
            LogicalThreads = Environment.ProcessorCount,
            PhysicalCores = Math.Max(1, Environment.ProcessorCount / 2)
        };

        if (OperatingSystem.IsLinux())
        {
            CollectLinuxCpuAndMem(snap);
            CollectLinuxHwmon(snap);
            CollectLinuxGpu(snap);
            CollectLinuxDisk(snap);
        }
        else if (OperatingSystem.IsWindows())
        {
            CollectWindowsCpuAndMem(snap);
            CollectNvidiaSmiFallback(snap);
        }

        UpdateNetwork(snap);
        return snap;
    }

    public List<CrossFanChannel> DiscoverFans()
    {
        var fans = new List<CrossFanChannel>();

        if (OperatingSystem.IsLinux() && Directory.Exists("/sys/class/hwmon"))
        {
            foreach (string hwmonDir in Directory.GetDirectories("/sys/class/hwmon"))
            {
                string hwName = TryReadFile(Path.Combine(hwmonDir, "name")) ?? Path.GetFileName(hwmonDir);
                string category = hwName.Contains("amdgpu", StringComparison.OrdinalIgnoreCase) ||
                                  hwName.Contains("nouveau", StringComparison.OrdinalIgnoreCase)
                    ? "GPU" : "Placa-mãe";

                var pwmFiles = Directory.GetFiles(hwmonDir, "pwm?")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                var fanInputFiles = Directory.GetFiles(hwmonDir, "fan*_input")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                var usedRpm = new HashSet<string>();

                foreach (string pwm in pwmFiles)
                {
                    string num = Path.GetFileName(pwm)["pwm".Length..];
                    string rpmPath = Path.Combine(hwmonDir, $"fan{num}_input");
                    if (File.Exists(rpmPath)) usedRpm.Add(rpmPath);
                    string enablePath = Path.Combine(hwmonDir, $"pwm{num}_enable");
                    string label = TryReadFile(Path.Combine(hwmonDir, $"fan{num}_label")) ?? $"Fan #{num} ({hwName})";

                    double? rawPwm = TryReadDouble(pwm);
                    double? rpm = File.Exists(rpmPath) ? TryReadDouble(rpmPath) : null;

                    fans.Add(new CrossFanChannel
                    {
                        Id = pwm,
                        Name = label,
                        Hardware = hwName,
                        Category = category,
                        PwmPath = pwm,
                        PwmEnablePath = File.Exists(enablePath) ? enablePath : null,
                        RpmPath = File.Exists(rpmPath) ? rpmPath : null,
                        IsControllable = true,
                        Rpm = rpm,
                        Percent = rawPwm.HasValue ? Math.Round(rawPwm.Value / 255.0 * 100.0) : null,
                        ManualPercent = rawPwm.HasValue ? Math.Round(rawPwm.Value / 255.0 * 100.0) : 50
                    });
                }

                foreach (string rpmFile in fanInputFiles)
                {
                    if (usedRpm.Contains(rpmFile)) continue;
                    string baseName = Path.GetFileName(rpmFile).Replace("_input", "");
                    string label = TryReadFile(Path.Combine(hwmonDir, $"{baseName}_label")) ?? $"{baseName.ToUpperInvariant()} ({hwName})";
                    fans.Add(new CrossFanChannel
                    {
                        Id = rpmFile,
                        Name = label,
                        Hardware = hwName,
                        Category = category,
                        RpmPath = rpmFile,
                        IsControllable = false,
                        Rpm = TryReadDouble(rpmFile)
                    });
                }
            }
        }

        // Check nvidia-smi GPU fan (works on both Linux and Windows!)
        var nv = TryQueryNvidiaSmi();
        if (nv.HasValue)
        {
            fans.Add(new CrossFanChannel
            {
                Id = "nvidia-smi-gpu-fan-0",
                Name = "GPU Fan (NVIDIA)",
                Hardware = nv.Value.Name,
                Category = "GPU",
                IsControllable = false,
                Percent = nv.Value.FanPct
            });
        }

        return fans;
    }

    public (bool Ok, string? Error) ApplyFanControl(CrossFanChannel ch)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(ch.PwmPath))
            return (false, "Controle PWM direto requer Linux hwmon com permissão root (sudo) ou Windows PerfMonitor WPF.");

        try
        {
            if (ch.Mode == CrossFanMode.Auto)
            {
                if (!string.IsNullOrEmpty(ch.PwmEnablePath))
                    File.WriteAllText(ch.PwmEnablePath, "2"); // 2 = Automatic BIOS/kernel fan control
            }
            else
            {
                if (!string.IsNullOrEmpty(ch.PwmEnablePath))
                    File.WriteAllText(ch.PwmEnablePath, "1"); // 1 = Manual PWM control
                int raw = (int)Math.Round(Math.Clamp(ch.ManualPercent, 0, 100) / 100.0 * 255.0);
                File.WriteAllText(ch.PwmPath, raw.ToString(CultureInfo.InvariantCulture));
            }
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Sem permissão para alterar {ch.Name} (execute como root/sudo no Linux): {ex.Message}");
        }
    }

    public void UpdateFanReadings(IEnumerable<CrossFanChannel> fans, CrossHardwareSnapshot snap)
    {
        foreach (var f in fans)
        {
            if (f.Id == "nvidia-smi-gpu-fan-0")
            {
                f.Percent = snap.GpuFanPercent;
                continue;
            }
            if (!string.IsNullOrEmpty(f.RpmPath))
                f.Rpm = TryReadDouble(f.RpmPath);
            if (!string.IsNullOrEmpty(f.PwmPath))
            {
                var raw = TryReadDouble(f.PwmPath);
                if (raw.HasValue) f.Percent = Math.Round(raw.Value / 255.0 * 100.0);
            }
        }
    }

    public List<(string Id, string Hardware, string Group, string Name, double Value, string Unit, string Format)> ReadAllSensors(CrossHardwareSnapshot snap)
    {
        var list = new List<(string, string, string, string, double, string, string)>();

        if (OperatingSystem.IsLinux() && Directory.Exists("/sys/class/hwmon"))
        {
            foreach (string dir in Directory.GetDirectories("/sys/class/hwmon"))
            {
                string hw = TryReadFile(Path.Combine(dir, "name")) ?? Path.GetFileName(dir);
                foreach (string f in Directory.GetFiles(dir, "*_input"))
                {
                    string file = Path.GetFileName(f);
                    string prefix = file[..^"_input".Length];
                    string label = TryReadFile(Path.Combine(dir, $"{prefix}_label")) ?? prefix;
                    double? raw = TryReadDouble(f);
                    if (!raw.HasValue) continue;

                    if (prefix.StartsWith("temp"))
                        list.Add((f, hw, "Temperaturas", label, raw.Value / 1000.0, "°C", "F1"));
                    else if (prefix.StartsWith("in"))
                        list.Add((f, hw, "Voltagens", label, raw.Value / 1000.0, "V", "F3"));
                    else if (prefix.StartsWith("fan"))
                        list.Add((f, hw, "Ventoinhas", label, raw.Value, "RPM", "N0"));
                    else if (prefix.StartsWith("power"))
                        list.Add((f, hw, "Energia", label, raw.Value / 1_000_000.0, "W", "F1"));
                }
            }
        }

        // Always include core cross-platform telemetry sensors
        list.Add(("cpu/load", snap.CpuName, "Uso / Carga", "CPU Total", snap.CpuUsagePercent, "%", "F1"));
        if (snap.CpuTempC.HasValue)
            list.Add(("cpu/temp", snap.CpuName, "Temperaturas", "CPU Package", snap.CpuTempC.Value, "°C", "F1"));
        if (snap.CpuClockMhz.HasValue)
            list.Add(("cpu/clock", snap.CpuName, "Clocks", "CPU Core Clock", snap.CpuClockMhz.Value, "MHz", "F0"));

        list.Add(("gpu/load", snap.GpuName, "Uso / Carga", "GPU Core", snap.GpuUsagePercent, "%", "F1"));
        if (snap.GpuTempC.HasValue)
            list.Add(("gpu/temp", snap.GpuName, "Temperaturas", "GPU Core", snap.GpuTempC.Value, "°C", "F1"));
        if (snap.GpuCoreClockMhz.HasValue)
            list.Add(("gpu/clk", snap.GpuName, "Clocks", "GPU Core Clock", snap.GpuCoreClockMhz.Value, "MHz", "F0"));
        if (snap.GpuPowerWatts.HasValue)
            list.Add(("gpu/pwr", snap.GpuName, "Energia", "GPU Power", snap.GpuPowerWatts.Value, "W", "F1"));

        list.Add(("ram/load", "Memória RAM", "Uso / Carga", "RAM Utilizada", snap.RamUsagePercent, "%", "F1"));
        list.Add(("ram/used", "Memória RAM", "Dados", "RAM Usada", snap.RamUsedGb, "GB", "F2"));

        return list;
    }

    public List<CrossSpecEntry> CollectHardwareSpecs()
    {
        var specs = new List<CrossSpecEntry>();
        specs.Add(new CrossSpecEntry { Category = "CPU", Name = _cachedCpuName, Detail = $"{Environment.ProcessorCount} threads • ISA: {DetectInstructions()}" });

        if (OperatingSystem.IsLinux())
        {
            string boardMfg = TryReadFile("/sys/devices/virtual/dmi/id/board_vendor") ?? "N/D";
            string boardName = TryReadFile("/sys/devices/virtual/dmi/id/board_name") ?? "N/D";
            string biosVer = TryReadFile("/sys/devices/virtual/dmi/id/bios_version") ?? "N/D";
            string biosDate = TryReadFile("/sys/devices/virtual/dmi/id/bios_date") ?? "N/D";
            specs.Add(new CrossSpecEntry { Category = "Placa-mãe", Name = $"{boardMfg} {boardName}".Trim(), Detail = $"BIOS: {biosVer} ({biosDate})" });

            if (Directory.Exists("/sys/block"))
            {
                foreach (string dev in Directory.GetDirectories("/sys/block"))
                {
                    string devName = Path.GetFileName(dev);
                    if (devName.StartsWith("loop") || devName.StartsWith("ram")) continue;
                    string? model = TryReadFile(Path.Combine(dev, "device/model"));
                    double? sectors = TryReadDouble(Path.Combine(dev, "size"));
                    if (!string.IsNullOrWhiteSpace(model) || (sectors.HasValue && sectors.Value > 0))
                    {
                        double gb = (sectors ?? 0) * 512.0 / 1_000_000_000.0;
                        specs.Add(new CrossSpecEntry { Category = "Armazenamento", Name = model ?? devName, Detail = $"{gb:F0} GB (/dev/{devName})" });
                    }
                }
            }
        }
        else
        {
            specs.Add(new CrossSpecEntry { Category = "Sistema", Name = RuntimeInformation.OSDescription, Detail = $"{RuntimeInformation.OSArchitecture} • {Environment.MachineName}" });
        }

        specs.Add(new CrossSpecEntry { Category = "GPU", Name = _cachedGpuName, Detail = "Acelerador Gráfico Detectado" });
        specs.Add(new CrossSpecEntry { Category = "Memória RAM", Name = _cachedRamInfo, Detail = "Memória do Sistema" });
        specs.Add(new CrossSpecEntry { Category = "Sistema Operacional", Name = RuntimeInformation.OSDescription, Detail = $"Host: {Environment.MachineName} • .NET {Environment.Version}" });
        return specs;
    }

    public static string DetectInstructions()
    {
        var list = new List<string>();
        if (Sse.IsSupported) list.Add("SSE");
        if (Sse2.IsSupported) list.Add("SSE2");
        if (Sse42.IsSupported) list.Add("SSE4.2");
        if (Aes.IsSupported) list.Add("AES-NI");
        if (Avx.IsSupported) list.Add("AVX");
        if (Avx2.IsSupported) list.Add("AVX2");
        if (Fma.IsSupported) list.Add("FMA3");
        if (Avx512F.IsSupported) list.Add("AVX-512F");
        return list.Count > 0 ? string.Join(", ", list) : RuntimeInformation.ProcessArchitecture.ToString();
    }

    // --- Linux Readers ---
    private void InitLinuxStaticInfo()
    {
        try
        {
            if (File.Exists("/proc/cpuinfo"))
            {
                foreach (string line in File.ReadLines("/proc/cpuinfo"))
                {
                    if (line.StartsWith("model name", StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = line.IndexOf(':');
                        if (idx > 0) { _cachedCpuName = line[(idx + 1)..].Trim(); break; }
                    }
                }
            }
        }
        catch { }

        var nv = TryQueryNvidiaSmi();
        if (nv.HasValue) _cachedGpuName = nv.Value.Name;
        else
        {
            string? lspci = TryRunCommand("lspci", "");
            if (!string.IsNullOrWhiteSpace(lspci))
            {
                foreach (string line in lspci.Split('\n'))
                {
                    if (line.Contains("VGA compatible controller", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("3D controller", StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = line.IndexOf(": ");
                        if (idx > 0) { _cachedGpuName = line[(idx + 2)..].Trim(); break; }
                    }
                }
            }
        }

        if (Directory.Exists("/sys/block"))
        {
            foreach (string dev in Directory.GetDirectories("/sys/block"))
            {
                string? model = TryReadFile(Path.Combine(dev, "device/model"));
                if (!string.IsNullOrWhiteSpace(model)) { _cachedDiskName = model; break; }
            }
        }
    }

    private void CollectLinuxCpuAndMem(CrossHardwareSnapshot snap)
    {
        try
        {
            string? firstLine = File.ReadLines("/proc/stat").FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(firstLine) && firstLine.StartsWith("cpu "))
            {
                var parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                long user = long.Parse(parts[1]);
                long nice = long.Parse(parts[2]);
                long sys = long.Parse(parts[3]);
                long idle = long.Parse(parts[4]);
                long iowait = parts.Length > 5 ? long.Parse(parts[5]) : 0;
                long irq = parts.Length > 6 ? long.Parse(parts[6]) : 0;
                long softirq = parts.Length > 7 ? long.Parse(parts[7]) : 0;

                long totalIdle = idle + iowait;
                long total = user + nice + sys + totalIdle + irq + softirq;

                if (_prevCpuTotal > 0)
                {
                    long deltaTotal = total - _prevCpuTotal;
                    long deltaIdle = totalIdle - _prevCpuIdle;
                    if (deltaTotal > 0)
                        snap.CpuUsagePercent = Math.Clamp((1.0 - (double)deltaIdle / deltaTotal) * 100.0, 0, 100);
                }
                _prevCpuTotal = total;
                _prevCpuIdle = totalIdle;
            }
        }
        catch { }

        try
        {
            var clocks = new List<double>();
            foreach (string line in File.ReadLines("/proc/cpuinfo"))
            {
                if (line.StartsWith("cpu MHz", StringComparison.OrdinalIgnoreCase))
                {
                    int idx = line.IndexOf(':');
                    if (idx > 0 && double.TryParse(line[(idx + 1)..].Trim(), CultureInfo.InvariantCulture, out double mhz))
                        clocks.Add(mhz);
                }
            }
            if (clocks.Count > 0) snap.CpuClockMhz = clocks.Average();
        }
        catch { }

        try
        {
            long totalKb = 0, availKb = 0;
            foreach (string line in File.ReadLines("/proc/meminfo"))
            {
                if (line.StartsWith("MemTotal:")) totalKb = ParseLeadingLong(line);
                else if (line.StartsWith("MemAvailable:")) availKb = ParseLeadingLong(line);
            }
            if (totalKb > 0)
            {
                snap.RamTotalGb = totalKb / (1024.0 * 1024.0);
                snap.RamUsedGb = Math.Max(0, totalKb - availKb) / (1024.0 * 1024.0);
                snap.RamUsagePercent = Math.Clamp((snap.RamUsedGb / snap.RamTotalGb) * 100.0, 0, 100);
                _cachedRamInfo = $"{snap.RamTotalGb:F1} GB RAM";
            }
        }
        catch { }
    }

    private void CollectLinuxHwmon(CrossHardwareSnapshot snap)
    {
        if (!Directory.Exists("/sys/class/hwmon")) return;
        foreach (string dir in Directory.GetDirectories("/sys/class/hwmon"))
        {
            string hw = (TryReadFile(Path.Combine(dir, "name")) ?? "").ToLowerInvariant();
            foreach (string tf in Directory.GetFiles(dir, "temp*_input"))
            {
                double? milli = TryReadDouble(tf);
                if (!milli.HasValue) continue;
                double c = milli.Value / 1000.0;
                if (c < 5 || c > 130) continue;

                if (hw.Contains("coretemp") || hw.Contains("k10temp") || hw.Contains("zenpower"))
                    snap.CpuTempC = snap.CpuTempC.HasValue ? Math.Max(snap.CpuTempC.Value, c) : c;
                else if (hw.Contains("amdgpu") || hw.Contains("nouveau"))
                    snap.GpuTempC ??= c;
                else if (hw.Contains("nvme") || hw.Contains("drivetemp"))
                    snap.DiskTempC = snap.DiskTempC.HasValue ? Math.Max(snap.DiskTempC.Value, c) : c;
            }
        }
    }

    private void CollectLinuxGpu(CrossHardwareSnapshot snap)
    {
        CollectNvidiaSmiFallback(snap);
        if (snap.GpuUsagePercent > 0 || snap.GpuTempC.HasValue) return;

        // AMD/Intel DRM sysfs fallback
        try
        {
            if (Directory.Exists("/sys/class/drm"))
            {
                foreach (string card in Directory.GetDirectories("/sys/class/drm", "card?"))
                {
                    double? busy = TryReadDouble(Path.Combine(card, "device/gpu_busy_percent"));
                    if (busy.HasValue) snap.GpuUsagePercent = Math.Clamp(busy.Value, 0, 100);
                    double? vramUsed = TryReadDouble(Path.Combine(card, "device/mem_info_vram_used"));
                    double? vramTotal = TryReadDouble(Path.Combine(card, "device/mem_info_vram_total"));
                    if (vramUsed.HasValue) snap.GpuVramUsedMb = vramUsed.Value / (1024.0 * 1024.0);
                    if (vramTotal.HasValue) snap.GpuVramTotalMb = vramTotal.Value / (1024.0 * 1024.0);
                }
            }
        }
        catch { }
    }

    private void CollectLinuxDisk(CrossHardwareSnapshot snap)
    {
        try
        {
            long readSectors = 0, writeSectors = 0;
            foreach (string line in File.ReadLines("/proc/diskstats"))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 14) continue;
                string dev = p[2];
                if ((dev.StartsWith("sd") && dev.Length == 3) || (dev.StartsWith("nvme") && !dev.Contains('p')))
                {
                    readSectors += long.Parse(p[5]);
                    writeSectors += long.Parse(p[9]);
                }
            }
            var now = DateTime.UtcNow;
            double sec = (now - _prevDiskTime).TotalSeconds;
            if (sec > 0.1 && _prevDiskTime != DateTime.MinValue)
            {
                snap.DiskReadKbSec = Math.Max(0, (readSectors - _prevDiskReadSectors) * 0.5 / sec);
                snap.DiskWriteKbSec = Math.Max(0, (writeSectors - _prevDiskWriteSectors) * 0.5 / sec);
                snap.DiskUsagePercent = Math.Clamp((snap.DiskTotalKbSec / 51200.0) * 100.0, 0, 100);
            }
            _prevDiskReadSectors = readSectors;
            _prevDiskWriteSectors = writeSectors;
            _prevDiskTime = now;
        }
        catch { }
    }

    // --- Windows Cross-Platform Readers ---
    private void InitWindowsStaticInfo()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            string? cpu = Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                "ProcessorNameString", null)?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(cpu)) _cachedCpuName = cpu;
        }
        catch { }

        var nv = TryQueryNvidiaSmi();
        if (nv.HasValue) _cachedGpuName = nv.Value.Name;
    }

    private void CollectWindowsCpuAndMem(CrossHardwareSnapshot snap)
    {
        if (GetSystemTimes(out ulong idle, out ulong kernel, out ulong user))
        {
            if (_prevWinKernel > 0)
            {
                ulong dIdle = idle - _prevWinIdle;
                ulong dKernel = kernel - _prevWinKernel;
                ulong dUser = user - _prevWinUser;
                ulong total = dKernel + dUser;
                if (total > 0)
                    snap.CpuUsagePercent = Math.Clamp((1.0 - (double)dIdle / total) * 100.0, 0, 100);
            }
            _prevWinIdle = idle; _prevWinKernel = kernel; _prevWinUser = user;
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
        {
            snap.RamTotalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            snap.RamUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
            snap.RamUsagePercent = Math.Clamp((snap.RamUsedGb / snap.RamTotalGb) * 100.0, 0, 100);
            _cachedRamInfo = $"{snap.RamTotalGb:F1} GB RAM";
        }
    }

    private void CollectNvidiaSmiFallback(CrossHardwareSnapshot snap)
    {
        var nv = TryQueryNvidiaSmi();
        if (!nv.HasValue) return;
        snap.GpuName = nv.Value.Name;
        snap.GpuUsagePercent = nv.Value.UtilPct;
        snap.GpuTempC = nv.Value.TempC;
        snap.GpuVramUsedMb = nv.Value.MemUsedMb;
        snap.GpuVramTotalMb = nv.Value.MemTotalMb;
        snap.GpuCoreClockMhz = nv.Value.CoreClockMhz;
        snap.GpuMemClockMhz = nv.Value.MemClockMhz;
        snap.GpuFanPercent = nv.Value.FanPct;
        snap.GpuPowerWatts = nv.Value.PowerW;
    }

    private static (string Name, double UtilPct, double? TempC, double? MemUsedMb, double? MemTotalMb, double? CoreClockMhz, double? MemClockMhz, double? FanPct, double? PowerW)? TryQueryNvidiaSmi()
    {
        string? output = TryRunCommand("nvidia-smi",
            "--query-gpu=name,utilization.gpu,temperature.gpu,memory.used,memory.total,clocks.gr,clocks.mem,fan.speed,power.draw --format=csv,noheader,nounits");
        if (string.IsNullOrWhiteSpace(output)) return null;

        var parts = output.Split('\n')[0].Split(',');
        if (parts.Length < 9) return null;

        return (
            parts[0].Trim(),
            ParseOptDouble(parts[1]) ?? 0,
            ParseOptDouble(parts[2]),
            ParseOptDouble(parts[3]),
            ParseOptDouble(parts[4]),
            ParseOptDouble(parts[5]),
            ParseOptDouble(parts[6]),
            ParseOptDouble(parts[7]),
            ParseOptDouble(parts[8])
        );
    }

    private void UpdateNetwork(CrossHardwareSnapshot snap)
    {
        var now = DateTime.UtcNow;
        SampleNetwork(out long rx, out long tx, out long speed, out string name);
        snap.NetAdapterName = name;
        double sec = (now - _prevNetTime).TotalSeconds;
        if (sec > 0.1 && _prevNetTime != DateTime.MinValue)
        {
            snap.NetDownKbSec = Math.Max(0, rx - _prevNetRx) / sec / 1024.0;
            snap.NetUpKbSec = Math.Max(0, tx - _prevNetTx) / sec / 1024.0;
            double bits = ((Math.Max(0, rx - _prevNetRx) + Math.Max(0, tx - _prevNetTx)) * 8.0) / sec;
            snap.NetUsagePercent = Math.Clamp((bits / (speed > 0 ? speed : 100_000_000.0)) * 100.0, 0, 100);
        }
        _prevNetRx = rx; _prevNetTx = tx; _prevNetTime = now;
    }

    private static void SampleNetwork(out long rx, out long tx, out long maxSpeed, out string primary)
    {
        rx = 0; tx = 0; maxSpeed = 0; primary = "Rede";
        try
        {
            long top = -1;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var st = nic.GetIPStatistics();
                rx += st.BytesReceived;
                tx += st.BytesSent;
                if (st.BytesReceived + st.BytesSent > top)
                {
                    top = st.BytesReceived + st.BytesSent;
                    primary = nic.Name;
                    if (nic.Speed > 0) maxSpeed = nic.Speed;
                }
            }
        }
        catch { }
    }

    private static string? TryRunCommand(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p is null) return null;
            string outStr = p.StandardOutput.ReadToEnd();
            p.WaitForExit(1500);
            return p.ExitCode == 0 ? outStr.Trim() : null;
        }
        catch { return null; }
    }

    private static string? TryReadFile(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch { return null; }
    }

    private static double? TryReadDouble(string path)
    {
        string? s = TryReadFile(path);
        return double.TryParse(s, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    private static double? ParseOptDouble(string s) =>
        double.TryParse(s.Trim(), CultureInfo.InvariantCulture, out double v) ? v : null;

    private static long ParseLeadingLong(string line)
    {
        var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return p.Length >= 2 && long.TryParse(p[1], out long v) ? v : 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength; public uint dwMemoryLoad;
        public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile;
        public ulong ullTotalVirtual; public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}
