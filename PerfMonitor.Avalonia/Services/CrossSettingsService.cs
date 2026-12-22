using System.Text.Json;
using PerfMonitor.AvaloniaApp.Models;

namespace PerfMonitor.AvaloniaApp.Services;

public static class CrossSettingsService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private static string GetSettingsPath()
    {
        string baseDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(baseDir, "portable.flag")) ||
            File.Exists(Path.Combine(baseDir, "settings.json")))
        {
            return Path.Combine(baseDir, "settings.json");
        }

        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PerfMonitor");
        return Path.Combine(dir, "settings.json");
    }

    public static CrossSettings Load()
    {
        try
        {
            string path = GetSettingsPath();
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<CrossSettings>(File.ReadAllText(path));
                if (loaded is not null) return loaded;
            }
        }
        catch { }
        return new CrossSettings();
    }

    public static void Save(CrossSettings settings)
    {
        try
        {
            string path = GetSettingsPath();
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOpts));
        }
        catch { }
    }
}
