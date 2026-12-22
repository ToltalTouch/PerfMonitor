using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PerfMonitor.Models;

public sealed class CleanerTaskItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private long _estimatedBytes;
    private int _estimatedItems;
    private long _freedBytes;
    private string _statusText = "Aguardando análise";
    private string _statusAccentHex = "#8E8E8E";

    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = "Temporários";
    public string CategoryAccentHex { get; init; } = "#0078D4";
    public bool RequiresAdmin { get; init; }
    public bool IsCaution { get; init; }
    public bool IsSafeDefault { get; init; } = true;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public long EstimatedBytes
    {
        get => _estimatedBytes;
        set
        {
            if (SetField(ref _estimatedBytes, value))
                OnPropertyChanged(nameof(SizeText));
        }
    }

    public int EstimatedItems
    {
        get => _estimatedItems;
        set
        {
            if (SetField(ref _estimatedItems, value))
                OnPropertyChanged(nameof(SizeText));
        }
    }

    public long FreedBytes
    {
        get => _freedBytes;
        set => SetField(ref _freedBytes, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public string StatusAccentHex
    {
        get => _statusAccentHex;
        set => SetField(ref _statusAccentHex, value);
    }

    public string SizeText
    {
        get
        {
            if (Id == "standby_ram")
                return EstimatedBytes > 0 ? $"~{FormatBytes(EstimatedBytes)} em uso" : "Memória RAM";
            if (Id == "dns_cache")
                return "Cache de rede";
            if (Id == "event_logs")
                return EstimatedItems > 0 ? $"{EstimatedItems} canais" : "Logs do sistema";
            if (Id == "heavy_processes")
                return EstimatedItems > 0 ? $"{EstimatedItems} processo(s) > 512 MB" : "0 > 512 MB";
            if (EstimatedBytes <= 0 && EstimatedItems <= 0)
                return "0 B";
            return EstimatedItems > 0
                ? $"{FormatBytes(EstimatedBytes)} ({EstimatedItems:N0})"
                : FormatBytes(EstimatedBytes);
        }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:F0} KB";
        return $"{bytes} B";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? prop = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(prop);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class CleanerLogEntry
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string Prefix { get; init; } = "[INFO]";
    public string Message { get; init; } = string.Empty;
    public string AccentHex { get; init; } = "#0078D4";

    public string TimeText => Timestamp.ToString("HH:mm:ss");
}

public sealed class CleanerRunSummary
{
    public long TotalDiskFreedBytes { get; set; }
    public int TotalFilesRemoved { get; set; }
    public long RamFreedBytes { get; set; }
    public int SucceededTasks { get; set; }
    public int FailedOrSkippedTasks { get; set; }
}
