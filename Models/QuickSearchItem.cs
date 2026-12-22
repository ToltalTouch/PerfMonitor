namespace PerfMonitor.Models;

public sealed class QuickSearchItem
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string AccentHex { get; init; } = "#0078D4";
    public string ActionKind { get; init; } = string.Empty; // "page", "process", "action"
    public string ActionTarget { get; init; } = string.Empty;
}
