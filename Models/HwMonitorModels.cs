using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PerfMonitor.Models;

public sealed class RawSensorReading
{
    public string SensorId { get; init; } = string.Empty;
    public string HardwareName { get; init; } = string.Empty;
    public string HardwareCategory { get; init; } = string.Empty;
    public string HardwareAccentHex { get; init; } = "#60CDFF";
    public string SensorGroup { get; init; } = string.Empty;
    public string SensorTypeKey { get; init; } = string.Empty; // Temperature, Voltage, Clock, Fan, Control, Power, Load, Data, Throughput
    public string SensorName { get; init; } = string.Empty;
    public double Value { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public string Unit { get; init; } = string.Empty;
    public string FormatSpec { get; init; } = "F1";
}

public sealed class HwMonitorRow : INotifyPropertyChanged
{
    private double _currentValue;
    private double _minValue;
    private double _maxValue;

    public string SensorId { get; init; } = string.Empty;
    public string HardwareName { get; init; } = string.Empty;
    public string HardwareCategory { get; init; } = string.Empty;
    public string HardwareAccentHex { get; init; } = "#60CDFF";
    public string SensorGroup { get; init; } = string.Empty;
    public string SensorTypeKey { get; init; } = string.Empty;
    public string SensorName { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public string FormatSpec { get; init; } = "F1";

    public double CurrentValue
    {
        get => _currentValue;
        set
        {
            if (Math.Abs(_currentValue - value) < 0.0001) return;
            _currentValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentText));
        }
    }

    public double MinValue
    {
        get => _minValue;
        set
        {
            if (Math.Abs(_minValue - value) < 0.0001) return;
            _minValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MinText));
        }
    }

    public double MaxValue
    {
        get => _maxValue;
        set
        {
            if (Math.Abs(_maxValue - value) < 0.0001) return;
            _maxValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MaxText));
        }
    }

    public string CurrentText => FormatVal(_currentValue);
    public string MinText => FormatVal(_minValue);
    public string MaxText => FormatVal(_maxValue);

    public string ValueColorHex => SensorTypeKey switch
    {
        "Temperature" => _currentValue >= 82 ? "#EF4444" : _currentValue >= 68 ? "#D97706" : "#22A06B",
        "Voltage" => "#0284C7",
        "Clock" => "#8B5CF6",
        "Power" => "#D97706",
        "Fan" => "#0097A7",
        "Load" => "#0284C7",
        _ => "#64748B"
    };

    public void UpdateSample(double val, bool resetMinMax = false)
    {
        CurrentValue = val;
        if (resetMinMax)
        {
            MinValue = val;
            MaxValue = val;
        }
        else
        {
            if (val < MinValue) MinValue = val;
            if (val > MaxValue) MaxValue = val;
        }
        OnPropertyChanged(nameof(ValueColorHex));
    }

    public void ResetMinMax()
    {
        MinValue = _currentValue;
        MaxValue = _currentValue;
    }

    private string FormatVal(double v)
    {
        if (string.IsNullOrEmpty(Unit))
            return v.ToString(FormatSpec);
        return $"{v.ToString(FormatSpec)} {Unit}";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
