using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;
using PerfMonitor.AvaloniaApp.Models;
using PerfMonitor.AvaloniaApp.Services;

namespace PerfMonitor.AvaloniaApp;

public partial class App : Application
{
    private static readonly Uri DarkIconUri = new("avares://PerfMonitor/Assets/app_icon.ico");
    private static readonly Uri LightIconUri = new("avares://PerfMonitor/Assets/app_icon_light.ico");

    private TrayIcon? _trayIcon;
    private MainWindow? _mainWindow;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var settings = CrossSettingsService.Load();
        ApplyThemeVariant(settings.ThemeMode);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _mainWindow = new MainWindow(settings);
            desktop.MainWindow = _mainWindow;
            SetupTrayIcon();
            UpdateIconsForCurrentTheme();

            ActualThemeVariantChanged += (_, _) => UpdateIconsForCurrentTheme();
            desktop.Exit += (_, _) =>
            {
                if (_trayIcon is not null)
                {
                    _trayIcon.IsVisible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void SetupTrayIcon()
    {
        var menu = new NativeMenu();

        var openItem = new NativeMenuItem("Abrir PerfMonitor");
        openItem.Click += (_, _) => _mainWindow?.RestoreFromTray();

        var overlayItem = new NativeMenuItem("Alternar Janela Suspensa");
        overlayItem.Click += (_, _) => _mainWindow?.ToggleOverlayFromTray();

        var exitItem = new NativeMenuItem("Sair do PerfMonitor");
        exitItem.Click += (_, _) => _mainWindow?.ExitFromTray();

        menu.Items.Add(openItem);
        menu.Items.Add(overlayItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = new TrayIcon
        {
            ToolTipText = "PerfMonitor — Gerenciador de Tarefas",
            Menu = menu,
            IsVisible = true
        };
        _trayIcon.Clicked += (_, _) => _mainWindow?.RestoreFromTray();

        TrayIcon.SetIcons(this, [_trayIcon]);
    }

    public static WindowIcon LoadThemeWindowIcon(bool isLight)
    {
        using var stream = AssetLoader.Open(isLight ? LightIconUri : DarkIconUri);
        return new WindowIcon(stream);
    }

    public void UpdateIconsForCurrentTheme()
    {
        bool isLight = ActualThemeVariant == ThemeVariant.Light;
        try
        {
            var icon = LoadThemeWindowIcon(isLight);
            if (_mainWindow is not null)
                _mainWindow.Icon = icon;
            if (_trayIcon is not null)
                _trayIcon.Icon = icon;
        }
        catch { }
    }

    public static void ApplyThemeVariant(CrossThemeMode mode)
    {
        if (Current is null) return;
        Current.RequestedThemeVariant = mode switch
        {
            CrossThemeMode.Dark => ThemeVariant.Dark,
            CrossThemeMode.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };

        if (Current is App app)
            app.UpdateIconsForCurrentTheme();
    }
}
