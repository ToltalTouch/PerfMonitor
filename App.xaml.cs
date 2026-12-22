using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using PerfMonitor.Services;

namespace PerfMonitor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool skipElevate = e.Args.Any(a => a.Equals("--no-elevate", StringComparison.OrdinalIgnoreCase));
        var settings = SettingsService.Load();

        if (settings.RunAsAdminOnStartup && !skipElevate && !IsRunningAsAdministrator())
        {
            if (TryStartElevated())
            {
                Shutdown();
                return;
            }
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryStartElevated()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string appHostExe = Path.Combine(baseDir, "PerfMonitor.exe");
            string? processPath = Environment.ProcessPath;

            string fileName;
            string arguments = "--no-elevate";

            if (File.Exists(appHostExe))
            {
                fileName = appHostExe;
            }
            else if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
            {
                fileName = processPath;
            }
            else
            {
                return false;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = baseDir,
                UseShellExecute = true,
                Verb = "runas"
            };

            return Process.Start(startInfo) is not null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // Usuário cancelou o UAC — continua abrindo em modo normal
            return false;
        }
        catch
        {
            return false;
        }
    }
}
