using System.IO;
using System.Text.Json;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public static class SettingsService
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PerfMonitor");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static OverlaySettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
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
            Directory.CreateDirectory(SettingsDir);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Non-critical persistence error
        }
    }
}
