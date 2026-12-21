using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using PerfMonitor.Models;
using PerfMonitor.Services;

namespace PerfMonitor.Views;

public partial class DriversView : UserControl
{
    private readonly DriverManagerService _driverService = new();
    private readonly ObservableCollection<AvailableDriverUpdate> _availableUpdates = [];
    private List<InstalledDriverInfo> _allInstalledDrivers = [];
    private string _activeCategory = "Todos";
    private bool _loadedOnce;
    private bool _isBusy;

    public event EventHandler? RequestAdminElevation;
    public event EventHandler<string>? StatusMessage;

    public DriversView()
    {
        InitializeComponent();
        AvailableUpdatesList.ItemsSource = _availableUpdates;

        AdminNoticeBanner.Visibility = _driverService.IsAdministrator
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    public async Task EnsureLoadedAsync()
    {
        if (_loadedOnce || _isBusy)
            return;

        _loadedOnce = true;
        await ReloadInstalledDriversAsync();
    }

    private async Task ReloadInstalledDriversAsync()
    {
        DriversCountBadge.Text = "Carregando...";
        try
        {
            var (drivers, portals) = await Task.Run(() =>
            {
                var d = _driverService.CollectInstalledDrivers();
                var p = _driverService.DetectVendorPortals();
                return (d, p);
            });

            _allInstalledDrivers = drivers;
            VendorPortalsList.ItemsSource = portals;
            VendorPortalsRow.Visibility = portals.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            ApplyInstalledDriversFilter();
        }
        catch (Exception ex)
        {
            DriversCountBadge.Text = "Erro ao ler drivers";
            StatusMessage?.Invoke(this, $"Erro ao listar drivers instalados: {ex.Message}");
        }
    }

    private void ApplyInstalledDriversFilter()
    {
        string query = DriverSearchBox.Text.Trim();
        IEnumerable<InstalledDriverInfo> filtered = _allInstalledDrivers;

        if (!string.Equals(_activeCategory, "Todos", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(d => string.Equals(d.Category, _activeCategory, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(d =>
                d.DeviceName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.Manufacturer.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.Version.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.Category.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        var list = filtered.ToList();
        InstalledDriversGrid.ItemsSource = list;
        DriversCountBadge.Text = list.Count == _allInstalledDrivers.Count
            ? $"{_allInstalledDrivers.Count} drivers instalados"
            : $"{list.Count} de {_allInstalledDrivers.Count} drivers";
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _isBusy = busy;
        BusyBanner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (!string.IsNullOrWhiteSpace(message))
            BusyStatusText.Text = message;

        CheckUpdatesBtn.IsEnabled = !busy;
        RefreshInstalledBtn.IsEnabled = !busy;
        UpdateInstallButtonState();
    }

    private void UpdateInstallButtonState()
    {
        InstallSelectedBtn.IsEnabled = !_isBusy && _availableUpdates.Any(u => u.IsSelected);
    }

    private async void CheckUpdatesBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        SetBusy(true, "Conectando aos servidores do Windows Update para verificar drivers...");
        UpdatesResultSummary.Text = "Verificando...";

        var progress = new Progress<string>(msg => BusyStatusText.Text = msg);

        try
        {
            var (updates, error) = await Task.Run(() => _driverService.SearchDriverUpdates(progress));

            _availableUpdates.Clear();
            foreach (var u in updates)
                _availableUpdates.Add(u);

            if (!string.IsNullOrWhiteSpace(error))
            {
                UpdatesResultSummary.Text = error;
                StatusMessage?.Invoke(this, error);
            }
            else if (updates.Count == 0)
            {
                UpdatesResultSummary.Text = "Nenhum driver pendente no Windows Update — tudo atualizado!";
                StatusMessage?.Invoke(this, "Verificação concluída: nenhum driver pendente no Windows Update.");
            }
            else
            {
                UpdatesResultSummary.Text = $"{updates.Count} atualização(ões) oficial(is) de driver encontrada(s)!";
                StatusMessage?.Invoke(this, $"{updates.Count} atualização(ões) de driver disponível(is) para download e instalação.");
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void InstallSelectedBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        var selected = _availableUpdates.Where(u => u.IsSelected).ToList();
        if (selected.Count == 0)
            return;

        if (!_driverService.IsAdministrator)
        {
            var ask = MessageBox.Show(
                "Para baixar e instalar drivers automaticamente pelo Windows Update, o PerfMonitor precisa estar em Modo Administrador.\n\nDeseja reiniciar como Administrador agora?",
                "Modo Administrador Necessário",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (ask == MessageBoxResult.Yes)
                RequestAdminElevation?.Invoke(this, EventArgs.Empty);
            return;
        }

        var confirm = MessageBox.Show(
            $"Deseja baixar e instalar {selected.Count} atualização(ões) oficial(is) de driver selecionada(s)?\n\nDurante a instalação de drivers de vídeo ou rede, a tela ou a conexão pode piscar brevemente.",
            "Confirmar Instalação de Drivers",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        SetBusy(true, $"Iniciando download de {selected.Count} driver(s)...");
        var progress = new Progress<string>(msg => BusyStatusText.Text = msg);

        try
        {
            var summary = await Task.Run(() => _driverService.DownloadAndInstallUpdates(selected, progress));
            UpdatesResultSummary.Text = summary.Message;
            StatusMessage?.Invoke(this, summary.Message);

            if (summary.SucceededCount > 0)
            {
                await ReloadInstalledDriversAsync();
            }

            if (summary.RebootRequired)
            {
                MessageBox.Show(
                    "Os drivers foram instalados, mas o Windows requer uma reinicialização para concluir a atualização.",
                    "Reinicialização Necessária",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void RefreshInstalledBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        await ReloadInstalledDriversAsync();
        StatusMessage?.Invoke(this, $"Lista atualizada: {_allInstalledDrivers.Count} drivers instalados.");
    }

    private void UpdateSelection_Changed(object sender, RoutedEventArgs e)
    {
        UpdateInstallButtonState();
    }

    private void CategoryFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is RadioButton rb && rb.Tag is string cat)
        {
            _activeCategory = cat;
            ApplyInstalledDriversFilter();
        }
    }

    private void DriverSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        DriverSearchPlaceholder.Visibility = string.IsNullOrEmpty(DriverSearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        ApplyInstalledDriversFilter();
    }

    private void VendorPortalBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url } || string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            StatusMessage?.Invoke(this, $"Abrindo portal oficial: {url}");
        }
        catch (Exception ex)
        {
            StatusMessage?.Invoke(this, $"Não foi possível abrir o link: {ex.Message}");
        }
    }

    private void RequestAdminBtn_Click(object sender, RoutedEventArgs e)
    {
        RequestAdminElevation?.Invoke(this, EventArgs.Empty);
    }
}
