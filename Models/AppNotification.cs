namespace PerfMonitor.Models;

public sealed class AppNotification
{
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string AccentHex { get; init; } = "#0078D4";
    public string IconGlyph { get; init; } = "\uE946";

    public string TimeText => Timestamp.ToString("HH:mm");
}
