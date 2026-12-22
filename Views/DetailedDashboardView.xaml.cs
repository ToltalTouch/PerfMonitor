using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Views;

public partial class DetailedDashboardView : UserControl
{
    private static readonly SolidColorBrush MutedBrushDark = Freeze(Color.FromRgb(166, 166, 166));
    private static readonly SolidColorBrush MutedBrushLight = Freeze(Color.FromRgb(100, 116, 139));
    private static readonly SolidColorBrush HotBrushDark = Freeze(Color.FromRgb(255, 118, 118));
    private static readonly SolidColorBrush HotBrushLight = Freeze(Color.FromRgb(220, 38, 38));
    private static readonly SolidColorBrush WarmBrushDark = Freeze(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush WarmBrushLight = Freeze(Color.FromRgb(217, 119, 6));
    private static readonly SolidColorBrush CoolBrushDark = Freeze(Color.FromRgb(108, 203, 95));
    private static readonly SolidColorBrush CoolBrushLight = Freeze(Color.FromRgb(22, 163, 74));

    private static SolidColorBrush MutedBrush => ThemeManager.IsDarkActive ? MutedBrushDark : MutedBrushLight;
    private static SolidColorBrush HotBrush => ThemeManager.IsDarkActive ? HotBrushDark : HotBrushLight;
    private static SolidColorBrush WarmBrush => ThemeManager.IsDarkActive ? WarmBrushDark : WarmBrushLight;
    private static SolidColorBrush CoolBrush => ThemeManager.IsDarkActive ? CoolBrushDark : CoolBrushLight;

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private HardwareBrand _cpuBrand = HardwareBrand.Unknown;
    private HardwareBrand _gpuBrand = HardwareBrand.Unknown;

    public DetailedDashboardView()
    {
        InitializeComponent();
    }

    public void UpdateMetrics(HardwareSnapshot s)
    {
        // --- CPU Brand Theme ---
        var cpuBrand = BrandHelper.DetectCpuBrand(s.CpuName);
        if (cpuBrand != _cpuBrand)
        {
            _cpuBrand = cpuBrand;
            Color c = BrandHelper.GetCpuColor(cpuBrand);
            var b = BrandHelper.CreateFrozenBrush(c);
            CpuAccentBar.Background = b;
            CpuIconGlyph.Foreground = b;
            CpuIconGlyph.Visibility = cpuBrand == HardwareBrand.Unknown ? Visibility.Visible : Visibility.Collapsed;
            CpuBrandLogo.Brand = cpuBrand;
            CpuUsageChart.AccentColor = c;
            CpuUsageVal.Foreground = b;
            CpuClockText.Foreground = b;
        }

        // --- GPU Brand Theme ---
        var gpuBrand = BrandHelper.DetectGpuBrand(s.GpuName);
        if (gpuBrand != _gpuBrand)
        {
            _gpuBrand = gpuBrand;
            Color c = BrandHelper.GetGpuColor(gpuBrand);
            var b = BrandHelper.CreateFrozenBrush(c);
            GpuAccentBar.Background = b;
            GpuIconGlyph.Foreground = b;
            GpuIconGlyph.Visibility = gpuBrand == HardwareBrand.Unknown ? Visibility.Visible : Visibility.Collapsed;
            GpuBrandLogo.Brand = gpuBrand;
            GpuUsageChart.AccentColor = c;
            GpuUsageVal.Foreground = b;
            GpuVramChart.AccentColor = c;
            GpuVramVal.Foreground = b;
            GpuFanChip.Foreground = b;
        }

        // --- CPU ---
        CpuModelText.Text = s.CpuName;
        CpuCoresThreadsText.Text = $"{s.PhysicalCores} núcleos / {s.LogicalProcessors} threads";
        CpuClockText.Text = s.CpuClockMhz.HasValue
            ? $"{s.CpuClockMhz.Value / 1000.0:F2} GHz ({s.CpuClockMhz.Value:F0} MHz)"
            : "— GHz";

        CpuUsageVal.Text = $"{s.CpuUsagePercent:F1}%";
        CpuUsageChart.AddSample(s.CpuUsagePercent);

        if (s.CpuTemperatureC.HasValue)
        {
            string maxSuffix = s.CpuMaxCoreTempC.HasValue && Math.Abs(s.CpuMaxCoreTempC.Value - s.CpuTemperatureC.Value) >= 1.0
                ? $" (Máx {s.CpuMaxCoreTempC.Value:F0}°C)"
                : string.Empty;
            CpuTempVal.Text = $"{s.CpuTemperatureC.Value:F1} °C{maxSuffix}";
            CpuTempVal.Foreground = GetTempBrush(s.CpuTemperatureC);
            CpuTempChart.AddSample(s.CpuTemperatureC.Value, s.CpuMaxCoreTempC);
        }
        else
        {
            CpuTempVal.Text = "N/D";
            CpuTempVal.Foreground = MutedBrush;
            CpuTempChart.AddSample(0);
        }

        if (s.CpuPowerWatts.HasValue)
        {
            CpuPowerVal.Text = $"{s.CpuPowerWatts.Value:F1} W";
            CpuPowerChart.AddSample(s.CpuPowerWatts.Value);
        }
        else
        {
            CpuPowerVal.Text = "N/D";
            CpuPowerChart.AddSample(0);
        }

        // --- GPU ---
        GpuModelText.Text = s.GpuName;
        GpuCoreClockChip.Text = s.GpuCoreClockMhz.HasValue ? $"Clock GPU: {s.GpuCoreClockMhz.Value:F0} MHz" : "Clock GPU: N/D";
        GpuMemClockChip.Text = s.GpuMemoryClockMhz.HasValue ? $"Clock Mem: {s.GpuMemoryClockMhz.Value:F0} MHz" : "Clock Mem: N/D";

        if (s.GpuFanPercent.HasValue && s.GpuFanRpm.HasValue)
        {
            GpuFanChip.Text = s.GpuFanRpm.Value <= 0 && s.GpuFanPercent.Value <= 0
                ? "Ventoinha: 0% (Parada)"
                : $"Ventoinha: {s.GpuFanPercent.Value:F0}% · {s.GpuFanRpm.Value:F0} RPM";
        }
        else if (s.GpuFanRpm.HasValue)
        {
            GpuFanChip.Text = $"Ventoinha: {s.GpuFanRpm.Value:F0} RPM";
        }
        else if (s.GpuFanPercent.HasValue)
        {
            GpuFanChip.Text = $"Ventoinha: {s.GpuFanPercent.Value:F0}%";
        }
        else
        {
            GpuFanChip.Text = "Ventoinha: N/D";
        }

        GpuUsageVal.Text = $"{s.GpuUsagePercent:F1}%";
        GpuUsageChart.AddSample(s.GpuUsagePercent);

        GpuCoreTempVal.Text = s.GpuTemperatureC.HasValue ? $"Core: {s.GpuTemperatureC.Value:F1}°C" : "Core: N/D";
        GpuCoreTempVal.Foreground = GetTempBrush(s.GpuTemperatureC);
        GpuHotspotVal.Text = s.GpuHotspotTempC.HasValue ? $"HS: {s.GpuHotspotTempC.Value:F1}°C" : "HS: N/D";
        GpuHotspotVal.Foreground = GetTempBrush(s.GpuHotspotTempC);
        GpuTempChart.AddSample(s.GpuTemperatureC ?? 0, s.GpuHotspotTempC);

        if (s.GpuMemoryUsedMb.HasValue && s.GpuMemoryTotalMb.HasValue && s.GpuMemoryTotalMb.Value > 0)
        {
            string used = s.GpuMemoryUsedMb.Value >= 1024 ? $"{s.GpuMemoryUsedMb.Value / 1024.0:F2} GB" : $"{s.GpuMemoryUsedMb.Value:F0} MB";
            string total = s.GpuMemoryTotalMb.Value >= 1024 ? $"{s.GpuMemoryTotalMb.Value / 1024.0:F1} GB" : $"{s.GpuMemoryTotalMb.Value:F0} MB";
            GpuVramVal.Text = $"{used} / {total} ({s.GpuVramPercent:F1}%)";
        }
        else
        {
            GpuVramVal.Text = $"{s.GpuVramPercent:F1}%";
        }
        GpuVramChart.AddSample(s.GpuVramPercent);

        if (s.GpuPowerWatts.HasValue)
        {
            GpuPowerVal.Text = $"{s.GpuPowerWatts.Value:F1} W";
            GpuPowerChart.AddSample(s.GpuPowerWatts.Value);
        }
        else
        {
            GpuPowerVal.Text = "N/D";
            GpuPowerChart.AddSample(0);
        }

        // --- RAM ---
        double freeGb = Math.Max(0, s.RamTotalGb - s.RamUsedGb);
        RamDetailSubtitle.Text = $"{s.RamUsedGb:F1} GB / {s.RamTotalGb:F1} GB em uso • {freeGb:F1} GB livres";
        RamSticksChip.Text = s.RamModuleCount > 0
            ? (s.RamTotalSlots > 0 ? $"Pentes: {s.RamModuleCount}/{s.RamTotalSlots} ({s.RamModulesSummary})" : $"Pentes: {s.RamModuleCount}")
            : "Pentes: N/D";
        RamSpeedChip.Text = s.RamConfiguredSpeedMhz.HasValue ? $"{s.RamConfiguredSpeedMhz.Value} MHz" : "Velocidade: N/D";

        RamUsageVal.Text = $"{s.RamUsagePercent:F1}%";
        RamUsageChart.AddSample(s.RamUsagePercent);

        if (s.RamTemperatureC.HasValue)
        {
            RamTempVal.Text = $"{s.RamTemperatureC.Value:F1} °C";
            RamTempVal.Foreground = GetTempBrush(s.RamTemperatureC);
            RamTempChart.AddSample(s.RamTemperatureC.Value);
        }
        else
        {
            RamTempVal.Text = "N/D";
            RamTempVal.Foreground = MutedBrush;
            RamTempChart.AddSample(0);
        }

        // --- Disk ---
        DiskModelText.Text = s.DiskName;
        DiskReadChip.Text = $"Leitura: {HardwareSnapshot.FormatRate(s.DiskReadKbPerSec)}";
        DiskWriteChip.Text = $"Escrita: {HardwareSnapshot.FormatRate(s.DiskWriteKbPerSec)}";

        DiskUsageVal.Text = $"{s.DiskUsagePercent:F1}%";
        DiskUsageChart.AddSample(s.DiskUsagePercent);

        if (s.DiskTemperatureC.HasValue)
        {
            DiskTempVal.Text = $"{s.DiskTemperatureC.Value:F1} °C";
            DiskTempVal.Foreground = GetTempBrush(s.DiskTemperatureC);
            DiskTempChart.AddSample(s.DiskTemperatureC.Value);
        }
        else
        {
            DiskTempVal.Text = "N/D";
            DiskTempVal.Foreground = MutedBrush;
            DiskTempChart.AddSample(0);
        }

        DiskThroughputVal.Text = HardwareSnapshot.FormatRate(s.DiskTotalKbPerSec);
        DiskThroughputChart.AddSample(s.DiskTotalKbPerSec);

        // --- Network ---
        NetAdapterText.Text = s.NetworkAdapterName;
        NetLinkChip.Text = $"Uso do link: {s.NetworkUsagePercent:F1}%";

        NetDownVal.Text = $"↓ {HardwareSnapshot.FormatRate(s.NetworkDownloadKbPerSec)}";
        NetDownChart.AddSample(s.NetworkDownloadKbPerSec);

        NetUpVal.Text = $"↑ {HardwareSnapshot.FormatRate(s.NetworkUploadKbPerSec)}";
        NetUpChart.AddSample(s.NetworkUploadKbPerSec);
    }

    private static SolidColorBrush GetTempBrush(double? tempC)
    {
        if (!tempC.HasValue || tempC.Value <= 0 || tempC.Value >= 140)
            return MutedBrush;
        return tempC.Value switch
        {
            >= 82 => HotBrush,
            >= 68 => WarmBrush,
            _ => CoolBrush
        };
    }
}
