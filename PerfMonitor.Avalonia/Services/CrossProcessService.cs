using System.Diagnostics;
using PerfMonitor.AvaloniaApp.Models;

namespace PerfMonitor.AvaloniaApp.Services;

public sealed class CrossProcessService
{
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime Time)> _prevCpu = [];
    private readonly Dictionary<int, (long IoBytes, DateTime Time)> _prevIo = [];

    public List<CrossProcessInfo> CollectProcesses(
        CrossRankFilter filter,
        string? search,
        bool groupByName,
        double totalMemoryGb)
    {
        double totalMb = Math.Max(1.0, totalMemoryGb * 1024.0);
        var now = DateTime.UtcNow;
        var active = new HashSet<int>();
        var list = new List<CrossProcessInfo>(200);

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                int pid = p.Id;
                if (pid <= 0) continue;
                active.Add(pid);

                double memMb = p.WorkingSet64 / (1024.0 * 1024.0);
                double cpuPct = 0;
                try
                {
                    var totalCpu = p.TotalProcessorTime;
                    if (_prevCpu.TryGetValue(pid, out var prev))
                    {
                        double ms = (now - prev.Time).TotalMilliseconds;
                        if (ms > 50)
                            cpuPct = Math.Clamp((totalCpu - prev.Cpu).TotalMilliseconds / (ms * Environment.ProcessorCount) * 100.0, 0, 100);
                    }
                    _prevCpu[pid] = (totalCpu, now);
                }
                catch { }

                double diskKb = 0;
                if (OperatingSystem.IsLinux())
                {
                    long? io = TryReadLinuxProcIo(pid);
                    if (io.HasValue)
                    {
                        if (_prevIo.TryGetValue(pid, out var prevIo))
                        {
                            double sec = (now - prevIo.Time).TotalSeconds;
                            if (sec > 0.05 && io.Value >= prevIo.IoBytes)
                                diskKb = (io.Value - prevIo.IoBytes) / sec / 1024.0;
                        }
                        _prevIo[pid] = (io.Value, now);
                    }
                }

                list.Add(new CrossProcessInfo
                {
                    Pid = pid,
                    GroupedPids = [pid],
                    Name = p.ProcessName,
                    InstanceCount = 1,
                    CpuPercent = cpuPct,
                    MemoryMb = memMb,
                    MemoryPercent = Math.Clamp(memMb / totalMb * 100.0, 0, 100),
                    DiskKbSec = diskKb
                });
            }
            catch { }
            finally { p.Dispose(); }
        }

        foreach (int stale in _prevCpu.Keys.Where(k => !active.Contains(k)).ToList()) _prevCpu.Remove(stale);
        foreach (int stale in _prevIo.Keys.Where(k => !active.Contains(k)).ToList()) _prevIo.Remove(stale);

        if (groupByName)
        {
            list = list.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new CrossProcessInfo
                {
                    Pid = g.First().Pid,
                    GroupedPids = g.Select(x => x.Pid).ToArray(),
                    Name = g.First().Name,
                    InstanceCount = g.Count(),
                    CpuPercent = Math.Clamp(g.Sum(x => x.CpuPercent), 0, 100),
                    MemoryMb = g.Sum(x => x.MemoryMb),
                    MemoryPercent = Math.Clamp(g.Sum(x => x.MemoryPercent), 0, 100),
                    DiskKbSec = g.Sum(x => x.DiskKbSec)
                }).ToList();
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string q = search.Trim();
            list = list.Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Pid.ToString().Contains(q)).ToList();
        }

        return filter switch
        {
            CrossRankFilter.Memory => list.OrderByDescending(x => x.MemoryMb).ThenByDescending(x => x.CpuPercent).ToList(),
            CrossRankFilter.Disk => list.OrderByDescending(x => x.DiskKbSec).ThenByDescending(x => x.CpuPercent).ToList(),
            CrossRankFilter.Name => list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => list.OrderByDescending(x => x.CpuPercent).ThenByDescending(x => x.MemoryMb).ToList()
        };
    }

    public static (bool Ok, string Message) TryKill(CrossProcessInfo info)
    {
        int killed = 0;
        string? err = null;
        foreach (int pid in info.GroupedPids.Length > 0 ? info.GroupedPids : [info.Pid])
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill();
                killed++;
            }
            catch (Exception ex) { err = ex.Message; }
        }
        return killed > 0 ? (true, $"{info.Name}: {killed} processo(s) finalizado(s).") : (false, $"Erro ao finalizar {info.Name}: {err}");
    }

    private static long? TryReadLinuxProcIo(int pid)
    {
        try
        {
            string path = $"/proc/{pid}/io";
            if (!File.Exists(path)) return null;
            long r = 0, w = 0;
            foreach (string line in File.ReadLines(path))
            {
                if (line.StartsWith("read_bytes:") && long.TryParse(line[11..].Trim(), out long rv)) r = rv;
                else if (line.StartsWith("write_bytes:") && long.TryParse(line[12..].Trim(), out long wv)) w = wv;
            }
            return r + w;
        }
        catch { return null; }
    }
}
