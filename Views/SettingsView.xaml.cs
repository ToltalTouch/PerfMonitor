using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PerfMonitor.Helpers;
using PerfMonitor.Models;

namespace PerfMonitor.Views;

public partial class SettingsView : UserControl
{
    private static readonly SolidColorBrush ActiveBg = Freeze(Color.FromRgb(0, 103, 192));
    private static readonly SolidColorBrush ActiveBorder = Freeze(Color.FromRgb(96, 205, 255));
    private static readonly SolidColorBrush InactiveBg = Freeze(Color.FromRgb(50, 50, 50));
    private static readonly SolidColorBrush InactiveBorder = Freeze(Color.FromRgb(66, 66, 66));
    private static readonly SolidColorBrush DefaultFg = Freeze(Color.FromRgb(243, 243, 243));

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private bool _initializing = true;

    public event EventHandler? ToggleOverlayRequested;
    public event EventHandler<int>? RefreshIntervalChanged;
    public event EventHandler<AppThemeMode>? ThemeModeChanged;
    public event EventHandler<double>? ZoomDeltaRequested;
    public event EventHandler? ZoomResetRequested;
    public event EventHandler? RequestAdminElevation;
    public event EventHandler? HideToTrayRequested;

    public SettingsView()
    {
        InitializeComponent();
    }

    public void Initialize(OverlaySettings settings, bool isAdmin)
    {
        _initializing = true;
        DataContext = settings;

        SelectRefreshComboByMs(settings.RefreshIntervalMs);
        SelectThemeCombo(settings.ThemeMode);
        UpdateThemeSubtitle();
        UpdateZoomDisplay(settings.UiZoom);
        UpdateOverlayState(false);

        ThemeManager.ThemeChanged += (_, _) => UpdateThemeSubtitle();

        if (isAdmin)
        {
            AdminStatusTitle.Text = "Executando como Administrador";
            AdminStatusSubtitle.Text = "Todos os sensores de hardware (CPU, GPU, placa-mãe, SSD e portas de fans) estão liberados.";
            SettingsAdminBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            AdminStatusTitle.Text = "Executando como Usuário Padrão";
            AdminStatusSubtitle.Text = "Reinicie como Administrador para liberar temperaturas da CPU/placa-mãe e o controle das portas de fans da placa-mãe.";
            SettingsAdminBtn.Visibility = Visibility.Visible;
        }

        _initializing = false;
    }

    public void UpdateOverlayState(bool isActive)
    {
        if (isActive)
        {
            OverlayBtnLabel.Text = "Janela Suspensa: ON";
            ToggleOverlayBtn.Background = ActiveBg;
            ToggleOverlayBtn.BorderBrush = ActiveBorder;
            ToggleOverlayBtn.Foreground = Brushes.White;
        }
        else
        {
            OverlayBtnLabel.Text = "Janela Suspensa: OFF";
            ToggleOverlayBtn.ClearValue(BackgroundProperty);
            ToggleOverlayBtn.ClearValue(BorderBrushProperty);
            ToggleOverlayBtn.ClearValue(ForegroundProperty);
        }
    }

    private void SelectThemeCombo(AppThemeMode mode)
    {
        ThemeModeCombo.SelectedIndex = mode switch
        {
            AppThemeMode.Dark => 1,
            AppThemeMode.Light => 2,
            _ => 0
        };
    }

    private void UpdateThemeSubtitle()
    {
        string winTheme = ThemeManager.IsWindowsDarkMode() ? "Escuro" : "Claro";
        ThemeModeSubtitle.Text = $"Tema atual do Windows: {winTheme} • Pode ser alterado manualmente ou acompanhado automaticamente";
    }

    private void ThemeModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (ThemeModeCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<AppThemeMode>(item.Tag?.ToString(), out var mode))
        {
            ThemeModeChanged?.Invoke(this, mode);
        }
    }

    public void UpdateZoomDisplay(double zoom)
    {
        ZoomValueBtn.Content = $"{Math.Round(zoom * 100):F0}%";
    }

    private void SelectRefreshComboByMs(int ms)
    {
        for (int i = 0; i < RefreshRateCombo.Items.Count; i++)
        {
            if (RefreshRateCombo.Items[i] is ComboBoxItem item &&
                int.TryParse(item.Tag?.ToString(), out int tagMs) &&
                tagMs == ms)
            {
                RefreshRateCombo.SelectedIndex = i;
                return;
            }
        }
    }

    private void ToggleOverlayBtn_Click(object sender, RoutedEventArgs e) =>
        ToggleOverlayRequested?.Invoke(this, EventArgs.Empty);

    private void RefreshRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (RefreshRateCombo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out int ms))
        {
            RefreshIntervalChanged?.Invoke(this, ms);
        }
    }

    private void ZoomInBtn_Click(object sender, RoutedEventArgs e) =>
        ZoomDeltaRequested?.Invoke(this, 0.10);

    private void ZoomOutBtn_Click(object sender, RoutedEventArgs e) =>
        ZoomDeltaRequested?.Invoke(this, -0.10);

    private void ZoomResetBtn_Click(object sender, RoutedEventArgs e) =>
        ZoomResetRequested?.Invoke(this, EventArgs.Empty);

    private void RequestAdminBtn_Click(object sender, RoutedEventArgs e) =>
        RequestAdminElevation?.Invoke(this, EventArgs.Empty);

    private void HideToTrayBtn_Click(object sender, RoutedEventArgs e) =>
        HideToTrayRequested?.Invoke(this, EventArgs.Empty);
}
