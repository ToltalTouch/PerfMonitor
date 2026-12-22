using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PerfMonitor.Helpers;
using PerfMonitor.Models;
using PerfMonitor.Services;
using PerfMonitor.Views;

namespace PerfMonitor;

public partial class MainWindow : Window
{
    private enum ActivePage
    {
        Overview,
        Dashboard,
        Processes,
        Fans,
        Hardware,
        HwMonitor,
        Drivers,
        Cleaner,
        Settings
    }

    private static readonly SolidColorBrush MutedBrushDark = Freeze(Color.FromRgb(166, 166, 166));
    private static readonly SolidColorBrush MutedBrushLight = Freeze(Color.FromRgb(100, 116, 139));
    private static readonly SolidColorBrush HotTempBrushDark = Freeze(Color.FromRgb(255, 118, 118));
    private static readonly SolidColorBrush HotTempBrushLight = Freeze(Color.FromRgb(220, 38, 38));
    private static readonly SolidColorBrush WarmTempBrushDark = Freeze(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush WarmTempBrushLight = Freeze(Color.FromRgb(217, 119, 6));
    private static readonly SolidColorBrush CoolTempBrushDark = Freeze(Color.FromRgb(108, 203, 95));
    private static readonly SolidColorBrush CoolTempBrushLight = Freeze(Color.FromRgb(22, 163, 74));
    private static readonly SolidColorBrush DarkInactiveCardBrush = Freeze(Color.FromRgb(58, 58, 58));
    private static readonly SolidColorBrush LightInactiveCardBrush = Freeze(Color.FromRgb(220, 220, 220));
    private static readonly SolidColorBrush CpuAccentBrush = Freeze(Color.FromRgb(76, 194, 255));
    private static readonly SolidColorBrush GpuAccentBrush = Freeze(Color.FromRgb(0, 183, 195));
    private static readonly SolidColorBrush RamAccentBrush = Freeze(Color.FromRgb(180, 105, 245));
    private static readonly SolidColorBrush DiskAccentBrush = Freeze(Color.FromRgb(108, 203, 95));

    private static SolidColorBrush MutedBrush => ThemeManager.IsDarkActive ? MutedBrushDark : MutedBrushLight;
    private static SolidColorBrush HotTempBrush => ThemeManager.IsDarkActive ? HotTempBrushDark : HotTempBrushLight;
    private static SolidColorBrush WarmTempBrush => ThemeManager.IsDarkActive ? WarmTempBrushDark : WarmTempBrushLight;
    private static SolidColorBrush CoolTempBrush => ThemeManager.IsDarkActive ? CoolTempBrushDark : CoolTempBrushLight;

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private readonly HardwareMonitorService _hardwareService;
    private readonly ProcessMonitorService _processService;
    private readonly OverlaySettings _overlaySettings;
    private readonly DispatcherTimer _updateTimer;
    private readonly BulkProcessCollection _processItems = [];
    private readonly ObservableCollection<AppNotification> _notifications = [];
    private readonly ObservableCollection<QuickSearchItem> _searchResults = [];
    private readonly TrayIconService _trayIconService;
    private DateTime _lastCpuTempAlertUtc = DateTime.MinValue;
    private DateTime _lastGpuTempAlertUtc = DateTime.MinValue;

    private SolidColorBrush _cpuBrandBrush = CpuAccentBrush;
    private SolidColorBrush _gpuBrandBrush = GpuAccentBrush;
    private HardwareBrand _detectedCpuBrand = HardwareBrand.Unknown;
    private HardwareBrand _detectedGpuBrand = HardwareBrand.Unknown;

    private OverlayWindow? _overlayWindow;
    private ComponentFilter _activeFilter = ComponentFilter.Cpu;
    private ActivePage _activePage = ActivePage.Overview;
    private bool _isPolling;
    private bool _forceExit;
    private WindowState _lastNonMinimizedState = WindowState.Normal;
    private string? _selectedProcessKey;
    private HardwareSnapshot? _lastSnapshot;

    // Responsive & collapsible processes state
    private int _currentLayoutMode = -1;
    private bool _processesMinimized;
    private GridLength _savedDashboardHeight = new(1.15, GridUnitType.Star);
    private GridLength _savedProcessesHeight = new(1.0, GridUnitType.Star);

    public MainWindow()
    {
        InitializeComponent();
        AdaptInitialWindowSizeToMonitor();

        _overlaySettings = SettingsService.Load();
        _overlaySettings.PropertyChanged += (_, _) => SettingsService.Save(_overlaySettings);

        ThemeManager.ApplyTheme(_overlaySettings.ThemeMode);
        ThemeManager.ApplyWindowChrome(this);
        TitleBarIcon.Source = ThemeManager.GetCurrentWindowIcon();
        ThemeManager.ThemeChanged += (_, _) =>
        {
            TitleBarIcon.Source = ThemeManager.GetCurrentWindowIcon();
            HighlightActiveCard();
        };

        _trayIconService = new TrayIconService();
        _trayIconService.RestoreRequested += (_, _) => RestoreFromTray();
        _trayIconService.ToggleOverlayRequested += (_, _) => ToggleOverlay();
        _trayIconService.ExitRequested += (_, _) => ExitApplication();

        ApplyZoom(_overlaySettings.UiZoom, save: false);
        ApplySidebarState(_overlaySettings.SidebarCollapsed, save: false);

        _hardwareService = new HardwareMonitorService();
        _processService = new ProcessMonitorService();
        ProcessesGrid.ItemsSource = _processItems;
        NotificationsList.ItemsSource = _notifications;
        GlobalSearchResultsList.ItemsSource = _searchResults;

        _updateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(_overlaySettings.RefreshIntervalMs)
        };
        _updateTimer.Tick += async (_, _) => await RefreshDataAsync();

        // Wire FanControlPage events
        FanControlPage.RequestAdminElevation += (_, _) => RestartAdminBtn_Click(this, new RoutedEventArgs());
        FanControlPage.StatusMessage += (_, msg) =>
        {
            StatusText.Text = msg;
            AddNotification("Controle de Fans", msg, "info");
        };

        // Wire HardwareSpecsPage, HwMonitorCpuZPage & DriversPage events
        HardwareSpecsPage.StatusMessage += (_, msg) => StatusText.Text = msg;
        HwMonitorCpuZPage.StatusMessage += (_, msg) => StatusText.Text = msg;
        DriversPage.StatusMessage += (_, msg) =>
        {
            StatusText.Text = msg;
            if (msg.Contains("disponíve", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("instalad", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("atualizad", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Erro", StringComparison.OrdinalIgnoreCase))
            {
                AddNotification("Drivers", msg, msg.Contains("Erro", StringComparison.OrdinalIgnoreCase) ? "warn" : "info");
            }
        };
        DriversPage.RequestAdminElevation += (_, _) => RestartAdminBtn_Click(this, new RoutedEventArgs());

        // Wire SystemCleanerPage events
        SystemCleanerPage.StatusMessage += (_, msg) => StatusText.Text = msg;
        SystemCleanerPage.RequestAdminElevation += (_, _) => RestartAdminBtn_Click(this, new RoutedEventArgs());
        SystemCleanerPage.NotificationRaised += (_, n) => AddNotification(n.Title, n.Message, n.Level);

        // Wire SettingsPage events
        SettingsPage.Initialize(_overlaySettings, _hardwareService.IsAdministrator);
        SettingsPage.ToggleOverlayRequested += (_, _) => ToggleOverlay();
        SettingsPage.RefreshIntervalChanged += (_, ms) =>
        {
            _overlaySettings.RefreshIntervalMs = ms;
            _updateTimer.Interval = TimeSpan.FromMilliseconds(ms);
            SettingsService.Save(_overlaySettings);
            StatusText.Text = $"Taxa de atualização alterada para {ms / 1000.0:0.0} s.";
        };
        SettingsPage.ThemeModeChanged += (_, mode) =>
        {
            _overlaySettings.ThemeMode = mode;
            ThemeManager.ApplyTheme(mode);
            SettingsService.Save(_overlaySettings);
            string label = mode switch
            {
                AppThemeMode.Dark => "Modo Escuro",
                AppThemeMode.Light => "Modo Claro",
                _ => "Acompanhar o Windows"
            };
            StatusText.Text = $"Tema alterado para: {label}.";
        };
        SettingsPage.ZoomDeltaRequested += (_, delta) => ApplyZoom(_overlaySettings.UiZoom + delta, save: true);
        SettingsPage.ZoomResetRequested += (_, _) => ApplyZoom(1.0, save: true);
        SettingsPage.RequestAdminElevation += (_, _) => RestartAdminBtn_Click(this, new RoutedEventArgs());
        SettingsPage.HideToTrayRequested += (_, _) => HideToTray();

        Title = "PerfMonitor";

        Loaded += async (_, _) =>
        {
            ApplyActivePage(ActivePage.Overview);
            UpdateResponsiveCardLayout(GetLogicalContentWidth());
            HighlightActiveCard();
            StatusText.Text = "Carregando sensores...";
            await Task.Run(() => _hardwareService.Initialize());

            FanControlPage.Initialize(_hardwareService, _overlaySettings);

            StatusText.Text = _hardwareService.IsAdministrator
                ? $"Modo Admin • {FanControlPage.DetectedFanCount} fan(s) detectada(s)."
                : "Ative o Modo Admin em Configurações para liberar todos os sensores e fans.";

            if (_hardwareService.IsAdministrator)
                AddNotification("PerfMonitor iniciado", $"Modo Administrador ativo ({FanControlPage.DetectedFanCount} fan(s) detectada(s)).", "ok");
            else
                AddNotification("Modo padrão", "Ative 'Abrir como Admin' em Configurações para liberar sensores da placa-mãe e fans.", "warn");

            await RefreshDataAsync();
            _updateTimer.Start();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyWindowChrome(this);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowOuterBorder.Padding = new Thickness(7);
            WindowOuterBorder.BorderThickness = new Thickness(0);
            MaximizeIconGlyph.Text = "\uE923";
        }
        else
        {
            WindowOuterBorder.Padding = new Thickness(0);
            WindowOuterBorder.BorderThickness = new Thickness(1);
            MaximizeIconGlyph.Text = "\uE922";
        }

        if (WindowState == WindowState.Minimized)
        {
            if (_overlaySettings.HideToTrayOnMinimize)
                HideToTray();
        }
        else
        {
            _lastNonMinimizedState = WindowState;
        }
    }

    private void TitleMinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void TitleMaxBtn_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void TitleCloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void HideToTray()
    {
        if (WindowState != WindowState.Minimized)
            _lastNonMinimizedState = WindowState;

        ShowInTaskbar = false;
        Hide();
        _trayIconService.ShowHiddenNotification();
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = _lastNonMinimizedState == WindowState.Maximized
                ? WindowState.Maximized
                : WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ExitApplication()
    {
        _forceExit = true;
        Close();
    }

    private void AdaptInitialWindowSizeToMonitor()
    {
        var work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0)
            return;

        double targetWidth = Math.Clamp(work.Width * 0.90, Math.Min(880, work.Width - 20), 1620);
        double targetHeight = Math.Clamp(work.Height * 0.90, Math.Min(600, work.Height - 20), 960);

        Width = targetWidth;
        Height = targetHeight;
        Left = work.Left + Math.Max(0, (work.Width - targetWidth) / 2.0);
        Top = work.Top + Math.Max(0, (work.Height - targetHeight) / 2.0);
    }

    private double GetLogicalContentWidth()
    {
        double zoom = Math.Max(0.5, _overlaySettings?.UiZoom ?? 1.0);
        double sidebarW = _overlaySettings?.SidebarCollapsed == true ? 56.0 : 196.0;
        return Math.Max(320, (ActualWidth / zoom) - sidebarW - 24);
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveCardLayout(GetLogicalContentWidth());
    }

    // --- Sidebar Navigation ---
    private void SidebarToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        ApplySidebarState(!_overlaySettings.SidebarCollapsed, save: true);
    }

    private void ApplySidebarState(bool collapsed, bool save)
    {
        SidebarColumn.Width = new GridLength(collapsed ? 56 : 196);
        Visibility labelVis = collapsed ? Visibility.Collapsed : Visibility.Visible;

        SidebarBrandText.Visibility = labelVis;
        NavOverviewLabel.Visibility = labelVis;
        NavDashboardLabel.Visibility = labelVis;
        NavProcessesLabel.Visibility = labelVis;
        NavFansLabel.Visibility = labelVis;
        NavHardwareLabel.Visibility = labelVis;
        NavHwMonitorLabel.Visibility = labelVis;
        NavDriversLabel.Visibility = labelVis;
        NavCleanerLabel.Visibility = labelVis;
        NavNotificationsLabel.Visibility = labelVis;
        NavSettingsLabel.Visibility = labelVis;

        // Center icons cleanly when collapsed so nothing is ever clipped
        var alignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        var padding = collapsed ? new Thickness(0) : new Thickness(12, 0, 10, 0);

        SidebarToggleBtn.HorizontalContentAlignment = alignment;
        SidebarToggleBtn.Padding = padding;
        NavNotificationsBtn.HorizontalContentAlignment = alignment;
        NavNotificationsBtn.Padding = padding;
        NotificationsPanelHost.Margin = new Thickness(collapsed ? 64 : 204, 0, 0, 50);

        foreach (RadioButton navBtn in new[] { NavOverviewBtn, NavDashboardBtn, NavProcessesBtn, NavFansBtn, NavHardwareBtn, NavHwMonitorBtn, NavDriversBtn, NavCleanerBtn, NavSettingsBtn })
        {
            navBtn.HorizontalContentAlignment = alignment;
            navBtn.Padding = padding;
        }

        if (save)
        {
            _overlaySettings.SidebarCollapsed = collapsed;
            SettingsService.Save(_overlaySettings);
        }

        if (IsLoaded)
            UpdateResponsiveCardLayout(GetLogicalContentWidth());
    }

    private void SidebarNav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is RadioButton rb && rb.Tag is string tag && Enum.TryParse<ActivePage>(tag, out var page))
        {
            ApplyActivePage(page);
        }
    }

    private void ApplyActivePage(ActivePage page)
    {
        // Save overview splitter heights when leaving Overview (if not minimized)
        if (_activePage == ActivePage.Overview && !_processesMinimized &&
            DashboardRow.Height.IsStar && ProcessesRow.Height.IsStar)
        {
            _savedDashboardHeight = DashboardRow.Height;
            _savedProcessesHeight = ProcessesRow.Height;
        }

        _activePage = page;

        // Collapse dedicated secondary rows by default
        DetailedDashboardPage.Visibility = Visibility.Collapsed;
        DetailedDashRow.MinHeight = 0;
        DetailedDashRow.Height = new GridLength(0);

        FanControlPage.Visibility = Visibility.Collapsed;
        FansRow.MinHeight = 0;
        FansRow.Height = new GridLength(0);

        HardwareSpecsPage.Visibility = Visibility.Collapsed;
        HardwareRow.MinHeight = 0;
        HardwareRow.Height = new GridLength(0);

        HwMonitorCpuZPage.Visibility = Visibility.Collapsed;
        HwMonitorRow.MinHeight = 0;
        HwMonitorRow.Height = new GridLength(0);

        DriversPage.Visibility = Visibility.Collapsed;
        DriversRow.MinHeight = 0;
        DriversRow.Height = new GridLength(0);

        SystemCleanerPage.Visibility = Visibility.Collapsed;
        CleanerRow.MinHeight = 0;
        CleanerRow.Height = new GridLength(0);

        SettingsPage.Visibility = Visibility.Collapsed;
        SettingsRow.MinHeight = 0;
        SettingsRow.Height = new GridLength(0);

        switch (page)
        {
            case ActivePage.Overview:
                HeaderPageTitle.Text = "Visão Geral";
                DashboardHintText.Text = "• Clique em um card para rankear processos • Arraste o divisor abaixo para redimensionar";
                ToggleProcessesBtn.Visibility = Visibility.Visible;

                DashboardScrollViewer.Visibility = Visibility.Visible;
                ProcessesCard.Visibility = Visibility.Visible;

                SetChartHeights(78, 72);

                if (_processesMinimized)
                {
                    ProcessesBodyGrid.Visibility = Visibility.Collapsed;
                    MainGridSplitter.Visibility = Visibility.Collapsed;
                    SplitterRow.Height = new GridLength(6);
                    DashboardRow.MinHeight = 110;
                    DashboardRow.Height = new GridLength(1, GridUnitType.Star);
                    ProcessesRow.MinHeight = 42;
                    ProcessesRow.Height = GridLength.Auto;
                }
                else
                {
                    ProcessesBodyGrid.Visibility = Visibility.Visible;
                    MainGridSplitter.Visibility = Visibility.Visible;
                    SplitterRow.Height = new GridLength(12);
                    DashboardRow.MinHeight = 110;
                    ProcessesRow.MinHeight = 110;
                    DashboardRow.Height = _savedDashboardHeight.Value > 0 ? _savedDashboardHeight : new GridLength(1.15, GridUnitType.Star);
                    ProcessesRow.Height = _savedProcessesHeight.Value > 0 ? _savedProcessesHeight : new GridLength(1.0, GridUnitType.Star);
                }
                break;

            case ActivePage.Dashboard:
                HeaderPageTitle.Text = "Dashboard";

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Collapsed;
                DetailedDashboardPage.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 0;
                ProcessesRow.Height = new GridLength(0);
                DetailedDashRow.MinHeight = 110;
                DetailedDashRow.Height = new GridLength(1, GridUnitType.Star);
                break;

            case ActivePage.Processes:
                HeaderPageTitle.Text = "Processos";
                ToggleProcessesBtn.Visibility = Visibility.Collapsed;

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Visible;
                ProcessesBodyGrid.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 110;
                ProcessesRow.Height = new GridLength(1, GridUnitType.Star);
                break;

            case ActivePage.Fans:
                HeaderPageTitle.Text = "Controle de Fans";

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Collapsed;
                FanControlPage.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 0;
                ProcessesRow.Height = new GridLength(0);
                FansRow.MinHeight = 110;
                FansRow.Height = new GridLength(1, GridUnitType.Star);
                break;

            case ActivePage.Hardware:
                HeaderPageTitle.Text = "Peças do PC";

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Collapsed;
                HardwareSpecsPage.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 0;
                ProcessesRow.Height = new GridLength(0);
                HardwareRow.MinHeight = 110;
                HardwareRow.Height = new GridLength(1, GridUnitType.Star);

                _ = HardwareSpecsPage.EnsureLoadedAsync();
                break;

            case ActivePage.HwMonitor:
                HeaderPageTitle.Text = "HWMonitor & CPU-Z";

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Collapsed;
                HwMonitorCpuZPage.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 0;
                ProcessesRow.Height = new GridLength(0);
                HwMonitorRow.MinHeight = 110;
                HwMonitorRow.Height = new GridLength(1, GridUnitType.Star);

                _ = HwMonitorCpuZPage.EnsureCpuZLoadedAsync();
                break;

            case ActivePage.Drivers:
                HeaderPageTitle.Text = "Drivers";

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Collapsed;
                DriversPage.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 0;
                ProcessesRow.Height = new GridLength(0);
                DriversRow.MinHeight = 110;
                DriversRow.Height = new GridLength(1, GridUnitType.Star);

                _ = DriversPage.EnsureLoadedAsync();
                break;

            case ActivePage.Cleaner:
                HeaderPageTitle.Text = "Limpeza do Sistema";

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Collapsed;
                SystemCleanerPage.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 0;
                ProcessesRow.Height = new GridLength(0);
                CleanerRow.MinHeight = 110;
                CleanerRow.Height = new GridLength(1, GridUnitType.Star);

                _ = SystemCleanerPage.EnsureAnalyzedAsync();
                break;

            case ActivePage.Settings:
                HeaderPageTitle.Text = "Configurações";

                DashboardScrollViewer.Visibility = Visibility.Collapsed;
                MainGridSplitter.Visibility = Visibility.Collapsed;
                ProcessesCard.Visibility = Visibility.Collapsed;
                SettingsPage.Visibility = Visibility.Visible;

                DashboardRow.MinHeight = 0;
                DashboardRow.Height = new GridLength(0);
                SplitterRow.Height = new GridLength(0);
                ProcessesRow.MinHeight = 0;
                ProcessesRow.Height = new GridLength(0);
                SettingsRow.MinHeight = 110;
                SettingsRow.Height = new GridLength(1, GridUnitType.Star);
                break;
        }

        UpdateResponsiveCardLayout(GetLogicalContentWidth());

        if (IsLoaded && page is ActivePage.Overview or ActivePage.Processes)
            _ = RefreshDataAsync();
    }

    private void SetChartHeights(double primaryMinHeight, double secondaryMinHeight)
    {
        CpuChart.MinHeight = primaryMinHeight;
        GpuChart.MinHeight = primaryMinHeight;
        RamChart.MinHeight = primaryMinHeight;
        DiskChart.MinHeight = secondaryMinHeight;
        NetChart.MinHeight = secondaryMinHeight;
    }

    // --- Zoom (Ctrl + MouseWheel, Ctrl + / -, Ctrl + 0) ---
    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            return;

        double delta = e.Delta > 0 ? 0.05 : -0.05;
        ApplyZoom(_overlaySettings.UiZoom + delta, save: true);
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (GlobalSearchOverlayLayer.Visibility == Visibility.Visible)
            {
                CloseGlobalSearch();
                e.Handled = true;
                return;
            }
            if (NotificationsOverlayLayer.Visibility == Visibility.Visible)
            {
                NotificationsOverlayLayer.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
        }

        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            return;

        if (e.Key == Key.K)
        {
            GlobalSearchBox.Focus();
            GlobalSearchBox.SelectAll();
            OpenGlobalSearch();
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.OemPlus:
            case Key.Add:
                ApplyZoom(_overlaySettings.UiZoom + 0.10, save: true);
                e.Handled = true;
                break;

            case Key.OemMinus:
            case Key.Subtract:
                ApplyZoom(_overlaySettings.UiZoom - 0.10, save: true);
                e.Handled = true;
                break;

            case Key.D0:
            case Key.NumPad0:
                ApplyZoom(1.0, save: true);
                e.Handled = true;
                break;
        }
    }

    private void ZoomInBtn_Click(object sender, RoutedEventArgs e) =>
        ApplyZoom(_overlaySettings.UiZoom + 0.10, save: true);

    private void ZoomOutBtn_Click(object sender, RoutedEventArgs e) =>
        ApplyZoom(_overlaySettings.UiZoom - 0.10, save: true);

    private void ZoomResetBtn_Click(object sender, RoutedEventArgs e) =>
        ApplyZoom(1.0, save: true);

    private void ApplyZoom(double targetZoom, bool save)
    {
        double clamped = Math.Round(Math.Clamp(targetZoom, 0.70, 1.60), 2);
        RootZoomTransform.ScaleX = clamped;
        RootZoomTransform.ScaleY = clamped;
        ZoomResetBtn.Content = $"{Math.Round(clamped * 100):F0}%";
        SettingsPage.UpdateZoomDisplay(clamped);

        if (save)
        {
            _overlaySettings.UiZoom = clamped;
            SettingsService.Save(_overlaySettings);
        }

        if (IsLoaded)
        {
            UpdateResponsiveCardLayout(GetLogicalContentWidth());
        }
    }

    private void UpdateResponsiveCardLayout(double logicalWidth)
    {
        int mode = logicalWidth switch
        {
            >= 1420 => 3,
            >= 860 => 2,
            >= 620 => 1,
            _ => 0
        };

        if (mode == _currentLayoutMode)
            return;

        _currentLayoutMode = mode;
        CardsHostGrid.ColumnDefinitions.Clear();
        CardsHostGrid.RowDefinitions.Clear();

        switch (mode)
        {
            case 3:
                for (int i = 0; i < 5; i++)
                    CardsHostGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                CardsHostGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                PlaceCard(CpuCard, 0, 0, 1);
                PlaceCard(GpuCard, 0, 1, 1);
                PlaceCard(RamCard, 0, 2, 1);
                PlaceCard(DiskCard, 0, 3, 1);
                PlaceCard(NetCard, 0, 4, 1);
                break;

            case 2:
                for (int i = 0; i < 6; i++)
                    CardsHostGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                CardsHostGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                CardsHostGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                PlaceCard(CpuCard, 0, 0, 2);
                PlaceCard(GpuCard, 0, 2, 2);
                PlaceCard(RamCard, 0, 4, 2);
                PlaceCard(DiskCard, 1, 0, 3);
                PlaceCard(NetCard, 1, 3, 3);
                break;

            case 1:
                for (int i = 0; i < 2; i++)
                    CardsHostGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                for (int r = 0; r < 3; r++)
                    CardsHostGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                PlaceCard(CpuCard, 0, 0, 1);
                PlaceCard(GpuCard, 0, 1, 1);
                PlaceCard(RamCard, 1, 0, 1);
                PlaceCard(DiskCard, 1, 1, 1);
                PlaceCard(NetCard, 2, 0, 2);
                break;

            default:
                CardsHostGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                for (int r = 0; r < 5; r++)
                    CardsHostGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                PlaceCard(CpuCard, 0, 0, 1);
                PlaceCard(GpuCard, 1, 0, 1);
                PlaceCard(RamCard, 2, 0, 1);
                PlaceCard(DiskCard, 3, 0, 1);
                PlaceCard(NetCard, 4, 0, 1);
                break;
        }
    }

    private static void PlaceCard(UIElement card, int row, int col, int colSpan)
    {
        Grid.SetRow(card, row);
        Grid.SetColumn(card, col);
        Grid.SetColumnSpan(card, colSpan);
    }

    private void ToggleProcessesBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activePage != ActivePage.Overview) return;

        if (!_processesMinimized)
        {
            _savedDashboardHeight = DashboardRow.Height;
            _savedProcessesHeight = ProcessesRow.Height;

            ProcessesBodyGrid.Visibility = Visibility.Collapsed;
            MainGridSplitter.Visibility = Visibility.Collapsed;
            SplitterRow.Height = new GridLength(6);

            ProcessesRow.MinHeight = 42;
            ProcessesRow.Height = GridLength.Auto;
            DashboardRow.Height = new GridLength(1, GridUnitType.Star);

            ToggleProcessesIcon.Text = "\uE70E";
            ToggleProcessesLabel.Text = "Expandir Processos";
            _processesMinimized = true;
        }
        else
        {
            ProcessesBodyGrid.Visibility = Visibility.Visible;
            MainGridSplitter.Visibility = Visibility.Visible;
            SplitterRow.Height = new GridLength(12);

            ProcessesRow.MinHeight = 110;
            DashboardRow.Height = _savedDashboardHeight.Value > 0 ? _savedDashboardHeight : new GridLength(1.15, GridUnitType.Star);
            ProcessesRow.Height = _savedProcessesHeight.Value > 0 ? _savedProcessesHeight : new GridLength(1.0, GridUnitType.Star);

            ToggleProcessesIcon.Text = "\uE70D";
            ToggleProcessesLabel.Text = "Minimizar Processos";
            _processesMinimized = false;
        }
    }

    private async Task RefreshDataAsync()
    {
        if (_isPolling) return;
        _isPolling = true;

        try
        {
            ComponentFilter filter = _activeFilter;
            string search = SearchBox.Text;
            bool groupByApp = GroupByAppCheck.IsChecked == true;
            bool needProcesses = _activePage is ActivePage.Overview or ActivePage.Processes;

            var (snapshot, processes, fanTelemetry, allSensors) = await Task.Run(() =>
            {
                var procs = needProcesses
                    ? _processService.CollectProcesses(filter, search, groupByApp)
                    : null;
                var hw = _hardwareService.CollectSnapshot(_processService.LastTotalGpuUsagePercent);
                var fans = _hardwareService.ReadFanTelemetry();
                var sensors = _hardwareService.ReadAllSensors();
                return (hw, procs, fans, sensors);
            });

            _lastSnapshot = snapshot;
            UpdateHardwareUi(snapshot);
            DetailedDashboardPage.UpdateMetrics(snapshot);
            FanControlPage.UpdateLiveTelemetry(snapshot, fanTelemetry);
            HwMonitorCpuZPage.UpdateLiveData(snapshot, allSensors);

            if (processes is not null)
                UpdateProcessesGrid(processes);

            if (_overlayWindow is { IsVisible: true })
                _overlayWindow.UpdateMetrics(snapshot);

            string cpuTempStr = snapshot.CpuTemperatureC.HasValue ? $" {snapshot.CpuTemperatureC.Value:F0}°C" : "";
            string gpuTempStr = snapshot.GpuTemperatureC.HasValue ? $" {snapshot.GpuTemperatureC.Value:F0}°C" : "";
            _trayIconService.UpdateTooltip(
                $"PerfMonitor | CPU {snapshot.CpuUsagePercent:F0}%{cpuTempStr} • GPU {snapshot.GpuUsagePercent:F0}%{gpuTempStr} • RAM {snapshot.RamUsagePercent:F0}%");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Aviso durante atualização: {ex.Message}";
        }
        finally
        {
            _isPolling = false;
        }
    }

    private void NavNotificationsBtn_Click(object sender, RoutedEventArgs e)
    {
        bool open = NotificationsOverlayLayer.Visibility != Visibility.Visible;
        NotificationsOverlayLayer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
            NotifUnreadDot.Visibility = Visibility.Collapsed;
    }

    private void NotificationsBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        NotificationsOverlayLayer.Visibility = Visibility.Collapsed;
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (NotificationsOverlayLayer.Visibility == Visibility.Visible)
            NotificationsOverlayLayer.Visibility = Visibility.Collapsed;
        if (GlobalSearchOverlayLayer.Visibility == Visibility.Visible)
            CloseGlobalSearch();
    }

    // --- VS Code-Style Global Title Bar Search ---

    private void GlobalSearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        OpenGlobalSearch();
    }

    private void GlobalSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool hasText = !string.IsNullOrEmpty(GlobalSearchBox.Text);
        GlobalSearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        GlobalSearchClearBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        PopulateGlobalSearchResults(GlobalSearchBox.Text);
        if (GlobalSearchBox.IsFocused)
            GlobalSearchOverlayLayer.Visibility = Visibility.Visible;
    }

    private void GlobalSearchClearBtn_Click(object sender, RoutedEventArgs e)
    {
        GlobalSearchBox.Text = string.Empty;
        GlobalSearchBox.Focus();
    }

    private void GlobalSearchBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        CloseGlobalSearch();
    }

    private void OpenGlobalSearch()
    {
        NotificationsOverlayLayer.Visibility = Visibility.Collapsed;
        PopulateGlobalSearchResults(GlobalSearchBox.Text);
        GlobalSearchOverlayLayer.Visibility = Visibility.Visible;
    }

    private void CloseGlobalSearch()
    {
        GlobalSearchOverlayLayer.Visibility = Visibility.Collapsed;
        Keyboard.ClearFocus();
    }

    private void GlobalSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            GlobalSearchBox.Text = string.Empty;
            CloseGlobalSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _searchResults.Count > 0)
        {
            int next = Math.Min(_searchResults.Count - 1, GlobalSearchResultsList.SelectedIndex + 1);
            GlobalSearchResultsList.SelectedIndex = next;
            GlobalSearchResultsList.ScrollIntoView(GlobalSearchResultsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && _searchResults.Count > 0)
        {
            int prev = Math.Max(0, GlobalSearchResultsList.SelectedIndex - 1);
            GlobalSearchResultsList.SelectedIndex = prev;
            GlobalSearchResultsList.ScrollIntoView(GlobalSearchResultsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (GlobalSearchResultsList.SelectedItem is QuickSearchItem selected)
                ExecuteQuickSearchItem(selected);
            else if (_searchResults.Count > 0)
                ExecuteQuickSearchItem(_searchResults[0]);
            e.Handled = true;
        }
    }

    private void GlobalSearchResultsList_Click(object sender, MouseButtonEventArgs e)
    {
        if (GlobalSearchResultsList.SelectedItem is QuickSearchItem item)
            ExecuteQuickSearchItem(item);
    }

    private void PopulateGlobalSearchResults(string rawQuery)
    {
        string q = (rawQuery ?? string.Empty).Trim();
        _searchResults.Clear();

        var catalog = new List<QuickSearchItem>
        {
            new() { Title = "Visão Geral", Subtitle = "Dashboard e processos na mesma tela", Category = "Página", AccentHex = "#0078D4", ActionKind = "page", ActionTarget = "Overview" },
            new() { Title = "Dashboard", Subtitle = "Gráficos separados de CPU, GPU, RAM, Disco e Rede", Category = "Página", AccentHex = "#0284C7", ActionKind = "page", ActionTarget = "Dashboard" },
            new() { Title = "Processos", Subtitle = "Lista de aplicativos e ranking por consumo", Category = "Página", AccentHex = "#7C3AED", ActionKind = "page", ActionTarget = "Processes" },
            new() { Title = "Controle de Fans", Subtitle = "Ventoinhas da placa-mãe e GPU (manual e curva)", Category = "Página", AccentHex = "#0D9488", ActionKind = "page", ActionTarget = "Fans" },
            new() { Title = "Peças do PC", Subtitle = "Modelos de CPU, GPU, placa-mãe, RAM, SSD e monitores", Category = "Página", AccentHex = "#16A34A", ActionKind = "page", ActionTarget = "Hardware" },
            new() { Title = "HWMonitor & CPU-Z", Subtitle = "Sensores Mín/Máx, caches, instruções e SPD", Category = "Página", AccentHex = "#2563EB", ActionKind = "page", ActionTarget = "HwMonitor" },
            new() { Title = "Drivers", Subtitle = "Verificar, baixar e instalar atualizações oficiais", Category = "Página", AccentHex = "#D97706", ActionKind = "page", ActionTarget = "Drivers" },
            new() { Title = "Limpeza do Sistema", Subtitle = "TEMP, navegadores, shaders, Prefetch, lixeira e RAM", Category = "Página", AccentHex = "#E11D48", ActionKind = "page", ActionTarget = "Cleaner" },
            new() { Title = "Configurações", Subtitle = "Tema, janela suspensa, bandeja e Modo Admin", Category = "Página", AccentHex = "#64748B", ActionKind = "page", ActionTarget = "Settings" },
            new() { Title = "Alternar Janela Suspensa", Subtitle = "Exibir ou ocultar overlay sobre outras janelas", Category = "Ação", AccentHex = "#0078D4", ActionKind = "action", ActionTarget = "toggle_overlay" },
            new() { Title = "Esconder na Bandeja", Subtitle = "Ocultar PerfMonitor ao lado do relógio", Category = "Ação", AccentHex = "#0D9488", ActionKind = "action", ActionTarget = "hide_tray" },
            new() { Title = "Alternar Modo Claro / Escuro", Subtitle = "Trocar tema da interface imediatamente", Category = "Ação", AccentHex = "#7C3AED", ActionKind = "action", ActionTarget = "toggle_theme" },
            new() { Title = "Restaurar Zoom (100%)", Subtitle = "Voltar escala da interface ao padrão", Category = "Ação", AccentHex = "#64748B", ActionKind = "action", ActionTarget = "reset_zoom" }
        };

        foreach (var item in catalog)
        {
            if (string.IsNullOrEmpty(q) ||
                item.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _searchResults.Add(item);
            }
        }

        // Also match live running processes when user types a query
        if (!string.IsNullOrEmpty(q))
        {
            foreach (var proc in _processItems.Where(p =>
                         p.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         p.PidText.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(6))
            {
                _searchResults.Add(new QuickSearchItem
                {
                    Title = proc.DisplayName,
                    Subtitle = $"CPU {proc.CpuText} • RAM {proc.MemoryText} • PID {proc.PidText}",
                    Category = "Processo",
                    AccentHex = "#7C3AED",
                    ActionKind = "process",
                    ActionTarget = proc.DisplayName
                });
            }
        }

        GlobalSearchEmptyText.Visibility = _searchResults.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GlobalSearchResultsList.SelectedIndex = _searchResults.Count > 0 ? 0 : -1;
    }

    private void ExecuteQuickSearchItem(QuickSearchItem item)
    {
        CloseGlobalSearch();
        GlobalSearchBox.Text = string.Empty;

        switch (item.ActionKind)
        {
            case "page":
                SelectSidebarPage(item.ActionTarget);
                break;

            case "process":
                SelectSidebarPage("Processes");
                SearchBox.Text = item.ActionTarget;
                break;

            case "action":
                switch (item.ActionTarget)
                {
                    case "toggle_overlay":
                        ToggleOverlay();
                        break;
                    case "hide_tray":
                        HideToTray();
                        break;
                    case "toggle_theme":
                        var next = ThemeManager.IsDarkActive ? AppThemeMode.Light : AppThemeMode.Dark;
                        _overlaySettings.ThemeMode = next;
                        ThemeManager.ApplyTheme(next);
                        SettingsService.Save(_overlaySettings);
                        break;
                    case "reset_zoom":
                        ApplyZoom(1.0, save: true);
                        break;
                }
                break;
        }
    }

    private void SelectSidebarPage(string tag)
    {
        RadioButton? target = tag switch
        {
            "Overview" => NavOverviewBtn,
            "Dashboard" => NavDashboardBtn,
            "Processes" => NavProcessesBtn,
            "Fans" => NavFansBtn,
            "Hardware" => NavHardwareBtn,
            "HwMonitor" => NavHwMonitorBtn,
            "Drivers" => NavDriversBtn,
            "Cleaner" => NavCleanerBtn,
            "Settings" => NavSettingsBtn,
            _ => null
        };
        if (target is not null)
            target.IsChecked = true;
    }

    private void ClearNotificationsBtn_Click(object sender, RoutedEventArgs e)
    {
        _notifications.Clear();
        NotifUnreadDot.Visibility = Visibility.Collapsed;
        NotifCountText.Text = string.Empty;
        NotificationsEmptyText.Visibility = Visibility.Visible;
    }

    private void AddNotification(string title, string message, string level = "info")
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        string accent = level switch
        {
            "ok" => "#16A34A",
            "warn" => "#F59E0B",
            "alert" => "#EF4444",
            _ => "#0078D4"
        };

        _notifications.Insert(0, new AppNotification
        {
            Title = title,
            Message = message,
            Timestamp = DateTime.Now,
            AccentHex = accent
        });

        while (_notifications.Count > 40)
            _notifications.RemoveAt(_notifications.Count - 1);

        NotificationsEmptyText.Visibility = Visibility.Collapsed;
        NotifCountText.Text = $"({_notifications.Count})";

        if (NotificationsOverlayLayer.Visibility != Visibility.Visible)
            NotifUnreadDot.Visibility = Visibility.Visible;
    }

    private void UpdateHardwareUi(HardwareSnapshot s)
    {
        if (s.MotherboardTemperatureC.HasValue)
        {
            MotherboardTempHeaderText.Text = $"Placa-mãe: {s.MotherboardTemperatureC.Value:F1} °C";
            MotherboardTempHeaderText.Visibility = Visibility.Visible;
        }
        else
        {
            MotherboardTempHeaderText.Visibility = Visibility.Collapsed;
        }

        // High-temperature alerts into the Notifications menu (cooldown 5 min)
        var nowUtc = DateTime.UtcNow;
        if (s.CpuTemperatureC.HasValue && s.CpuTemperatureC.Value >= 85 && (nowUtc - _lastCpuTempAlertUtc).TotalMinutes >= 5)
        {
            _lastCpuTempAlertUtc = nowUtc;
            AddNotification("Temperatura alta (CPU)", $"CPU atingiu {s.CpuTemperatureC.Value:F1} °C.", "alert");
        }
        if (s.GpuTemperatureC.HasValue && s.GpuTemperatureC.Value >= 85 && (nowUtc - _lastGpuTempAlertUtc).TotalMinutes >= 5)
        {
            _lastGpuTempAlertUtc = nowUtc;
            AddNotification("Temperatura alta (GPU)", $"GPU atingiu {s.GpuTemperatureC.Value:F1} °C.", "alert");
        }

        // --- CPU ---
        ApplyCpuBrandTheme(s.CpuName);
        CpuNameText.Text = s.CpuName;
        CpuNameText.ToolTip = s.CpuName;
        CpuUsageText.Text = $"{s.CpuUsagePercent:F1}%";
        CpuClockText.Text = s.CpuClockMhz.HasValue
            ? $"{s.CpuClockMhz.Value / 1000.0:F2} GHz ({s.CpuClockMhz.Value:F0} MHz)"
            : "— GHz";
        CpuCoresValueText.Text = s.PhysicalCores.ToString();
        CpuThreadsValueText.Text = s.LogicalProcessors.ToString();
        SetTempDisplay(CpuTempText, s.CpuTemperatureC, "Temp: ");

        if (s.CpuTemperatureC.HasValue)
        {
            string maxPart = s.CpuMaxCoreTempC.HasValue && Math.Abs(s.CpuMaxCoreTempC.Value - s.CpuTemperatureC.Value) >= 1.0
                ? $" (Máx {s.CpuMaxCoreTempC.Value:F0}°C)"
                : string.Empty;
            CpuTempDetailText.Text = $"{s.CpuTemperatureC.Value:F1} °C{maxPart}";
            CpuTempDetailText.Foreground = GetTempBrush(s.CpuTemperatureC);
        }
        else
        {
            CpuTempDetailText.Text = "N/D";
            CpuTempDetailText.Foreground = MutedBrush;
        }

        if (s.CpuPowerWatts.HasValue)
        {
            CpuPowerChip.Visibility = Visibility.Visible;
            CpuPowerText.Text = $"{s.CpuPowerWatts.Value:F1} W";
        }
        else
        {
            CpuPowerChip.Visibility = Visibility.Collapsed;
        }
        CpuChart.AddSample(s.CpuUsagePercent, s.CpuTemperatureC);

        // --- GPU ---
        ApplyGpuBrandTheme(s.GpuName);
        GpuNameText.Text = s.GpuName;
        GpuNameText.ToolTip = s.GpuName;
        GpuUsageText.Text = $"{s.GpuUsagePercent:F1}%";

        SetTempDisplay(GpuTempText, s.GpuTemperatureC, "Core: ");
        SetTempDisplay(GpuHotspotText, s.GpuHotspotTempC, "Hotspot: ");

        if (s.GpuMemoryUsedMb.HasValue && s.GpuMemoryTotalMb.HasValue && s.GpuMemoryTotalMb.Value > 0)
        {
            string usedStr = s.GpuMemoryUsedMb.Value >= 1024
                ? $"{s.GpuMemoryUsedMb.Value / 1024.0:F2} GB"
                : $"{s.GpuMemoryUsedMb.Value:F0} MB";
            string totalStr = s.GpuMemoryTotalMb.Value >= 1024
                ? $"{s.GpuMemoryTotalMb.Value / 1024.0:F1} GB"
                : $"{s.GpuMemoryTotalMb.Value:F0} MB";
            GpuVramText.Text = $"{usedStr} / {totalStr} ({s.GpuVramPercent:F1}%)";
            GpuVramBar.Value = s.GpuVramPercent;
        }
        else if (s.GpuMemoryLoadPercent.HasValue)
        {
            GpuVramText.Text = $"{s.GpuMemoryLoadPercent.Value:F1}% em uso";
            GpuVramBar.Value = s.GpuMemoryLoadPercent.Value;
        }
        else
        {
            GpuVramText.Text = "N/D";
            GpuVramBar.Value = 0;
        }

        GpuCoreClockText.Text = s.GpuCoreClockMhz.HasValue ? $"{s.GpuCoreClockMhz.Value:F0} MHz" : "N/D";
        GpuMemClockText.Text = s.GpuMemoryClockMhz.HasValue ? $"{s.GpuMemoryClockMhz.Value:F0} MHz" : "N/D";

        if (s.GpuFanPercent.HasValue && s.GpuFanRpm.HasValue)
        {
            string rpmText = s.GpuFanRpm.Value <= 0 && s.GpuFanPercent.Value <= 0
                ? "0% (Parada)"
                : $"{s.GpuFanPercent.Value:F0}% · {s.GpuFanRpm.Value:F0} RPM";
            GpuFanText.Text = $"Ventoinha: {rpmText}";
        }
        else if (s.GpuFanRpm.HasValue)
        {
            GpuFanText.Text = s.GpuFanRpm.Value <= 0 ? "Ventoinha: 0 RPM (Parada)" : $"Ventoinha: {s.GpuFanRpm.Value:F0} RPM";
        }
        else if (s.GpuFanPercent.HasValue)
        {
            GpuFanText.Text = $"Ventoinha: {s.GpuFanPercent.Value:F0}%";
        }
        else
        {
            GpuFanText.Text = "Ventoinha: N/D";
        }

        if (s.GpuPowerWatts.HasValue)
        {
            GpuPowerChip.Visibility = Visibility.Visible;
            GpuPowerText.Text = $"{s.GpuPowerWatts.Value:F1} W";
        }
        else
        {
            GpuPowerChip.Visibility = Visibility.Collapsed;
        }
        GpuChart.AddSample(s.GpuUsagePercent, s.GpuTemperatureC);

        // --- RAM ---
        RamUsageText.Text = $"{s.RamUsagePercent:F1}%";
        string installedNote = s.RamInstalledGb > 0 && Math.Abs(s.RamInstalledGb - s.RamTotalGb) >= 0.3
            ? $" ({s.RamInstalledGb:F0} GB instalados)"
            : string.Empty;
        RamDetailText.Text = $"{s.RamUsedGb:F1} GB / {s.RamTotalGb:F1} GB utilizáveis{installedNote}";
        double freeGb = Math.Max(0, s.RamTotalGb - s.RamUsedGb);
        RamFreeText.Text = $"{freeGb:F1} GB livres";

        if (s.RamModuleCount > 0)
        {
            RamSticksText.Text = s.RamTotalSlots > 0
                ? $"{s.RamModuleCount} ({s.RamModuleCount}/{s.RamTotalSlots} slots)"
                : $"{s.RamModuleCount} instalado(s)";
        }
        else
        {
            RamSticksText.Text = "N/D";
        }

        string speedText = s.RamConfiguredSpeedMhz.HasValue ? $"{s.RamConfiguredSpeedMhz.Value} MHz" : "N/D";
        RamSpeedDetailText.Text = speedText;
        RamSpeedBadgeText.Text = speedText;

        if (!string.IsNullOrWhiteSpace(s.RamModulesSummary))
        {
            RamModulesChip.Visibility = Visibility.Visible;
            RamModulesSummaryText.Text = s.RamModulesSummary;
        }
        else
        {
            RamModulesChip.Visibility = Visibility.Collapsed;
        }

        if (s.RamTemperatureC.HasValue)
        {
            RamTempBadge.Visibility = Visibility.Visible;
            SetTempDisplay(RamTempText, s.RamTemperatureC, "");
        }
        else
        {
            RamTempBadge.Visibility = Visibility.Collapsed;
        }
        RamChart.AddSample(s.RamUsagePercent, s.RamTemperatureC);

        // --- Disk ---
        DiskNameText.Text = s.DiskName;
        DiskNameText.ToolTip = s.DiskName;
        DiskUsageText.Text = $"{s.DiskUsagePercent:F1}%";
        DiskRateText.Text = HardwareSnapshot.FormatRate(s.DiskTotalKbPerSec);
        DiskReadText.Text = HardwareSnapshot.FormatRate(s.DiskReadKbPerSec);
        DiskWriteText.Text = HardwareSnapshot.FormatRate(s.DiskWriteKbPerSec);
        SetTempDisplay(DiskTempText, s.DiskTemperatureC, "Temp: ");
        DiskChart.AddSample(s.DiskUsagePercent, s.DiskTemperatureC);

        // --- Network ---
        NetNameText.Text = s.NetworkAdapterName;
        NetNameText.ToolTip = s.NetworkAdapterName;
        NetPercentText.Text = $"{s.NetworkUsagePercent:F1}%";
        string downFormatted = HardwareSnapshot.FormatRate(s.NetworkDownloadKbPerSec);
        string upFormatted = HardwareSnapshot.FormatRate(s.NetworkUploadKbPerSec);
        NetDownText.Text = $"↓ {downFormatted}";
        NetDownChipText.Text = downFormatted;
        NetUpText.Text = upFormatted;
        NetChart.AddSample(s.NetworkTotalKbPerSec);
    }

    private void UpdateProcessesGrid(List<ProcessUsageInfo> processes)
    {
        string? prevKey = _selectedProcessKey;
        _processItems.ReplaceAll(processes);

        int totalInstances = processes.Sum(p => p.InstanceCount);
        string summary = GroupByAppCheck.IsChecked == true
            ? $"{processes.Count} aplicativos ({totalInstances} processos)"
            : $"{processes.Count} processos";

        ProcessCountText.Text = summary;
        ProcessCountBadge.Text = summary;

        if (!string.IsNullOrEmpty(prevKey))
        {
            var match = processes.FirstOrDefault(p => GetSelectionKey(p) == prevKey);
            if (match is not null)
            {
                ProcessesGrid.SelectedItem = match;
            }
        }
    }

    private static string GetSelectionKey(ProcessUsageInfo p) =>
        p.InstanceCount > 1 ? $"G:{p.Name}" : $"P:{p.Pid}";

    private static SolidColorBrush GetTempBrush(double? tempC)
    {
        if (!tempC.HasValue || tempC.Value <= 0 || tempC.Value >= 140)
            return MutedBrush;

        return tempC.Value switch
        {
            >= 82 => HotTempBrush,
            >= 68 => WarmTempBrush,
            _ => CoolTempBrush
        };
    }

    private static void SetTempDisplay(TextBlock target, double? tempC, string prefix)
    {
        if (!tempC.HasValue || tempC.Value <= 0 || tempC.Value >= 140)
        {
            target.Text = $"{prefix}N/D";
            target.Foreground = MutedBrush;
            return;
        }

        target.Text = $"{prefix}{tempC.Value:F1} °C";
        target.Foreground = GetTempBrush(tempC);
    }

    private void SetActiveFilter(ComponentFilter filter)
    {
        _activeFilter = filter;
        HighlightActiveCard();
        _ = RefreshDataAsync();
    }

    private void ApplyCpuBrandTheme(string cpuName)
    {
        var brand = BrandHelper.DetectCpuBrand(cpuName);
        if (brand == _detectedCpuBrand && brand != HardwareBrand.Unknown)
            return;

        _detectedCpuBrand = brand;
        Color color = BrandHelper.GetCpuColor(brand);
        _cpuBrandBrush = BrandHelper.CreateFrozenBrush(color);

        CpuChart.AccentColor = color;
        CpuAccentBar.Background = _cpuBrandBrush;
        CpuIconGlyph.Foreground = _cpuBrandBrush;
        CpuIconGlyph.Visibility = brand == HardwareBrand.Unknown ? Visibility.Visible : Visibility.Collapsed;
        CpuBrandLogo.Brand = brand;
        HighlightActiveCard();
    }

    private void ApplyGpuBrandTheme(string gpuName)
    {
        var brand = BrandHelper.DetectGpuBrand(gpuName);
        if (brand == _detectedGpuBrand && brand != HardwareBrand.Unknown)
            return;

        _detectedGpuBrand = brand;
        Color color = BrandHelper.GetGpuColor(brand);
        _gpuBrandBrush = BrandHelper.CreateFrozenBrush(color);

        GpuChart.AccentColor = color;
        GpuAccentBar.Background = _gpuBrandBrush;
        GpuIconGlyph.Foreground = _gpuBrandBrush;
        GpuIconGlyph.Visibility = brand == HardwareBrand.Unknown ? Visibility.Visible : Visibility.Collapsed;
        GpuVramBar.Foreground = _gpuBrandBrush;
        GpuBrandLogo.Brand = brand;
        HighlightActiveCard();
    }

    private void HighlightActiveCard()
    {
        var inactive = ThemeManager.IsDarkActive ? DarkInactiveCardBrush : LightInactiveCardBrush;
        CpuCard.BorderBrush = _activeFilter == ComponentFilter.Cpu ? _cpuBrandBrush : inactive;
        GpuCard.BorderBrush = _activeFilter == ComponentFilter.Gpu ? _gpuBrandBrush : inactive;
        RamCard.BorderBrush = _activeFilter == ComponentFilter.Memory ? RamAccentBrush : inactive;
        DiskCard.BorderBrush = _activeFilter == ComponentFilter.Disk ? DiskAccentBrush : inactive;
    }

    private void CpuCard_Click(object sender, MouseButtonEventArgs e) => FilterCpuBtn.IsChecked = true;
    private void GpuCard_Click(object sender, MouseButtonEventArgs e) => FilterGpuBtn.IsChecked = true;
    private void RamCard_Click(object sender, MouseButtonEventArgs e) => FilterRamBtn.IsChecked = true;
    private void DiskCard_Click(object sender, MouseButtonEventArgs e) => FilterDiskBtn.IsChecked = true;

    private void FilterRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is RadioButton rb && rb.Tag is string tag &&
            Enum.TryParse<ComponentFilter>(tag, out var parsed))
        {
            SetActiveFilter(parsed);
        }
    }

    private void GroupByAppCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _selectedProcessKey = null;
        _ = RefreshDataAsync();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (IsLoaded)
            _ = RefreshDataAsync();
    }

    private void ProcessesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProcessesGrid.SelectedItem is ProcessUsageInfo info)
        {
            _selectedProcessKey = GetSelectionKey(info);
            EndTaskBtn.IsEnabled = true;
        }
        else
        {
            EndTaskBtn.IsEnabled = false;
        }
    }

    private void EndTaskBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessesGrid.SelectedItem is not ProcessUsageInfo selected)
            return;

        string targetDesc = selected.InstanceCount > 1
            ? $"{selected.Name} ({selected.InstanceCount} instâncias)"
            : $"{selected.Name} (PID {selected.Pid})";

        var confirm = MessageBox.Show(
            $"Deseja realmente finalizar {targetDesc}?",
            "Confirmar Finalização",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        var (success, message) = ProcessMonitorService.TryKillProcess(selected);
        StatusText.Text = message;
        if (success)
        {
            _selectedProcessKey = null;
            _ = RefreshDataAsync();
        }
    }

    private void OpenLocationMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessesGrid.SelectedItem is not ProcessUsageInfo selected)
            return;

        string? path = ProcessMonitorService.TryGetExecutablePath(selected.Pid);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            StatusText.Text = $"Não foi possível localizar o executável de {selected.Name} (pode exigir Modo Admin).";
            return;
        }

        try
        {
            Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Erro ao abrir local: {ex.Message}";
        }
    }

    private void CopyPidMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessesGrid.SelectedItem is not ProcessUsageInfo selected)
            return;

        string text = selected.InstanceCount > 1
            ? string.Join(", ", selected.GroupedPids)
            : selected.Pid.ToString();
        Clipboard.SetText(text);
        StatusText.Text = $"PID copiado: {text}";
    }

    private void ToggleOverlay()
    {
        if (_overlayWindow is null)
        {
            _overlayWindow = new OverlayWindow(_overlaySettings);
            _overlayWindow.OverlayClosedByUser += (_, _) => SettingsPage.UpdateOverlayState(false);
        }

        if (_overlayWindow.IsVisible)
        {
            _overlayWindow.Hide();
            SettingsPage.UpdateOverlayState(false);
            StatusText.Text = "Janela suspensa ocultada.";
        }
        else
        {
            if (_lastSnapshot is not null)
                _overlayWindow.UpdateMetrics(_lastSnapshot);

            _overlayWindow.Show();
            _overlayWindow.EnforceTopMost();
            SettingsPage.UpdateOverlayState(true);
            StatusText.Text = "Janela suspensa ativa (sobrepondo todas as janelas).";
        }
    }

    private void RestartAdminBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SettingsService.Save(_overlaySettings);

            string baseDir = AppContext.BaseDirectory;
            string appHostExe = Path.Combine(baseDir, "PerfMonitor.exe");
            string? processPath = Environment.ProcessPath;

            string fileName;
            string arguments = string.Empty;

            if (File.Exists(appHostExe))
            {
                fileName = appHostExe;
            }
            else if (!string.IsNullOrWhiteSpace(processPath) &&
                     Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                string? entryDll = Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrWhiteSpace(entryDll) || !File.Exists(entryDll))
                {
                    MessageBox.Show(
                        "Não foi possível localizar o executável do PerfMonitor para reiniciar como Administrador.",
                        "Modo Administrador",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
                fileName = processPath;
                arguments = $"\"{entryDll}\"";
            }
            else if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
            {
                fileName = processPath;
            }
            else
            {
                MessageBox.Show(
                    "Não foi possível localizar o executável do PerfMonitor.",
                    "Modo Administrador",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = baseDir,
                UseShellExecute = true,
                Verb = "runas",
                ErrorDialog = true,
                ErrorDialogParentHandle = new WindowInteropHelper(this).Handle
            };

            var elevatedProcess = Process.Start(startInfo);
            if (elevatedProcess is not null)
            {
                _forceExit = true;
                _trayIconService.Dispose();
                Application.Current.Shutdown();
            }
            else
            {
                StatusText.Text = "Não foi possível iniciar o processo elevado.";
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            StatusText.Text = "Elevação para Administrador cancelada pelo usuário (UAC).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Erro ao reiniciar como Admin: {ex.Message}";
            MessageBox.Show(
                $"Não foi possível reiniciar como Administrador:\n{ex.Message}",
                "Modo Administrador",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_forceExit && _overlaySettings.HideToTrayOnClose)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _updateTimer.Stop();
        ThemeManager.Cleanup();
        FanControlPage.OnApplicationClosing();
        SettingsService.Save(_overlaySettings);
        _trayIconService.Dispose();

        if (_overlayWindow is not null)
        {
            _overlayWindow.Close();
            _overlayWindow = null;
        }

        _hardwareService.Dispose();
    }

    private sealed class BulkProcessCollection : ObservableCollection<ProcessUsageInfo>
    {
        public void ReplaceAll(IReadOnlyList<ProcessUsageInfo> newItems)
        {
            CheckReentrancy();
            Items.Clear();
            for (int i = 0; i < newItems.Count; i++)
                Items.Add(newItems[i]);
            OnPropertyChanged(new PropertyChangedEventArgs("Count"));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
