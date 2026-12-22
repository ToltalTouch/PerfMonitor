using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using PerfMonitor.Helpers;
using PerfMonitor.Models;
using PerfMonitor.Services;

namespace PerfMonitor.Views;

public partial class SystemCleanerView : UserControl
{
    private readonly SystemCleanerService _cleanerService = new();
    private readonly ObservableCollection<CleanerTaskItem> _tasks = [];
    private readonly ObservableCollection<CleanerLogEntry> _logs = [];

    private CancellationTokenSource? _cts;
    private bool _isBusy;
    private bool _hasAnalyzedOnce;
    private long _sessionFreedBytes;

    public event EventHandler<string>? StatusMessage;
    public event EventHandler? RequestAdminElevation;
    public event EventHandler<(string Title, string Message, string Level)>? NotificationRaised;

    public SystemCleanerView()
    {
        InitializeComponent();

        foreach (var item in SystemCleanerService.CreateDefaultTasks())
            _tasks.Add(item);

        TasksItemsControl.ItemsSource = _tasks;
        LogItemsControl.ItemsSource = _logs;

        AdminNoticeBanner.Visibility = NativeMethods.IsRunningAsAdministrator()
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    public async Task EnsureAnalyzedAsync()
    {
        if (_hasAnalyzedOnce || _isBusy)
            return;

        await RunAnalyzeAsync();
    }

    private async void AnalyzeBtn_Click(object sender, RoutedEventArgs e)
    {
        await RunAnalyzeAsync();
    }

    private async Task RunAnalyzeAsync()
    {
        if (_isBusy) return;

        SetBusy(true, "Analisando arquivos temporários, caches e memória...", indeterminate: true);
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        try
        {
            var snapshotTasks = _tasks.ToList();
            await Task.Run(() => _cleanerService.AnalyzeAll(snapshotTasks, ct), ct);
            _hasAnalyzedOnce = true;
            UpdateSummaryCards();
            StatusMessage?.Invoke(this, $"Análise concluída: {RecoverableSpaceText.Text} recuperáveis.");
        }
        catch (OperationCanceledException)
        {
            AppendLog(new CleanerLogEntry { Prefix = "[AVISO]", Message = "Análise cancelada.", AccentHex = "#D97706" });
        }
        catch (Exception ex)
        {
            AppendLog(new CleanerLogEntry { Prefix = "[ERRO]", Message = $"Erro na análise: {ex.Message}", AccentHex = "#DC2626" });
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false, string.Empty, indeterminate: false);
        }
    }

    private async void CleanNowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        var selected = _tasks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("Marque ao menos um item para limpar.", "Limpeza do Sistema", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        bool includesHeavyKill = selected.Any(t => t.Id == "heavy_processes");
        bool includesRecycle = selected.Any(t => t.Id == "recycle_bin");
        if (includesHeavyKill || includesRecycle)
        {
            var warn = new StringBuilder("Confirmar limpeza dos itens selecionados?\n");
            if (includesRecycle)
                warn.AppendLine("• A Lixeira do Windows será esvaziada permanentemente.");
            if (includesHeavyKill)
                warn.AppendLine("• Processos não-essenciais acima de 512 MB serão encerrados (salve trabalhos abertos!).");

            var confirm = MessageBox.Show(warn.ToString(), "Confirmar Limpeza", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
                return;
        }

        SetBusy(true, "Iniciando limpeza...", indeterminate: false);
        CleanProgressBar.Value = 0;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        try
        {
            var summary = await Task.Run(() => _cleanerService.CleanSelected(
                selected,
                entry => Dispatcher.BeginInvoke(() => AppendLog(entry)),
                (done, total, currentName) => Dispatcher.BeginInvoke(() =>
                {
                    CleanProgressBar.Maximum = Math.Max(1, total);
                    CleanProgressBar.Value = done;
                    ProgressText.Text = done < total
                        ? $"Limpando ({done + 1}/{total}): {currentName}"
                        : "Limpeza finalizada!";
                }),
                ct), ct);

            _sessionFreedBytes += summary.TotalDiskFreedBytes;
            FreedSessionText.Text = CleanerTaskItem.FormatBytes(_sessionFreedBytes);
            UpdateSummaryCards();

            string msg = $"{CleanerTaskItem.FormatBytes(summary.TotalDiskFreedBytes)} liberados ({summary.TotalFilesRemoved:N0} arquivo(s))";
            if (summary.RamFreedBytes > 0)
                msg += $" • RAM: {CleanerTaskItem.FormatBytes(summary.RamFreedBytes)}";

            StatusMessage?.Invoke(this, $"Limpeza concluída: {msg}");
            NotificationRaised?.Invoke(this, ("Limpeza concluída", msg, "ok"));
        }
        catch (OperationCanceledException)
        {
            AppendLog(new CleanerLogEntry { Prefix = "[AVISO]", Message = "Limpeza cancelada pelo usuário.", AccentHex = "#D97706" });
            StatusMessage?.Invoke(this, "Limpeza cancelada.");
        }
        catch (Exception ex)
        {
            AppendLog(new CleanerLogEntry { Prefix = "[ERRO]", Message = ex.Message, AccentHex = "#DC2626" });
            StatusMessage?.Invoke(this, $"Erro na limpeza: {ex.Message}");
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false, string.Empty, indeterminate: false);
        }
    }

    private void SafePresetBtn_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tasks)
            t.IsSelected = t.IsSafeDefault;
        UpdateSummaryCards();
    }

    private void SelectAllBtn_Click(object sender, RoutedEventArgs e)
    {
        bool anyUnchecked = _tasks.Any(t => !t.IsSelected);
        foreach (var t in _tasks)
            t.IsSelected = anyUnchecked;
        UpdateSummaryCards();
    }

    private void TaskCheck_Changed(object sender, RoutedEventArgs e)
    {
        UpdateSummaryCards();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
    }

    private void CopyLogBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_logs.Count == 0) return;
        var sb = new StringBuilder();
        foreach (var l in _logs)
            sb.AppendLine($"[{l.TimeText}] {l.Prefix} {l.Message}");
        Clipboard.SetText(sb.ToString());
        StatusMessage?.Invoke(this, "Log da limpeza copiado.");
    }

    private void ClearLogBtn_Click(object sender, RoutedEventArgs e)
    {
        _logs.Clear();
    }

    private void RequestAdminBtn_Click(object sender, RoutedEventArgs e)
    {
        RequestAdminElevation?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSummaryCards()
    {
        long selectedBytes = _tasks
            .Where(t => t.IsSelected && t.Id != "standby_ram" && t.Id != "heavy_processes")
            .Sum(t => t.EstimatedBytes);

        int selectedFiles = _tasks
            .Where(t => t.IsSelected && t.Id != "event_logs" && t.Id != "heavy_processes")
            .Sum(t => t.EstimatedItems);

        RecoverableSpaceText.Text = CleanerTaskItem.FormatBytes(selectedBytes);
        FilesFoundText.Text = selectedFiles.ToString("N0");
    }

    private void AppendLog(CleanerLogEntry entry)
    {
        _logs.Add(entry);
        while (_logs.Count > 250)
            _logs.RemoveAt(0);
        LogScrollViewer.ScrollToEnd();
    }

    private void SetBusy(bool busy, string statusText, bool indeterminate)
    {
        _isBusy = busy;
        AnalyzeBtn.IsEnabled = !busy;
        CleanNowBtn.IsEnabled = !busy;
        SafePresetBtn.IsEnabled = !busy;
        SelectAllBtn.IsEnabled = !busy;

        ProgressBanner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ProgressText.Text = statusText;
        CleanProgressBar.IsIndeterminate = indeterminate;
    }
}
