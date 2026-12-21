using System.Windows;
using System.Windows.Controls;
using PerfMonitor.Helpers;
using PerfMonitor.Models;
using PerfMonitor.Services;

namespace PerfMonitor.Views;

public partial class HardwareSpecsView : UserControl
{
    private SystemInventory? _inventory;
    private bool _isLoading;

    public event EventHandler<string>? StatusMessage;

    public HardwareSpecsView()
    {
        InitializeComponent();
    }

    public async Task EnsureLoadedAsync()
    {
        if (_inventory is not null || _isLoading)
            return;

        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        if (_isLoading) return;
        _isLoading = true;
        RefreshSpecsBtn.IsEnabled = false;
        ScanStatusText.Text = "Lendo modelos das peças via WMI/SMBIOS...";

        try
        {
            var inv = await Task.Run(SystemInventoryService.CollectInventory);
            _inventory = inv;
            BindInventory(inv);
            ScanStatusText.Text = $"Inventário atualizado às {inv.CollectedAt:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            ScanStatusText.Text = $"Erro ao coletar peças: {ex.Message}";
        }
        finally
        {
            _isLoading = false;
            RefreshSpecsBtn.IsEnabled = true;
        }
    }

    private void BindInventory(SystemInventory inv)
    {
        var cpuBrand = BrandHelper.DetectCpuBrand(inv.CpuModel);
        var cpuBrush = BrandHelper.CreateFrozenBrush(BrandHelper.GetCpuColor(cpuBrand));
        CpuSpecBrandLogo.Brand = cpuBrand;
        CpuSpecIconGlyph.Visibility = cpuBrand == HardwareBrand.Unknown ? Visibility.Visible : Visibility.Collapsed;
        CpuSpecAccentBar.Background = cpuBrush;
        CpuModelTitle.Foreground = cpuBrush;

        CpuModelTitle.Text = inv.CpuModel;
        CpuRowsList.ItemsSource = inv.CpuRows;

        MotherboardTitle.Text = inv.MotherboardModel;
        MotherboardRowsList.ItemsSource = inv.MotherboardRows;

        GpusList.ItemsSource = inv.Gpus;

        RamSummaryBadge.Text = inv.RamSummary;
        RamSticksList.ItemsSource = inv.RamSticks;

        DisksList.ItemsSource = inv.Disks;
        NetworkList.ItemsSource = inv.NetworkAdapters;
        AudioList.ItemsSource = inv.AudioDevices;
        SystemRowsList.ItemsSource = inv.SystemRows;
        MonitorsList.ItemsSource = inv.Monitors;
    }

    private async void RefreshSpecsBtn_Click(object sender, RoutedEventArgs e)
    {
        await ReloadAsync();
        StatusMessage?.Invoke(this, "Lista de peças do computador atualizada.");
    }

    private void CopyReportBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_inventory is null) return;
        Clipboard.SetText(_inventory.BuildCopyableReport());
        StatusMessage?.Invoke(this, "Resumo completo das peças do computador copiado para a área de transferência!");
    }
}
