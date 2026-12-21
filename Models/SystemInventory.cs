using System.Text;
using PerfMonitor.Helpers;

namespace PerfMonitor.Models;

public sealed class SpecRow
{
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

public sealed class RamStickSpec
{
    public string Slot { get; init; } = string.Empty;
    public string CapacityText { get; init; } = string.Empty;
    public string SpeedText { get; init; } = string.Empty;
    public string MemoryTypeText { get; init; } = string.Empty;
    public string Manufacturer { get; init; } = string.Empty;
    public string PartNumber { get; init; } = string.Empty;
}

public sealed class GpuSpec
{
    public string Model { get; init; } = string.Empty;
    public string Manufacturer { get; init; } = string.Empty;
    public string VramText { get; init; } = string.Empty;
    public string DriverVersion { get; init; } = string.Empty;
    public string ResolutionText { get; init; } = string.Empty;
    public HardwareBrand Brand { get; init; } = HardwareBrand.Unknown;
    public string BrandColorHex { get; init; } = "#4CD4DD";
}

public sealed class DiskSpec
{
    public string Model { get; init; } = string.Empty;
    public string CapacityText { get; init; } = string.Empty;
    public string InterfaceText { get; init; } = string.Empty;
    public string MediaTypeText { get; init; } = string.Empty;
    public string Firmware { get; init; } = string.Empty;
}

public sealed class NetworkSpec
{
    public string Name { get; init; } = string.Empty;
    public string Manufacturer { get; init; } = string.Empty;
    public string SpeedText { get; init; } = string.Empty;
    public string MacAddress { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
}

public sealed class AudioSpec
{
    public string Name { get; init; } = string.Empty;
    public string Manufacturer { get; init; } = string.Empty;
}

public sealed class MonitorSpec
{
    public string Name { get; init; } = string.Empty;
    public string Manufacturer { get; init; } = string.Empty;
    public string Resolution { get; init; } = string.Empty;
}

public sealed class SystemInventory
{
    public DateTime CollectedAt { get; init; } = DateTime.Now;

    public string CpuModel { get; set; } = "Não identificado";
    public List<SpecRow> CpuRows { get; set; } = [];

    public string MotherboardModel { get; set; } = "Não identificada";
    public List<SpecRow> MotherboardRows { get; set; } = [];

    public string RamSummary { get; set; } = "Não identificada";
    public List<RamStickSpec> RamSticks { get; set; } = [];

    public List<GpuSpec> Gpus { get; set; } = [];
    public List<DiskSpec> Disks { get; set; } = [];
    public List<NetworkSpec> NetworkAdapters { get; set; } = [];
    public List<AudioSpec> AudioDevices { get; set; } = [];
    public List<MonitorSpec> Monitors { get; set; } = [];
    public List<SpecRow> SystemRows { get; set; } = [];

    public string BuildCopyableReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== ESPECIFICAÇÕES DO COMPUTADOR (PerfMonitor) ===");
        sb.AppendLine();

        sb.AppendLine($"[CPU] {CpuModel}");
        foreach (var r in CpuRows)
            sb.AppendLine($"  {r.Label}: {r.Value}");
        sb.AppendLine();

        sb.AppendLine($"[PLACA-MÃE] {MotherboardModel}");
        foreach (var r in MotherboardRows)
            sb.AppendLine($"  {r.Label}: {r.Value}");
        sb.AppendLine();

        sb.AppendLine("[PLACA(S) DE VÍDEO]");
        foreach (var g in Gpus)
            sb.AppendLine($"  • {g.Model} | VRAM: {g.VramText} | Driver: {g.DriverVersion} | {g.ResolutionText}");
        sb.AppendLine();

        sb.AppendLine($"[MEMÓRIA RAM] {RamSummary}");
        foreach (var s in RamSticks)
            sb.AppendLine($"  • {s.Slot}: {s.CapacityText} {s.MemoryTypeText} {s.SpeedText} | {s.Manufacturer} | Modelo: {s.PartNumber}");
        sb.AppendLine();

        sb.AppendLine("[ARMAZENAMENTO]");
        foreach (var d in Disks)
            sb.AppendLine($"  • {d.Model} | {d.CapacityText} | {d.InterfaceText} | {d.MediaTypeText} | FW: {d.Firmware}");
        sb.AppendLine();

        if (Monitors.Count > 0)
        {
            sb.AppendLine("[MONITORES]");
            foreach (var m in Monitors)
                sb.AppendLine($"  • {m.Name} ({m.Manufacturer}) {m.Resolution}".Trim());
            sb.AppendLine();
        }

        if (NetworkAdapters.Count > 0)
        {
            sb.AppendLine("[REDE]");
            foreach (var n in NetworkAdapters)
                sb.AppendLine($"  • {n.Name} | {n.SpeedText} | {n.Status}");
            sb.AppendLine();
        }

        if (AudioDevices.Count > 0)
        {
            sb.AppendLine("[ÁUDIO]");
            foreach (var a in AudioDevices)
                sb.AppendLine($"  • {a.Name} ({a.Manufacturer})");
            sb.AppendLine();
        }

        sb.AppendLine("[SISTEMA]");
        foreach (var r in SystemRows)
            sb.AppendLine($"  {r.Label}: {r.Value}");

        return sb.ToString();
    }
}
