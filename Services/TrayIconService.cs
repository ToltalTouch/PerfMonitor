using System.IO;
using System.Windows;
using PerfMonitor.Helpers;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace PerfMonitor.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private Drawing.Icon? _currentIcon;
    private bool _balloonShownOnce;
    private bool _disposed;

    public event EventHandler? RestoreRequested;
    public event EventHandler? ToggleOverlayRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _menu = new Forms.ContextMenuStrip();

        var openItem = new Forms.ToolStripMenuItem("Abrir PerfMonitor");
        openItem.Font = new Drawing.Font(openItem.Font, Drawing.FontStyle.Bold);
        openItem.Click += (_, _) => Dispatch(() => RestoreRequested?.Invoke(this, EventArgs.Empty));

        var overlayItem = new Forms.ToolStripMenuItem("Alternar Janela Suspensa");
        overlayItem.Click += (_, _) => Dispatch(() => ToggleOverlayRequested?.Invoke(this, EventArgs.Empty));

        var exitItem = new Forms.ToolStripMenuItem("Sair do PerfMonitor");
        exitItem.Click += (_, _) => Dispatch(() => ExitRequested?.Invoke(this, EventArgs.Empty));

        _menu.Items.Add(openItem);
        _menu.Items.Add(overlayItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "PerfMonitor — Gerenciador de Tarefas",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                Dispatch(() => RestoreRequested?.Invoke(this, EventArgs.Empty));
        };
        _notifyIcon.DoubleClick += (_, _) => Dispatch(() => RestoreRequested?.Invoke(this, EventArgs.Empty));

        UpdateThemeIcon(ThemeManager.IsDarkActive);
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, bool isDark)
    {
        if (_disposed) return;
        Dispatch(() => UpdateThemeIcon(isDark));
    }

    public void UpdateThemeIcon(bool isDark)
    {
        if (_disposed) return;

        try
        {
            Uri uri = isDark ? ThemeManager.DarkIconUri : ThemeManager.LightIconUri;
            var res = Application.GetResourceStream(uri);
            if (res?.Stream is not null)
            {
                using Stream stream = res.Stream;
                var newIcon = new Drawing.Icon(stream);
                var oldIcon = _currentIcon;
                _currentIcon = newIcon;
                _notifyIcon.Icon = newIcon;
                oldIcon?.Dispose();
            }
        }
        catch { }
    }

    public void UpdateTooltip(string text)
    {
        if (_disposed) return;
        // Windows NotifyIcon.Text has a hard 63-character limit
        string safe = string.IsNullOrWhiteSpace(text) ? "PerfMonitor" : text.Trim();
        if (safe.Length > 63)
            safe = safe[..63];
        try
        {
            _notifyIcon.Text = safe;
        }
        catch { }
    }

    public void ShowHiddenNotification()
    {
        if (_disposed || _balloonShownOnce) return;
        _balloonShownOnce = true;
        try
        {
            _notifyIcon.ShowBalloonTip(
                2600,
                "PerfMonitor em segundo plano",
                "O programa foi escondido na bandeja do sistema. Clique no ícone para abrir novamente.",
                Forms.ToolTipIcon.Info);
        }
        catch { }
    }

    private static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ThemeManager.ThemeChanged -= OnThemeChanged;
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch { }

        try { _menu.Dispose(); } catch { }
        try { _currentIcon?.Dispose(); } catch { }
        _currentIcon = null;
    }
}
