using System.Windows.Media;

namespace PerfMonitor.Helpers;

public enum HardwareBrand
{
    Unknown,
    Intel,
    Amd,
    Nvidia
}

public static class BrandHelper
{
    // Authentic brand accent colors tuned for dark Fluent UI legibility
    public static readonly Color IntelBlue = Color.FromRgb(0, 162, 255);      // #00A2FF
    public static readonly Color AmdRed = Color.FromRgb(239, 68, 68);         // #EF4444
    public static readonly Color NvidiaGreen = Color.FromRgb(118, 185, 0);    // #76B900
    public static readonly Color DefaultCpuColor = Color.FromRgb(76, 194, 255);
    public static readonly Color DefaultGpuColor = Color.FromRgb(0, 183, 195);

    public static HardwareBrand DetectCpuBrand(string? cpuName)
    {
        if (string.IsNullOrWhiteSpace(cpuName))
            return HardwareBrand.Unknown;

        if (cpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("Core(TM)", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("Xeon", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("Pentium", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("Celeron", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareBrand.Intel;
        }

        if (cpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("Athlon", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("Threadripper", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("EPYC", StringComparison.OrdinalIgnoreCase) ||
            cpuName.Contains("FX-", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareBrand.Amd;
        }

        return HardwareBrand.Unknown;
    }

    public static HardwareBrand DetectGpuBrand(string? gpuName)
    {
        if (string.IsNullOrWhiteSpace(gpuName))
            return HardwareBrand.Unknown;

        if (gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("RTX", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("GTX", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Quadro", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Tesla", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareBrand.Nvidia;
        }

        if (gpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("ATI ", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("FirePro", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareBrand.Amd;
        }

        if (gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Arc ", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("UHD Graphics", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("HD Graphics", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Iris", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareBrand.Intel;
        }

        return HardwareBrand.Unknown;
    }

    public static Color GetCpuColor(HardwareBrand brand) => brand switch
    {
        HardwareBrand.Intel => IntelBlue,
        HardwareBrand.Amd => AmdRed,
        _ => DefaultCpuColor
    };

    public static Color GetGpuColor(HardwareBrand brand) => brand switch
    {
        HardwareBrand.Nvidia => NvidiaGreen,
        HardwareBrand.Amd => AmdRed,
        HardwareBrand.Intel => IntelBlue,
        _ => DefaultGpuColor
    };

    public static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }
}
