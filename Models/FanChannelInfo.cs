using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PerfMonitor.Models;

public enum FanControlMode
{
    Auto = 0,
    Manual = 1,
    Curve = 2
}

public enum FanTempSource
{
    Cpu = 0,
    GpuCore = 1,
    GpuHotspot = 2,
    Disk = 3,
    Motherboard = 4
}

public sealed class FanProfileConfig
{
    public string ChannelId { get; set; } = string.Empty;
    public string? CustomName { get; set; }
    public FanControlMode Mode { get; set; } = FanControlMode.Auto;
    public double ManualPercent { get; set; } = 50;
    public FanTempSource TempSource { get; set; } = FanTempSource.Cpu;
    public double MinTempC { get; set; } = 40;
    public double MaxTempC { get; set; } = 80;
    public double MinSpeedPercent { get; set; } = 30;
    public double MaxSpeedPercent { get; set; } = 100;
}

public sealed class FanChannelInfo : INotifyPropertyChanged
{
    private double? _currentRpm;
    private double? _currentPercent;
    private FanControlMode _mode = FanControlMode.Auto;
    private double _manualPercent = 50;
    private FanTempSource _tempSource = FanTempSource.Cpu;
    private double _minTempC = 40;
    private double _maxTempC = 80;
    private double _minSpeedPercent = 30;
    private double _maxSpeedPercent = 100;
    private double? _lastSourceTempC;
    private double? _appliedTargetPercent;
    private string _customName = string.Empty;

    public string ChannelId { get; init; } = string.Empty;
    public string HardwareName { get; init; } = string.Empty;
    public string Category { get; init; } = "Placa-mãe"; // "GPU", "Placa-mãe", "Controlador"
    public string AccentHex { get; init; } = "#4CC2FF";
    public string DefaultPortName { get; init; } = string.Empty;
    public bool IsControllable { get; init; }
    public double MinHardwarePercent { get; init; }
    public double MaxHardwarePercent { get; init; } = 100;

    public string CustomName
    {
        get => _customName;
        set
        {
            if (SetField(ref _customName, value ?? string.Empty))
                OnPropertyChanged(nameof(DisplayName));
        }
    }

    public string DisplayName => string.IsNullOrWhiteSpace(_customName) ? DefaultPortName : _customName;

    public double? CurrentRpm
    {
        get => _currentRpm;
        set
        {
            if (SetField(ref _currentRpm, value))
                OnPropertyChanged(nameof(RpmText));
        }
    }

    public double? CurrentPercent
    {
        get => _currentPercent;
        set
        {
            if (SetField(ref _currentPercent, value))
            {
                OnPropertyChanged(nameof(PercentText));
                OnPropertyChanged(nameof(EffectiveBarPercent));
            }
        }
    }

    public FanControlMode Mode
    {
        get => _mode;
        set
        {
            if (SetField(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsAutoMode));
                OnPropertyChanged(nameof(IsManualMode));
                OnPropertyChanged(nameof(IsCurveMode));
                OnPropertyChanged(nameof(StatusBadgeText));
            }
        }
    }

    public bool IsAutoMode => _mode == FanControlMode.Auto;
    public bool IsManualMode => _mode == FanControlMode.Manual;
    public bool IsCurveMode => _mode == FanControlMode.Curve;

    public double ManualPercent
    {
        get => _manualPercent;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, MinHardwarePercent, MaxHardwarePercent));
            if (SetField(ref _manualPercent, clamped))
            {
                OnPropertyChanged(nameof(ManualPercentText));
                OnPropertyChanged(nameof(StatusBadgeText));
            }
        }
    }

    public FanTempSource TempSource
    {
        get => _tempSource;
        set
        {
            if (SetField(ref _tempSource, value))
            {
                OnPropertyChanged(nameof(TempSourceIndex));
                OnPropertyChanged(nameof(StatusBadgeText));
            }
        }
    }

    public int TempSourceIndex
    {
        get => (int)_tempSource;
        set => TempSource = (FanTempSource)Math.Clamp(value, 0, 4);
    }

    public double MinTempC
    {
        get => _minTempC;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, 20, 90));
            if (SetField(ref _minTempC, clamped))
                OnPropertyChanged(nameof(CurveSummaryText));
        }
    }

    public double MaxTempC
    {
        get => _maxTempC;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, 30, 105));
            if (SetField(ref _maxTempC, clamped))
                OnPropertyChanged(nameof(CurveSummaryText));
        }
    }

    public double MinSpeedPercent
    {
        get => _minSpeedPercent;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, MinHardwarePercent, MaxHardwarePercent));
            if (SetField(ref _minSpeedPercent, clamped))
                OnPropertyChanged(nameof(CurveSummaryText));
        }
    }

    public double MaxSpeedPercent
    {
        get => _maxSpeedPercent;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, MinHardwarePercent, MaxHardwarePercent));
            if (SetField(ref _maxSpeedPercent, clamped))
                OnPropertyChanged(nameof(CurveSummaryText));
        }
    }

    public double? LastSourceTempC
    {
        get => _lastSourceTempC;
        set
        {
            if (SetField(ref _lastSourceTempC, value))
                OnPropertyChanged(nameof(StatusBadgeText));
        }
    }

    public double? AppliedTargetPercent
    {
        get => _appliedTargetPercent;
        set
        {
            if (SetField(ref _appliedTargetPercent, value))
                OnPropertyChanged(nameof(StatusBadgeText));
        }
    }

    public string RpmText => CurrentRpm.HasValue
        ? (CurrentRpm.Value <= 0 ? "0 RPM (Parada)" : $"{CurrentRpm.Value:N0} RPM")
        : "RPM N/D";

    public string PercentText => CurrentPercent.HasValue
        ? $"{CurrentPercent.Value:F0}%"
        : (AppliedTargetPercent.HasValue ? $"{AppliedTargetPercent.Value:F0}%" : "N/D");

    public double EffectiveBarPercent => Math.Clamp(CurrentPercent ?? AppliedTargetPercent ?? 0, 0, 100);

    public string ManualPercentText => $"{ManualPercent:F0}%";

    public string CurveSummaryText =>
        $"{MinTempC:F0}°C → {MinSpeedPercent:F0}%  até  {MaxTempC:F0}°C → {MaxSpeedPercent:F0}%";

    public string StatusBadgeText
    {
        get
        {
            if (!IsControllable)
                return "Somente leitura";

            return _mode switch
            {
                FanControlMode.Auto => "Automático (BIOS/Driver)",
                FanControlMode.Manual => $"Manual · {ManualPercent:F0}%",
                FanControlMode.Curve => LastSourceTempC.HasValue
                    ? $"Curva ({GetSourceLabel(TempSource)} {LastSourceTempC.Value:F0}°C → {AppliedTargetPercent ?? MinSpeedPercent:F0}%)"
                    : $"Curva ({GetSourceLabel(TempSource)})",
                _ => "Automático"
            };
        }
    }

    public double ComputeCurveTarget(double? sourceTempC)
    {
        if (!sourceTempC.HasValue || sourceTempC.Value <= 0)
            return Math.Clamp(MinSpeedPercent, MinHardwarePercent, MaxHardwarePercent);

        double minT = MinTempC;
        double maxT = Math.Max(minT + 1, MaxTempC);
        double ratio = Math.Clamp((sourceTempC.Value - minT) / (maxT - minT), 0, 1);
        double speed = MinSpeedPercent + ratio * (MaxSpeedPercent - MinSpeedPercent);
        return Math.Round(Math.Clamp(speed, MinHardwarePercent, MaxHardwarePercent));
    }

    public FanProfileConfig ToProfile() => new()
    {
        ChannelId = ChannelId,
        CustomName = string.IsNullOrWhiteSpace(CustomName) ? null : CustomName,
        Mode = Mode,
        ManualPercent = ManualPercent,
        TempSource = TempSource,
        MinTempC = MinTempC,
        MaxTempC = MaxTempC,
        MinSpeedPercent = MinSpeedPercent,
        MaxSpeedPercent = MaxSpeedPercent
    };

    public void ApplyProfile(FanProfileConfig profile)
    {
        CustomName = profile.CustomName ?? string.Empty;
        ManualPercent = profile.ManualPercent;
        TempSource = profile.TempSource;
        MinTempC = profile.MinTempC;
        MaxTempC = profile.MaxTempC;
        MinSpeedPercent = profile.MinSpeedPercent;
        MaxSpeedPercent = profile.MaxSpeedPercent;
        Mode = IsControllable ? profile.Mode : FanControlMode.Auto;
    }

    public static string GetSourceLabel(FanTempSource src) => src switch
    {
        FanTempSource.Cpu => "CPU",
        FanTempSource.GpuCore => "GPU Core",
        FanTempSource.GpuHotspot => "GPU Hotspot",
        FanTempSource.Disk => "Disco",
        FanTempSource.Motherboard => "Placa-mãe",
        _ => "CPU"
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
