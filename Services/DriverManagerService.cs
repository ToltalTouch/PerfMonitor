using System.Management;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Services;

public sealed class DriverManagerService
{
    private readonly Dictionary<string, object> _cachedComUpdates = [];
    private readonly object _comLock = new();

    public bool IsAdministrator => NativeMethods.IsRunningAsAdministrator();

    /// <summary>
    /// Collects all signed PnP drivers currently installed on Windows via WMI.
    /// </summary>
    public List<InstalledDriverInfo> CollectInstalledDrivers()
    {
        var list = new List<InstalledDriverInfo>(128);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceName, FriendlyName, Manufacturer, DriverVersion, DriverDate, DeviceClass, InfName, IsSigned FROM Win32_PnPSignedDriver");

            foreach (var obj in searcher.Get())
            {
                string? name = Clean(obj["FriendlyName"]) ?? Clean(obj["DeviceName"]);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                string version = Clean(obj["DriverVersion"]) ?? "N/D";
                string manufacturer = Clean(obj["Manufacturer"]) ?? "N/D";
                string rawClass = Clean(obj["DeviceClass"]) ?? string.Empty;
                string category = MapCategory(rawClass, name);
                string inf = Clean(obj["InfName"]) ?? string.Empty;
                bool isSigned = obj["IsSigned"] is bool b && b;

                DateTime? dt = ParseWmiDate(obj["DriverDate"]?.ToString());
                string dateText = dt.HasValue ? dt.Value.ToString("dd/MM/yyyy") : "N/D";

                string dedupeKey = $"{name}|{version}|{inf}";
                if (!seen.Add(dedupeKey))
                    continue;

                list.Add(new InstalledDriverInfo
                {
                    DeviceName = name,
                    Category = category,
                    RawClass = rawClass,
                    Manufacturer = manufacturer,
                    Version = version,
                    DriverDate = dt,
                    DriverDateText = dateText,
                    InfName = inf,
                    IsSigned = isSigned
                });
            }
        }
        catch { }

        return list
            .OrderBy(d => GetCategoryPriority(d.Category))
            .ThenBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Detects official vendor driver download portals based on installed GPU and Motherboard.
    /// </summary>
    public List<VendorPortalLink> DetectVendorPortals()
    {
        var links = new List<VendorPortalLink>();
        var addedUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddLink(string label, string subtitle, string url, string accentHex)
        {
            if (addedUrls.Add(url))
            {
                links.Add(new VendorPortalLink
                {
                    Label = label,
                    Subtitle = subtitle,
                    Url = url,
                    AccentHex = accentHex
                });
            }
        }

        // GPUs
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                string name = Clean(obj["Name"]) ?? string.Empty;
                var brand = BrandHelper.DetectGpuBrand(name);
                switch (brand)
                {
                    case HardwareBrand.Nvidia:
                        AddLink("Drivers NVIDIA", name, "https://www.nvidia.com/pt-br/drivers/", "#76B900");
                        break;
                    case HardwareBrand.Amd:
                        AddLink("Drivers AMD Adrenalin", name, "https://www.amd.com/pt/support/download/drivers.html", "#EF4444");
                        break;
                    case HardwareBrand.Intel:
                        AddLink("Drivers Intel Graphics", name, "https://www.intel.com.br/content/www/br/pt/download-center/home.html", "#00A2FF");
                        break;
                }
            }
        }
        catch { }

        // Motherboard
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (var obj in searcher.Get())
            {
                string mfg = Clean(obj["Manufacturer"]) ?? string.Empty;
                string product = Clean(obj["Product"]) ?? "Placa-mãe";
                string combined = $"{mfg} {product}";

                if (combined.Contains("Gigabyte", StringComparison.OrdinalIgnoreCase))
                    AddLink("Suporte Gigabyte", product, "https://www.gigabyte.com/br/Support", "#4CC2FF");
                else if (combined.Contains("ASUS", StringComparison.OrdinalIgnoreCase) || combined.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase))
                    AddLink("Suporte ASUS", product, "https://www.asus.com/br/support/download-center/", "#4CC2FF");
                else if (combined.Contains("MSI", StringComparison.OrdinalIgnoreCase) || combined.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase))
                    AddLink("Suporte MSI", product, "https://br.msi.com/support/download", "#EF4444");
                else if (combined.Contains("ASRock", StringComparison.OrdinalIgnoreCase))
                    AddLink("Suporte ASRock", product, "https://www.asrock.com/support/index.br.asp", "#4CC2FF");
                else if (combined.Contains("Dell", StringComparison.OrdinalIgnoreCase))
                    AddLink("Suporte Dell", product, "https://www.dell.com/support/home/pt-br", "#00A2FF");
                else if (combined.Contains("Lenovo", StringComparison.OrdinalIgnoreCase))
                    AddLink("Suporte Lenovo", product, "https://pcsupport.lenovo.com/br/pt", "#EF4444");
                else if (combined.Contains("HP", StringComparison.OrdinalIgnoreCase) || combined.Contains("Hewlett", StringComparison.OrdinalIgnoreCase))
                    AddLink("Suporte HP", product, "https://support.hp.com/br-pt/drivers", "#00A2FF");
                break;
            }
        }
        catch { }

        return links;
    }

    /// <summary>
    /// Searches Windows Update Agent (WUA COM) for available official WHQL Driver updates.
    /// </summary>
    public (List<AvailableDriverUpdate> Updates, string? Error) SearchDriverUpdates(IProgress<string>? progress = null)
    {
        var results = new List<AvailableDriverUpdate>();

        try
        {
            progress?.Report("Conectando ao serviço Windows Update...");
            Type? sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (sessionType is null)
                return (results, "API do Windows Update (Microsoft.Update.Session) não está disponível neste sistema.");

            dynamic session = Activator.CreateInstance(sessionType)!;
            session.ClientApplicationID = "PerfMonitor Driver Manager";

            dynamic searcher = session.CreateUpdateSearcher();
            searcher.Online = true;

            progress?.Report("Buscando drivers oficiais disponíveis nos servidores da Microsoft (pode levar alguns segundos)...");
            dynamic searchResult = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");

            lock (_comLock)
            {
                _cachedComUpdates.Clear();

                int count = (int)searchResult.Updates.Count;
                for (int i = 0; i < count; i++)
                {
                    dynamic upd = searchResult.Updates.Item(i);
                    string id = (string)upd.Identity.UpdateID;
                    string title = (string)upd.Title;

                    string drvClass = TryReadDynamicString(() => (string)upd.DriverClass, "Driver");
                    string drvMfg = TryReadDynamicString(() => (string)upd.DriverManufacturer, string.Empty);
                    if (string.IsNullOrWhiteSpace(drvMfg))
                        drvMfg = TryReadDynamicString(() => (string)upd.DriverProvider, "Microsoft / Fabricante");

                    string dateText = "N/D";
                    try
                    {
                        DateTime dt = (DateTime)upd.DriverVerDate;
                        if (dt.Year > 1990)
                            dateText = dt.ToString("dd/MM/yyyy");
                    }
                    catch { }

                    long sizeBytes = 0;
                    try { sizeBytes = Convert.ToInt64(upd.MaxDownloadSize); } catch { }

                    bool isDownloaded = false;
                    try { isDownloaded = (bool)upd.IsDownloaded; } catch { }

                    bool rebootReq = false;
                    try { rebootReq = (bool)upd.RebootRequired; } catch { }

                    _cachedComUpdates[id] = (object)upd;

                    results.Add(new AvailableDriverUpdate
                    {
                        UpdateId = id,
                        Title = title,
                        DriverClass = MapCategory(drvClass, title),
                        Manufacturer = drvMfg,
                        DriverDateText = dateText,
                        SizeBytes = sizeBytes,
                        IsDownloaded = isDownloaded,
                        RebootRequired = rebootReq,
                        Status = isDownloaded ? "Baixado (pronto para instalar)" : "Disponível"
                    });
                }
            }

            return (results, null);
        }
        catch (Exception ex)
        {
            return (results, $"Não foi possível consultar o Windows Update: {ex.Message}");
        }
    }

    /// <summary>
    /// Downloads and installs the selected driver updates using official Windows Update Agent API.
    /// </summary>
    public DriverInstallSummary DownloadAndInstallUpdates(
        IReadOnlyList<AvailableDriverUpdate> selectedUpdates,
        IProgress<string>? progress = null)
    {
        var summary = new DriverInstallSummary();

        if (selectedUpdates.Count == 0)
        {
            summary.Message = "Nenhum driver selecionado para instalação.";
            return summary;
        }

        if (!IsAdministrator)
        {
            summary.FailedCount = selectedUpdates.Count;
            summary.Message = "É necessário executar o PerfMonitor em Modo Admin para baixar e instalar drivers.";
            return summary;
        }

        try
        {
            Type? sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
            Type? collType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
            if (sessionType is null || collType is null)
            {
                summary.FailedCount = selectedUpdates.Count;
                summary.Message = "API do Windows Update indisponível.";
                return summary;
            }

            dynamic session = Activator.CreateInstance(sessionType)!;
            session.ClientApplicationID = "PerfMonitor Driver Manager";

            dynamic toDownload = Activator.CreateInstance(collType)!;
            dynamic toInstall = Activator.CreateInstance(collType)!;
            var matchedList = new List<AvailableDriverUpdate>();

            lock (_comLock)
            {
                foreach (var item in selectedUpdates)
                {
                    if (!_cachedComUpdates.TryGetValue(item.UpdateId, out object? comObj))
                    {
                        item.Status = "Expirado — clique em Verificar novamente";
                        summary.FailedCount++;
                        continue;
                    }

                    dynamic upd = comObj;
                    try
                    {
                        if (!(bool)upd.EulaAccepted)
                            upd.AcceptEula();
                    }
                    catch { }

                    if (!(bool)upd.IsDownloaded)
                    {
                        toDownload.Add(upd);
                        item.Status = "Baixando...";
                    }

                    toInstall.Add(upd);
                    matchedList.Add(item);
                }
            }

            if (matchedList.Count == 0)
            {
                summary.Message = "Nenhum driver válido encontrado na fila. Faça uma nova verificação.";
                return summary;
            }

            // Step 1: Download
            if ((int)toDownload.Count > 0)
            {
                progress?.Report($"Baixando {(int)toDownload.Count} driver(s) oficial(is) do Windows Update...");
                dynamic downloader = session.CreateUpdateDownloader();
                downloader.Updates = toDownload;
                dynamic dlResult = downloader.Download();

                int dlCode = (int)dlResult.ResultCode;
                if (dlCode == 4 || dlCode == 5) // Failed or Aborted
                {
                    foreach (var item in matchedList)
                        item.Status = "Falha no download";
                    summary.FailedCount = matchedList.Count;
                    summary.Message = "O download dos drivers falhou ou foi cancelado pelo Windows Update.";
                    return summary;
                }

                foreach (var item in matchedList)
                {
                    item.IsDownloaded = true;
                    item.Status = "Instalando...";
                }
            }

            // Step 2: Install
            progress?.Report($"Instalando {matchedList.Count} driver(s)...");
            dynamic installer = session.CreateUpdateInstaller();
            installer.Updates = toInstall;
            dynamic instResult = installer.Install();

            bool rebootRequired = false;
            try { rebootRequired = (bool)instResult.RebootRequired; } catch { }
            summary.RebootRequired = rebootRequired;

            for (int i = 0; i < matchedList.Count; i++)
            {
                int itemCode = 0;
                try { itemCode = (int)instResult.GetUpdateResult(i).ResultCode; } catch { }

                if (itemCode is 2 or 3) // Succeeded / SucceededWithErrors
                {
                    summary.SucceededCount++;
                    matchedList[i].Status = rebootRequired ? "Instalado (reinicie o PC)" : "Instalado com sucesso";
                    matchedList[i].IsSelected = false;
                }
                else
                {
                    summary.FailedCount++;
                    matchedList[i].Status = $"Falha na instalação (código {itemCode})";
                }
            }

            summary.Message = summary.RebootRequired
                ? $"Concluído: {summary.SucceededCount} instalado(s), {summary.FailedCount} falha(s). Reinicie o computador para concluir."
                : $"Concluído: {summary.SucceededCount} driver(s) instalado(s) com sucesso ({summary.FailedCount} falha(s)).";

            return summary;
        }
        catch (Exception ex)
        {
            summary.FailedCount = selectedUpdates.Count;
            summary.Message = $"Erro ao baixar/instalar drivers: {ex.Message}";
            return summary;
        }
    }

    private static string TryReadDynamicString(Func<string> getter, string fallback)
    {
        try
        {
            string val = getter();
            return string.IsNullOrWhiteSpace(val) ? fallback : val.Trim();
        }
        catch
        {
            return fallback;
        }
    }

    private static string? Clean(object? val)
    {
        string? s = val?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static DateTime? ParseWmiDate(string? dmtf)
    {
        if (string.IsNullOrWhiteSpace(dmtf) || dmtf.Length < 8)
            return null;
        try
        {
            return ManagementDateTimeConverter.ToDateTime(dmtf);
        }
        catch
        {
            return null;
        }
    }

    private static string MapCategory(string rawClass, string deviceName)
    {
        string cls = rawClass.Trim().ToUpperInvariant();
        if (cls is "DISPLAY") return "Vídeo";
        if (cls is "NET") return "Rede";
        if (cls is "MEDIA" or "AUDIOENDPOINT" or "SOUND") return "Áudio";
        if (cls is "DISKDRIVE" or "SCSIADAPTER" or "HDC" or "STORAGE" or "VOLUME") return "Armazenamento";
        if (cls is "SYSTEM" or "PROCESSOR" or "FIRMWARE") return "Sistema / Chipset";
        if (cls is "USB" or "HIDCLASS" or "KEYBOARD" or "MOUSE" or "BLUETOOTH") return "USB / Periféricos";
        if (cls is "MONITOR") return "Monitor";

        if (deviceName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Contains("Graphics", StringComparison.OrdinalIgnoreCase))
            return "Vídeo";

        return "Outros";
    }

    private static int GetCategoryPriority(string category) => category switch
    {
        "Vídeo" => 0,
        "Rede" => 1,
        "Áudio" => 2,
        "Armazenamento" => 3,
        "Sistema / Chipset" => 4,
        "Monitor" => 5,
        "USB / Periféricos" => 6,
        _ => 7
    };
}
