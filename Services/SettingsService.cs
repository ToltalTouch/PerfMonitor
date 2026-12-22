using System.IO;
using System.Text.Json;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public static class SettingsService
{
    private static readonly string AppLocalSettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PerfMonitor");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static bool IsPortableMode { get; } = DetectPortableMode();

    private static string ResolveSettingsPath()
    {
        if (IsPortableMode)
            return Path.Combine(AppContext.BaseDirectory, "settings.json");

        return Path.Combine(AppLocalSettingsDir, "settings.json");
    }

    private static bool DetectPortableMode()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            return File.Exists(Path.Combine(baseDir, "portable.flag")) ||
                   File.Exists(Path.Combine(baseDir, "settings.json"));
        }
        catch
        {
            return false;
        }
    }

    public static OverlaySettings Load()
    {
        try
        {
            string path = ResolveSettingsPath();
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<OverlaySettings>(json);
                if (loaded is not null)
                    return loaded;
            }
        }
        catch
        {
            // Fall back to defaults if file is corrupted
        }

        return new OverlaySettings();
    }

    public static void Save(OverlaySettings settings)
    {
        try
        {
            string path = ResolveSettingsPath();
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch
        {
            // Non-critical persistence error
        }
    }
}
