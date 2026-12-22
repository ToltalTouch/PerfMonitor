using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public sealed class SystemCleanerService
{
    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "svchost", "dwm", "explorer", "fontdrvhost", "sihost", "taskhostw",
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "RuntimeBroker",
        "TextInputHost", "ctfmon", "SecurityHealthService", "MsMpEng", "NisSrv",
        "audiodg", "spoolsv", "WmiPrvSE", "conhost", "cmd", "powershell", "pwsh",
        "PerfMonitor", "devenv", "Code", "Antigravity"
    };

    public static List<CleanerTaskItem> CreateDefaultTasks() =>
    [
        new CleanerTaskItem
        {
            Id = "user_temp",
            Name = "TEMP do Usuário (%TEMP%)",
            Description = "Arquivos e pastas temporárias criadas pelos programas do usuário.",
            Category = "Temporários",
            CategoryAccentHex = "#0284C7",
            RequiresAdmin = false,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "win_temp",
            Name = "TEMP do Windows (C:\\Windows\\Temp)",
            Description = "Temporários do sistema operacional e instaladores.",
            Category = "Temporários",
            CategoryAccentHex = "#0284C7",
            RequiresAdmin = true,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "browsers_cache",
            Name = "Cache de Navegadores",
            Description = "Chrome, Edge, Brave, Opera, Vivaldi e Firefox (Cache, Code Cache e GPUCache). Mantém logins e favoritos.",
            Category = "Navegadores",
            CategoryAccentHex = "#0D9488",
            RequiresAdmin = false,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "gpu_shader_cache",
            Name = "Cache de Shaders (DirectX / NVIDIA / AMD / Intel)",
            Description = "Shaders compilados antigos da GPU; recriados automaticamente quando necessário.",
            Category = "GPU / Jogos",
            CategoryAccentHex = "#16A34A",
            RequiresAdmin = false,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "thumbnails",
            Name = "Cache de Miniaturas e Ícones",
            Description = "Arquivos thumbcache e iconcache do Windows Explorer.",
            Category = "Sistema",
            CategoryAccentHex = "#7C3AED",
            RequiresAdmin = false,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "prefetch",
            Name = "Windows Prefetch",
            Description = "Arquivos de pré-carregamento em C:\\Windows\\Prefetch.",
            Category = "Sistema",
            CategoryAccentHex = "#7C3AED",
            RequiresAdmin = true,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "windows_update",
            Name = "Cache do Windows Update",
            Description = "Pacotes antigos em SoftwareDistribution\\Download.",
            Category = "Sistema",
            CategoryAccentHex = "#7C3AED",
            RequiresAdmin = true,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "delivery_opt",
            Name = "Otimização de Entrega (Windows)",
            Description = "Cache P2P de atualizações em DeliveryOptimization\\Cache.",
            Category = "Sistema",
            CategoryAccentHex = "#7C3AED",
            RequiresAdmin = true,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "crash_dumps",
            Name = "Relatórios de Erro e Crash Dumps",
            Description = "Arquivos WER, CrashDumps do usuário e Minidumps do sistema.",
            Category = "Sistema",
            CategoryAccentHex = "#7C3AED",
            RequiresAdmin = false,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "recycle_bin",
            Name = "Lixeira do Windows",
            Description = "Esvazia permanentemente os arquivos da Lixeira.",
            Category = "Sistema",
            CategoryAccentHex = "#7C3AED",
            RequiresAdmin = false,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "dns_cache",
            Name = "Cache de DNS",
            Description = "Limpa a tabela local de resolução DNS (equivalente a ipconfig /flushdns).",
            Category = "Rede",
            CategoryAccentHex = "#EA580C",
            RequiresAdmin = false,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "standby_ram",
            Name = "Cache de RAM (Standby Memory)",
            Description = "Libera Standby List, Modified List e Working Sets via NtSetSystemInformation.",
            Category = "Memória",
            CategoryAccentHex = "#9333EA",
            RequiresAdmin = true,
            IsSafeDefault = true,
            IsSelected = true
        },
        new CleanerTaskItem
        {
            Id = "event_logs",
            Name = "Logs de Eventos do Windows",
            Description = "Limpa os registros do Visualizador de Eventos (Event Viewer).",
            Category = "Avançado",
            CategoryAccentHex = "#D97706",
            RequiresAdmin = true,
            IsSafeDefault = false,
            IsSelected = false
        },
        new CleanerTaskItem
        {
            Id = "heavy_processes",
            Name = "Encerrar Processos Pesados (> 512 MB RAM)",
            Description = "Fecha apps com alto consumo de RAM (protege Windows, Explorer e PerfMonitor). Salve seus trabalhos antes!",
            Category = "Avançado",
            CategoryAccentHex = "#DC2626",
            RequiresAdmin = false,
            IsCaution = true,
            IsSafeDefault = false,
            IsSelected = false
        }
    ];

    public void AnalyzeAll(IReadOnlyList<CleanerTaskItem> tasks, CancellationToken ct)
    {
        foreach (var task in tasks)
        {
            ct.ThrowIfCancellationRequested();
            AnalyzeSingle(task, ct);
        }
    }

    private void AnalyzeSingle(CleanerTaskItem task, CancellationToken ct)
    {
        try
        {
            switch (task.Id)
            {
                case "user_temp":
                    SetDirScan(task, [Path.GetTempPath()], ct);
                    break;

                case "win_temp":
                    SetDirScan(task, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")], ct);
                    break;

                case "browsers_cache":
                    SetDirScan(task, GetBrowserCacheDirectories(), ct);
                    break;

                case "gpu_shader_cache":
                    SetDirScan(task, GetGpuShaderCacheDirectories(), ct);
                    break;

                case "thumbnails":
                    SetPatternScan(task,
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer"),
                        ["thumbcache_*.db", "iconcache_*.db"], ct);
                    break;

                case "prefetch":
                    SetDirScan(task, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch")], ct);
                    break;

                case "windows_update":
                    SetDirScan(task, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SoftwareDistribution\Download")], ct);
                    break;

                case "delivery_opt":
                    SetDirScan(task, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")], ct);
                    break;

                case "crash_dumps":
                    SetDirScan(task, GetCrashDumpDirectories(), ct);
                    break;

                case "recycle_bin":
                    var (rbBytes, rbItems) = NativeMethods.QueryRecycleBinStats();
                    task.EstimatedBytes = rbBytes;
                    task.EstimatedItems = (int)Math.Min(int.MaxValue, rbItems);
                    task.StatusText = rbBytes > 0 ? "Pronto para limpar" : "Já limpa";
                    task.StatusAccentHex = rbBytes > 0 ? "#0284C7" : "#16A34A";
                    break;

                case "dns_cache":
                    task.EstimatedBytes = 0;
                    task.EstimatedItems = 0;
                    task.StatusText = "Pronto";
                    task.StatusAccentHex = "#0284C7";
                    break;

                case "standby_ram":
                    var (usedGb, _, _) = NativeMethods.GetMemoryInfo();
                    task.EstimatedBytes = (long)(usedGb * 1024 * 1024 * 1024);
                    task.EstimatedItems = 0;
                    task.StatusText = NativeMethods.IsRunningAsAdministrator() ? "Pronto (Admin)" : "Requer Admin";
                    task.StatusAccentHex = NativeMethods.IsRunningAsAdministrator() ? "#0284C7" : "#D97706";
                    break;

                case "event_logs":
                    int logCount = CountEventLogs();
                    task.EstimatedItems = logCount;
                    task.EstimatedBytes = 0;
                    task.StatusText = NativeMethods.IsRunningAsAdministrator() ? "Pronto (Admin)" : "Requer Admin";
                    task.StatusAccentHex = NativeMethods.IsRunningAsAdministrator() ? "#0284C7" : "#D97706";
                    break;

                case "heavy_processes":
                    var heavy = FindHeavyProcesses();
                    task.EstimatedItems = heavy.Count;
                    task.EstimatedBytes = heavy.Sum(p => p.WorkingSetBytes);
                    task.StatusText = heavy.Count > 0 ? $"{heavy.Count} processo(s) detectado(s)" : "Nenhum > 512 MB";
                    task.StatusAccentHex = heavy.Count > 0 ? "#D97706" : "#16A34A";
                    break;
            }
        }
        catch (UnauthorizedAccessException)
        {
            task.StatusText = "Requer Admin";
            task.StatusAccentHex = "#D97706";
        }
        catch
        {
            task.StatusText = "Indisponível";
            task.StatusAccentHex = "#8E8E8E";
        }
    }

    public CleanerRunSummary CleanSelected(
        IReadOnlyList<CleanerTaskItem> selectedTasks,
        Action<CleanerLogEntry> log,
        Action<int, int, string>? progress,
        CancellationToken ct)
    {
        bool isAdmin = NativeMethods.IsRunningAsAdministrator();
        var summary = new CleanerRunSummary();

        log(new CleanerLogEntry
        {
            Prefix = "[INÍCIO]",
            Message = $"Executando {selectedTasks.Count} etapa(s) de limpeza...",
            AccentHex = "#0284C7"
        });

        for (int idx = 0; idx < selectedTasks.Count; idx++)
        {
            ct.ThrowIfCancellationRequested();
            var task = selectedTasks[idx];
            progress?.Invoke(idx, selectedTasks.Count, task.Name);

            task.StatusText = "Limpando...";
            task.StatusAccentHex = "#0284C7";
            task.FreedBytes = 0;

            log(new CleanerLogEntry
            {
                Prefix = "[ETAPA]",
                Message = task.Name,
                AccentHex = "#0284C7"
            });

            if (task.RequiresAdmin && !isAdmin)
            {
                task.StatusText = "Requer Admin";
                task.StatusAccentHex = "#D97706";
                summary.FailedOrSkippedTasks++;
                log(new CleanerLogEntry
                {
                    Prefix = "[AVISO]",
                    Message = $"{task.Name}: ignorado (execute como Administrador).",
                    AccentHex = "#D97706"
                });
                continue;
            }

            try
            {
                switch (task.Id)
                {
                    case "user_temp":
                        RunDirClean(task, [Path.GetTempPath()], summary, log, ct);
                        break;

                    case "win_temp":
                        RunDirClean(task, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")], summary, log, ct);
                        break;

                    case "browsers_cache":
                        RunDirClean(task, GetBrowserCacheDirectories(), summary, log, ct);
                        break;

                    case "gpu_shader_cache":
                        RunDirClean(task, GetGpuShaderCacheDirectories(), summary, log, ct);
                        break;

                    case "thumbnails":
                        RunPatternClean(task,
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer"),
                            ["thumbcache_*.db", "iconcache_*.db"], summary, log, ct);
                        break;

                    case "prefetch":
                        RunDirClean(task, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch")], summary, log, ct);
                        break;

                    case "windows_update":
                        RunWindowsUpdateClean(task, summary, log, ct);
                        break;

                    case "delivery_opt":
                        RunDirClean(task, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")], summary, log, ct);
                        break;

                    case "crash_dumps":
                        RunDirClean(task, GetCrashDumpDirectories(), summary, log, ct);
                        break;

                    case "recycle_bin":
                        RunRecycleBinClean(task, summary, log);
                        break;

                    case "dns_cache":
                        RunDnsFlush(task, summary, log);
                        break;

                    case "standby_ram":
                        RunStandbyMemoryClean(task, summary, log);
                        break;

                    case "event_logs":
                        RunEventLogsClean(task, summary, log, ct);
                        break;

                    case "heavy_processes":
                        RunHeavyProcessesClean(task, summary, log);
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                task.StatusText = "Cancelado";
                task.StatusAccentHex = "#D97706";
                throw;
            }
            catch (Exception ex)
            {
                task.StatusText = "Erro";
                task.StatusAccentHex = "#DC2626";
                summary.FailedOrSkippedTasks++;
                log(new CleanerLogEntry
                {
                    Prefix = "[ERRO]",
                    Message = $"{task.Name}: {ex.Message}",
                    AccentHex = "#DC2626"
                });
            }
        }

        progress?.Invoke(selectedTasks.Count, selectedTasks.Count, "Concluído");

        string ramNote = summary.RamFreedBytes > 0
            ? $" • RAM liberada: {CleanerTaskItem.FormatBytes(summary.RamFreedBytes)}"
            : string.Empty;

        log(new CleanerLogEntry
        {
            Prefix = "[OK]",
            Message = $"Limpeza concluída: {CleanerTaskItem.FormatBytes(summary.TotalDiskFreedBytes)} liberados ({summary.TotalFilesRemoved:N0} arquivo(s)){ramNote}.",
            AccentHex = "#16A34A"
        });

        return summary;
    }

    private static void RunDirClean(
        CleanerTaskItem task,
        IEnumerable<string> directories,
        CleanerRunSummary summary,
        Action<CleanerLogEntry> log,
        CancellationToken ct)
    {
        long freed = 0;
        int removed = 0;
        int locked = 0;

        foreach (string dir in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                continue;

            CleanDirectoryContents(dir, ref freed, ref removed, ref locked, ct);
        }

        task.FreedBytes = freed;
        task.EstimatedBytes = Math.Max(0, task.EstimatedBytes - freed);
        task.EstimatedItems = Math.Max(0, task.EstimatedItems - removed);
        summary.TotalDiskFreedBytes += freed;
        summary.TotalFilesRemoved += removed;
        summary.SucceededTasks++;

        string detail = removed > 0
            ? $"✓ {CleanerTaskItem.FormatBytes(freed)} ({removed:N0})"
            : (locked > 0 ? $"Em uso ({locked} bloqueados)" : "✓ Já limpo");
        task.StatusText = detail;
        task.StatusAccentHex = "#16A34A";

        string lockedText = locked > 0 ? $" ({locked} em uso ignorado(s))" : string.Empty;
        log(new CleanerLogEntry
        {
            Prefix = "[OK]",
            Message = $"{task.Name}: {CleanerTaskItem.FormatBytes(freed)} liberados, {removed:N0} arquivo(s) removido(s){lockedText}.",
            AccentHex = "#16A34A"
        });
    }

    private static void RunPatternClean(
        CleanerTaskItem task,
        string dir,
        string[] patterns,
        CleanerRunSummary summary,
        Action<CleanerLogEntry> log,
        CancellationToken ct)
    {
        long freed = 0;
        int removed = 0;
        int locked = 0;

        if (Directory.Exists(dir))
        {
            foreach (string pattern in patterns)
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly); }
                catch { continue; }

                foreach (string file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    TryDeleteFile(file, ref freed, ref removed, ref locked);
                }
            }
        }

        task.FreedBytes = freed;
        task.EstimatedBytes = Math.Max(0, task.EstimatedBytes - freed);
        summary.TotalDiskFreedBytes += freed;
        summary.TotalFilesRemoved += removed;
        summary.SucceededTasks++;

        task.StatusText = removed > 0 ? $"✓ {CleanerTaskItem.FormatBytes(freed)}" : (locked > 0 ? "Em uso pelo Explorer" : "✓ Já limpo");
        task.StatusAccentHex = "#16A34A";

        log(new CleanerLogEntry
        {
            Prefix = "[OK]",
            Message = $"{task.Name}: {CleanerTaskItem.FormatBytes(freed)} liberados ({removed} removido(s), {locked} em uso).",
            AccentHex = "#16A34A"
        });
    }

    private static void RunWindowsUpdateClean(
        CleanerTaskItem task,
        CleanerRunSummary summary,
        Action<CleanerLogEntry> log,
        CancellationToken ct)
    {
        bool stoppedService = RunServiceControl("stop wuauserv");
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SoftwareDistribution\Download");
            RunDirClean(task, [dir], summary, log, ct);
        }
        finally
        {
            if (stoppedService)
                RunServiceControl("start wuauserv");
        }
    }

    private static bool RunServiceControl(string args)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc is null) return false;
            proc.WaitForExit(6000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void RunRecycleBinClean(CleanerTaskItem task, CleanerRunSummary summary, Action<CleanerLogEntry> log)
    {
        var (beforeBytes, beforeItems) = NativeMethods.QueryRecycleBinStats();
        int hr = NativeMethods.SHEmptyRecycleBin(
            IntPtr.Zero,
            null,
            NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);

        // S_OK (0) or E_UNEXPECTED (-2147418113) when recycle bin is already empty
        if (hr == 0 || beforeItems == 0)
        {
            task.FreedBytes = beforeBytes;
            task.EstimatedBytes = 0;
            task.EstimatedItems = 0;
            summary.TotalDiskFreedBytes += beforeBytes;
            summary.TotalFilesRemoved += (int)Math.Min(int.MaxValue, beforeItems);
            summary.SucceededTasks++;

            task.StatusText = beforeBytes > 0 ? $"✓ {CleanerTaskItem.FormatBytes(beforeBytes)}" : "✓ Já limpa";
            task.StatusAccentHex = "#16A34A";

            log(new CleanerLogEntry
            {
                Prefix = "[OK]",
                Message = beforeBytes > 0
                    ? $"Lixeira esvaziada ({CleanerTaskItem.FormatBytes(beforeBytes)}, {beforeItems:N0} item(ns))."
                    : "Lixeira já estava vazia.",
                AccentHex = "#16A34A"
            });
        }
        else
        {
            task.StatusText = "Falhou";
            task.StatusAccentHex = "#DC2626";
            summary.FailedOrSkippedTasks++;
            log(new CleanerLogEntry
            {
                Prefix = "[ERRO]",
                Message = $"Não foi possível esvaziar a Lixeira (código 0x{hr:X8}).",
                AccentHex = "#DC2626"
            });
        }
    }

    private static void RunDnsFlush(CleanerTaskItem task, CleanerRunSummary summary, Action<CleanerLogEntry> log)
    {
        bool ok = NativeMethods.DnsFlushResolverCache();
        if (ok)
        {
            summary.SucceededTasks++;
            task.StatusText = "✓ Cache DNS limpo";
            task.StatusAccentHex = "#16A34A";
            log(new CleanerLogEntry
            {
                Prefix = "[OK]",
                Message = "Cache de resolução DNS limpo com sucesso.",
                AccentHex = "#16A34A"
            });
        }
        else
        {
            summary.FailedOrSkippedTasks++;
            task.StatusText = "Falhou";
            task.StatusAccentHex = "#DC2626";
            log(new CleanerLogEntry
            {
                Prefix = "[ERRO]",
                Message = "Falha ao limpar o cache de DNS.",
                AccentHex = "#DC2626"
            });
        }
    }

    private static void RunStandbyMemoryClean(CleanerTaskItem task, CleanerRunSummary summary, Action<CleanerLogEntry> log)
    {
        var (usedBeforeGb, _, _) = NativeMethods.GetMemoryInfo();

        NativeMethods.EnableProcessPrivilege("SeProfileSingleProcessPrivilege");
        NativeMethods.EnableProcessPrivilege("SeIncreaseQuotaPrivilege");

        int cmdEmptyWs = NativeMethods.MemoryEmptyWorkingSets;
        uint rWs = NativeMethods.NtSetSystemInformation(NativeMethods.SystemMemoryListInformation, ref cmdEmptyWs, sizeof(int));

        int cmdFlushMod = NativeMethods.MemoryFlushModifiedList;
        uint rMod = NativeMethods.NtSetSystemInformation(NativeMethods.SystemMemoryListInformation, ref cmdFlushMod, sizeof(int));

        int cmdStandby = NativeMethods.MemoryPurgeStandbyList;
        uint rStandby = NativeMethods.NtSetSystemInformation(NativeMethods.SystemMemoryListInformation, ref cmdStandby, sizeof(int));

        int cmdLowStandby = NativeMethods.MemoryPurgeLowPriorityStandbyList;
        NativeMethods.NtSetSystemInformation(NativeMethods.SystemMemoryListInformation, ref cmdLowStandby, sizeof(int));

        if (rStandby == 0 || rWs == 0 || rMod == 0)
        {
            var (usedAfterGb, _, _) = NativeMethods.GetMemoryInfo();
            long freedBytes = Math.Max(0, (long)((usedBeforeGb - usedAfterGb) * 1024 * 1024 * 1024));
            summary.RamFreedBytes += freedBytes;
            summary.SucceededTasks++;

            task.StatusText = freedBytes > 1024 * 1024
                ? $"✓ {CleanerTaskItem.FormatBytes(freedBytes)} liberados"
                : "✓ Standby Memory limpa";
            task.StatusAccentHex = "#16A34A";

            log(new CleanerLogEntry
            {
                Prefix = "[OK]",
                Message = freedBytes > 1024 * 1024
                    ? $"Standby Memory e Working Sets limpos (~{CleanerTaskItem.FormatBytes(freedBytes)} de RAM liberados)."
                    : "Standby Memory (cache de RAM) limpa com sucesso.",
                AccentHex = "#16A34A"
            });
        }
        else
        {
            summary.FailedOrSkippedTasks++;
            task.StatusText = "Sem permissão";
            task.StatusAccentHex = "#DC2626";
            log(new CleanerLogEntry
            {
                Prefix = "[ERRO]",
                Message = $"Falha ao limpar Standby Memory (NTSTATUS 0x{rStandby:X8}). Execute como Administrador.",
                AccentHex = "#DC2626"
            });
        }
    }

    private static void RunEventLogsClean(
        CleanerTaskItem task,
        CleanerRunSummary summary,
        Action<CleanerLogEntry> log,
        CancellationToken ct)
    {
        int cleared = 0;
        int skipped = 0;

        using var session = new EventLogSession();
        var logNames = session.GetLogNames().ToList();

        foreach (string name in logNames)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var cfg = new EventLogConfiguration(name);
                if (!cfg.IsEnabled) continue;
                session.ClearLog(name);
                cleared++;
            }
            catch
            {
                skipped++;
            }
        }

        summary.SucceededTasks++;
        task.StatusText = $"✓ {cleared} log(s) limpo(s)";
        task.StatusAccentHex = "#16A34A";
        log(new CleanerLogEntry
        {
            Prefix = "[OK]",
            Message = $"Logs de eventos limpos: {cleared} canal(is) zerado(s) ({skipped} protegido(s) pelo sistema).",
            AccentHex = "#16A34A"
        });
    }

    private static void RunHeavyProcessesClean(CleanerTaskItem task, CleanerRunSummary summary, Action<CleanerLogEntry> log)
    {
        var heavy = FindHeavyProcesses();
        int killed = 0;
        long reclaimed = 0;

        foreach (var (pid, name, ws) in heavy)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                proc.Kill(entireProcessTree: false);
                killed++;
                reclaimed += ws;
            }
            catch { }
        }

        summary.RamFreedBytes += reclaimed;
        summary.SucceededTasks++;
        task.EstimatedItems = 0;
        task.EstimatedBytes = 0;
        task.StatusText = killed > 0 ? $"✓ {killed} encerrado(s)" : "✓ Nenhum encerrado";
        task.StatusAccentHex = "#16A34A";

        log(new CleanerLogEntry
        {
            Prefix = "[OK]",
            Message = killed > 0
                ? $"{killed} processo(s) pesado(s) encerrado(s) (~{CleanerTaskItem.FormatBytes(reclaimed)} de RAM)."
                : "Nenhum processo não-essencial acima de 512 MB encontrado.",
            AccentHex = "#16A34A"
        });
    }

    // --- Scanning & Directory Helpers ---

    private static void SetDirScan(CleanerTaskItem task, IEnumerable<string> directories, CancellationToken ct)
    {
        long totalBytes = 0;
        int totalFiles = 0;

        foreach (string dir in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                continue;
            ScanDirectory(dir, ref totalBytes, ref totalFiles, ct);
        }

        task.EstimatedBytes = totalBytes;
        task.EstimatedItems = totalFiles;
        task.StatusText = totalBytes > 0 ? "Pronto para limpar" : "Já limpo";
        task.StatusAccentHex = totalBytes > 0 ? "#0284C7" : "#16A34A";
    }

    private static void SetPatternScan(CleanerTaskItem task, string dir, string[] patterns, CancellationToken ct)
    {
        long totalBytes = 0;
        int totalFiles = 0;

        if (Directory.Exists(dir))
        {
            foreach (string pattern in patterns)
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly); }
                catch { continue; }

                foreach (string f in files)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        totalBytes += new FileInfo(f).Length;
                        totalFiles++;
                    }
                    catch { }
                }
            }
        }

        task.EstimatedBytes = totalBytes;
        task.EstimatedItems = totalFiles;
        task.StatusText = totalBytes > 0 ? "Pronto para limpar" : "Já limpo";
        task.StatusAccentHex = totalBytes > 0 ? "#0284C7" : "#16A34A";
    }

    private static void ScanDirectory(string root, ref long totalBytes, ref int totalFiles, CancellationToken ct)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string current = stack.Pop();

            try
            {
                foreach (string file in Directory.EnumerateFiles(current))
                {
                    try
                    {
                        totalBytes += new FileInfo(file).Length;
                        totalFiles++;
                    }
                    catch { }
                }

                foreach (string sub in Directory.EnumerateDirectories(current))
                {
                    try
                    {
                        var attrs = File.GetAttributes(sub);
                        if ((attrs & FileAttributes.ReparsePoint) == 0)
                            stack.Push(sub);
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private static void CleanDirectoryContents(string root, ref long freedBytes, ref int removedFiles, ref int lockedFiles, CancellationToken ct)
    {
        if (!Directory.Exists(root)) return;

        try
        {
            foreach (string file in Directory.EnumerateFiles(root))
            {
                ct.ThrowIfCancellationRequested();
                TryDeleteFile(file, ref freedBytes, ref removedFiles, ref lockedFiles);
            }
        }
        catch { }

        try
        {
            foreach (string sub in Directory.EnumerateDirectories(root))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var attrs = File.GetAttributes(sub);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                        continue;

                    CleanDirectoryContents(sub, ref freedBytes, ref removedFiles, ref lockedFiles, ct);
                    Directory.Delete(sub, recursive: false);
                }
                catch { }
            }
        }
        catch { }
    }

    private static void TryDeleteFile(string filePath, ref long freedBytes, ref int removedFiles, ref int lockedFiles)
    {
        try
        {
            var fi = new FileInfo(filePath);
            if (!fi.Exists) return;
            long len = fi.Length;
            if (fi.IsReadOnly)
                fi.IsReadOnly = false;
            fi.Delete();
            freedBytes += len;
            removedFiles++;
        }
        catch
        {
            lockedFiles++;
        }
    }

    private static List<string> GetBrowserCacheDirectories()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var result = new List<string>();

        string[] chromiumRoots =
        [
            Path.Combine(local, @"Google\Chrome\User Data"),
            Path.Combine(local, @"Microsoft\Edge\User Data"),
            Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"),
            Path.Combine(local, @"Vivaldi\User Data"),
            Path.Combine(roaming, @"Opera Software\Opera Stable"),
            Path.Combine(roaming, @"Opera Software\Opera GX Stable")
        ];

        string[] cacheSubFolders =
        [
            @"Cache\Cache_Data",
            "Cache",
            "Code Cache",
            "GPUCache",
            "DawnGraphiteCache",
            "DawnWebGPUCache"
        ];

        foreach (string root in chromiumRoots)
        {
            if (!Directory.Exists(root)) continue;

            // Direct cache folders (Opera)
            foreach (string sub in cacheSubFolders)
            {
                string direct = Path.Combine(root, sub);
                if (Directory.Exists(direct))
                    result.Add(direct);
            }

            // Profile subfolders (Default, Profile 1, Profile 2...)
            try
            {
                foreach (string profileDir in Directory.EnumerateDirectories(root))
                {
                    string name = Path.GetFileName(profileDir);
                    if (!name.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
                        !name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (string sub in cacheSubFolders)
                    {
                        string path = Path.Combine(profileDir, sub);
                        if (Directory.Exists(path))
                            result.Add(path);
                    }
                }
            }
            catch { }
        }

        // Firefox profiles cache2
        string ffProfiles = Path.Combine(local, @"Mozilla\Firefox\Profiles");
        if (Directory.Exists(ffProfiles))
        {
            try
            {
                foreach (string prof in Directory.EnumerateDirectories(ffProfiles))
                {
                    string c2 = Path.Combine(prof, "cache2");
                    if (Directory.Exists(c2))
                        result.Add(c2);
                }
            }
            catch { }
        }

        return result;
    }

    private static List<string> GetGpuShaderCacheDirectories()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow");

        string[] candidates =
        [
            Path.Combine(local, "D3DSCache"),
            Path.Combine(local, @"NVIDIA\DXCache"),
            Path.Combine(local, @"NVIDIA\GLCache"),
            Path.Combine(localLow, @"NVIDIA\PerDriverVersion\DXCache"),
            Path.Combine(local, @"AMD\DxCache"),
            Path.Combine(local, @"AMD\GLCache"),
            Path.Combine(localLow, @"Intel\ShaderCache")
        ];

        return candidates.Where(Directory.Exists).ToList();
    }

    private static List<string> GetCrashDumpDirectories()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        string[] candidates =
        [
            Path.Combine(local, "CrashDumps"),
            Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"),
            Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"),
            Path.Combine(progData, @"Microsoft\Windows\WER\ReportArchive"),
            Path.Combine(progData, @"Microsoft\Windows\WER\ReportQueue"),
            Path.Combine(win, "Minidump")
        ];

        return candidates.Where(Directory.Exists).ToList();
    }

    private static int CountEventLogs()
    {
        try
        {
            using var session = new EventLogSession();
            return session.GetLogNames().Count();
        }
        catch { return 0; }
    }

    private static List<(int Pid, string Name, long WorkingSetBytes)> FindHeavyProcesses()
    {
        const long threshold = 512L * 1024 * 1024;
        int currentPid = Environment.ProcessId;
        var list = new List<(int, string, long)>();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == currentPid || proc.Id <= 4)
                    continue;
                if (ProtectedProcessNames.Contains(proc.ProcessName))
                    continue;

                long ws = proc.WorkingSet64;
                if (ws > threshold)
                    list.Add((proc.Id, proc.ProcessName, ws));
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }

        return list;
    }
}
