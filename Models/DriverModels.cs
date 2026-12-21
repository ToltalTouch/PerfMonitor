using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PerfMonitor.Models;

public sealed class InstalledDriverInfo
{
    public string DeviceName { get; init; } = string.Empty;
    public string Category { get; init; } = "Outros";
    public string RawClass { get; init; } = string.Empty;
    public string Manufacturer { get; init; } = "N/D";
    public string Version { get; init; } = "N/D";
    public string DriverDateText { get; init; } = "N/D";
    public DateTime? DriverDate { get; init; }
    public string InfName { get; init; } = string.Empty;
    public bool IsSigned { get; init; }

    public string SignedText => IsSigned ? "Assinado" : "Não assinado";
}

public sealed class AvailableDriverUpdate : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private string _status = "Disponível";

    public string UpdateId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string DriverClass { get; init; } = "Driver";
    public string Manufacturer { get; init; } = string.Empty;
    public string DriverDateText { get; init; } = "N/D";
    public long SizeBytes { get; init; }
    public bool IsDownloaded { get; set; }
    public bool RebootRequired { get; set; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public string Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
        }
    }

    public string SizeText
    {
        get
        {
            if (SizeBytes <= 0) return "N/D";
            if (SizeBytes >= 1024L * 1024 * 1024)
                return $"{SizeBytes / (1024.0 * 1024 * 1024):F2} GB";
            if (SizeBytes >= 1024L * 1024)
                return $"{SizeBytes / (1024.0 * 1024):F1} MB";
            return $"{SizeBytes / 1024.0:F0} KB";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class VendorPortalLink
{
    public string Label { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string AccentHex { get; init; } = "#60CDFF";
}

public sealed class DriverInstallSummary
{
    public int SucceededCount { get; set; }
    public int FailedCount { get; set; }
    public bool RebootRequired { get; set; }
    public string Message { get; set; } = string.Empty;
}
