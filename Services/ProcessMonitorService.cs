using System.Diagnostics;
using System.Text.RegularExpressions;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public sealed partial class ProcessMonitorService
{
    private sealed record CpuSample(TimeSpan TotalProcessorTime, DateTime TimestampUtc);
    private sealed record IoSample(ulong TotalBytes, DateTime TimestampUtc);

    private readonly Dictionary<int, CpuSample> _previousCpuSamples = [];
    private readonly Dictionary<int, IoSample> _previousIoSamples = [];
    private Dictionary<string, CounterSample> _previousGpuSamples = [];
    private bool _gpuCategoryAvailable = true;
    private readonly double _totalMemoryMb;

    public double LastTotalGpuUsagePercent { get; private set; }

    public ProcessMonitorService()
    {
        var (_, totalGb, _) = NativeMethods.GetMemoryInfo();
        _totalMemoryMb = Math.Max(1.0, totalGb * 1024.0);
    }

    public List<ProcessUsageInfo> CollectProcesses(
        ComponentFilter filter,
        string? searchQuery,
        bool groupByName)
    {
        var nowUtc = DateTime.UtcNow;
        var gpuByPid = CollectGpuUsageByPid();
        LastTotalGpuUsagePercent = Math.Clamp(gpuByPid.Values.Sum(), 0, 100);

        var activePids = new HashSet<int>();
        var rawItems = new List<ProcessUsageInfo>(256);

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return rawItems;
        }

        foreach (var proc in processes)
        {
            try
            {
                int pid = proc.Id;
                if (pid <= 0) continue; // Skip System Idle Process

                activePids.Add(pid);

                string name = proc.ProcessName;
                string displayName = name;
                try
                {
                    if (!string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                    {
                        // Keep concise readable display
                        string title = proc.MainWindowTitle.Trim();
                        if (title.Length > 42)
                            title = title[..39] + "...";
                        displayName = $"{name}  ({title})";
                    }
                }
                catch { }

                // Memory
                double memMb = proc.WorkingSet64 / (1024.0 * 1024.0);
                double memPct = Math.Clamp((memMb / _totalMemoryMb) * 100.0, 0, 100);

                // CPU %
                double cpuPct = 0;
                try
                {
                    var totalCpu = proc.TotalProcessorTime;
                    if (_previousCpuSamples.TryGetValue(pid, out var prevCpu))
                    {
                        double elapsedMs = (nowUtc - prevCpu.TimestampUtc).TotalMilliseconds;
                        if (elapsedMs > 50)
                        {
                            double cpuUsedMs = (totalCpu - prevCpu.TotalProcessorTime).TotalMilliseconds;
                            cpuPct = Math.Clamp((cpuUsedMs / (elapsedMs * Environment.ProcessorCount)) * 100.0, 0, 100);
                        }
                    }
                    _previousCpuSamples[pid] = new CpuSample(totalCpu, nowUtc);
                }
                catch { }

                // Disk I/O KB/s via GetProcessIoCounters
                double diskKbPerSec = 0;
                var ioBytes = NativeMethods.TryGetProcessIoBytes(pid);
                if (ioBytes.HasValue)
                {
                    if (_previousIoSamples.TryGetValue(pid, out var prevIo))
                    {
                        double elapsedSec = (nowUtc - prevIo.TimestampUtc).TotalSeconds;
                        if (elapsedSec > 0.05 && ioBytes.Value >= prevIo.TotalBytes)
                        {
                            diskKbPerSec = ((ioBytes.Value - prevIo.TotalBytes) / elapsedSec) / 1024.0;
                        }
                    }
                    _previousIoSamples[pid] = new IoSample(ioBytes.Value, nowUtc);
                }

                // GPU %
                gpuByPid.TryGetValue(pid, out double gpuPct);

                rawItems.Add(new ProcessUsageInfo
                {
                    Pid = pid,
                    GroupedPids = [pid],
                    Name = name,
                    DisplayName = displayName,
                    InstanceCount = 1,
                    CpuPercent = cpuPct,
                    MemoryMb = memMb,
                    MemoryPercent = memPct,
                    DiskKbPerSec = diskKbPerSec,
                    GpuPercent = Math.Clamp(gpuPct, 0, 100)
                });
            }
            catch
            {
                // Process exited or access denied
            }
            finally
            {
                proc.Dispose();
            }
        }

        // Cleanup exited PIDs from sample caches
        CleanupStaleSamples(_previousCpuSamples, activePids);
        CleanupStaleSamples(_previousIoSamples, activePids);

        // Optional grouping by process name
        List<ProcessUsageInfo> result = groupByName
            ? GroupProcessesByName(rawItems)
            : rawItems;

        // Filter by search query
        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            string query = searchQuery.Trim();
            result = result
                .Where(p =>
                    p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        // Rank/Sort according to selected component
        result = filter switch
        {
            ComponentFilter.Cpu => result
                .OrderByDescending(p => p.CpuPercent)
                .ThenByDescending(p => p.MemoryMb)
                .ToList(),
            ComponentFilter.Memory => result
                .OrderByDescending(p => p.MemoryMb)
                .ThenByDescending(p => p.CpuPercent)
                .ToList(),
            ComponentFilter.Disk => result
                .OrderByDescending(p => p.DiskKbPerSec)
                .ThenByDescending(p => p.CpuPercent)
                .ToList(),
            ComponentFilter.Gpu => result
                .OrderByDescending(p => p.GpuPercent)
                .ThenByDescending(p => p.CpuPercent)
                .ToList(),
            ComponentFilter.Name => result
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => result
        };

        // Compute normalized RankBarPercent (0..100) for visual ranking indicator
        double maxDisk = filter == ComponentFilter.Disk
            ? Math.Max(100.0, result.Count > 0 ? result[0].DiskKbPerSec : 100.0)
            : 100.0;
        double maxMem = filter == ComponentFilter.Memory
            ? Math.Max(1.0, result.Count > 0 ? result[0].MemoryMb : 1.0)
            : 100.0;

        string barColor = filter switch
        {
            ComponentFilter.Cpu => "#4CC2FF",
            ComponentFilter.Memory => "#B469F5",
            ComponentFilter.Disk => "#6CCB5F",
            ComponentFilter.Gpu => "#00B7C3",
            _ => "#4CC2FF"
        };

        foreach (var item in result)
        {
            item.RankBarColor = barColor;
            item.RankBarPercent = filter switch
            {
                ComponentFilter.Cpu => Math.Clamp(item.CpuPercent, 0, 100),
                ComponentFilter.Memory => Math.Clamp((item.MemoryMb / maxMem) * 100.0, 0, 100),
                ComponentFilter.Disk => Math.Clamp((item.DiskKbPerSec / maxDisk) * 100.0, 0, 100),
                ComponentFilter.Gpu => Math.Clamp(item.GpuPercent, 0, 100),
                _ => Math.Clamp(item.CpuPercent, 0, 100)
            };
        }

        return result;
    }

    private static List<ProcessUsageInfo> GroupProcessesByName(List<ProcessUsageInfo> items)
    {
        return items
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                int count = g.Count();
                if (count == 1)
                    return first;

                // Prefer a friendly display name from an instance that has a window title
                string display = g.FirstOrDefault(x => x.DisplayName.Contains('('))?.DisplayName ?? first.Name;

                return new ProcessUsageInfo
                {
                    Pid = first.Pid,
                    GroupedPids = g.Select(x => x.Pid).ToArray(),
                    Name = first.Name,
                    DisplayName = display,
                    InstanceCount = count,
                    CpuPercent = Math.Clamp(g.Sum(x => x.CpuPercent), 0, 100),
                    MemoryMb = g.Sum(x => x.MemoryMb),
                    MemoryPercent = Math.Clamp(g.Sum(x => x.MemoryPercent), 0, 100),
                    DiskKbPerSec = g.Sum(x => x.DiskKbPerSec),
                    GpuPercent = Math.Clamp(g.Sum(x => x.GpuPercent), 0, 100)
                };
            })
            .ToList();
    }

    private Dictionary<int, double> CollectGpuUsageByPid()
    {
        var result = new Dictionary<int, double>();
        if (!_gpuCategoryAvailable)
            return result;

        try
        {
            var category = new PerformanceCounterCategory("GPU Engine");
            var data = category.ReadCategory();
            if (!data.Contains("Utilization Percentage"))
                return result;

            var instances = data["Utilization Percentage"];
            if (instances is null)
                return result;

            var currentSamples = new Dictionary<string, CounterSample>(instances.Count);
            foreach (InstanceData instance in instances.Values)
            {
                string name = instance.InstanceName;
                var curr = instance.Sample;
                currentSamples[name] = curr;

                if (_previousGpuSamples.TryGetValue(name, out var prev))
                {
                    float val = CounterSample.Calculate(prev, curr);
                    if (val > 0.01f)
                    {
                        var match = PidRegex().Match(name);
                        if (match.Success && int.TryParse(match.Groups[1].Value, out int pid))
                        {
                            result[pid] = result.TryGetValue(pid, out double existing)
                                ? existing + val
                                : val;
                        }
                    }
                }
            }

            _previousGpuSamples = currentSamples;
        }
        catch
        {
            // GPU Engine performance counter unavailable on this system
            _gpuCategoryAvailable = false;
        }

        return result;
    }

    private static void CleanupStaleSamples<T>(Dictionary<int, T> dict, HashSet<int> activePids)
    {
        var toRemove = dict.Keys.Where(pid => !activePids.Contains(pid)).ToList();
        foreach (int pid in toRemove)
            dict.Remove(pid);
    }

    public static (bool Success, string Message) TryKillProcess(ProcessUsageInfo info)
    {
        int killed = 0;
        string? lastError = null;
        var pids = info.GroupedPids.Length > 0 ? info.GroupedPids : [info.Pid];

        foreach (int pid in pids)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                proc.Kill(entireProcessTree: false);
                killed++;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
        }

        if (killed > 0)
            return (true, $"{info.Name}: {killed} processo(s) finalizado(s).");

        return (false, $"Não foi possível finalizar {info.Name}: {lastError ?? "Acesso negado"}");
    }

    public static string? TryGetExecutablePath(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    [GeneratedRegex(@"pid_(\d+)_", RegexOptions.Compiled)]
    private static partial Regex PidRegex();
}
