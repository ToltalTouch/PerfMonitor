using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace PerfMonitor.AvaloniaApp.Controls;

public sealed class AvaloniaChartControl : Control
{
    private const int MaxPoints = 60;
    private readonly double[] _primary = new double[MaxPoints];
    private readonly double?[] _secondary = new double?[MaxPoints];
    private int _head;

    public static readonly StyledProperty<Color> AccentColorProperty =
        AvaloniaProperty.Register<AvaloniaChartControl, Color>(nameof(AccentColor), Color.Parse("#00A2FF"));

    public static readonly StyledProperty<bool> AutoScaleProperty =
        AvaloniaProperty.Register<AvaloniaChartControl, bool>(nameof(AutoScale), false);

    public static readonly StyledProperty<string> UnitSuffixProperty =
        AvaloniaProperty.Register<AvaloniaChartControl, string>(nameof(UnitSuffix), "%");

    public Color AccentColor
    {
        get => GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public bool AutoScale
    {
        get => GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    public string UnitSuffix
    {
        get => GetValue(UnitSuffixProperty);
        set => SetValue(UnitSuffixProperty, value);
    }

    static AvaloniaChartControl()
    {
        AffectsRender<AvaloniaChartControl>(AccentColorProperty, AutoScaleProperty, UnitSuffixProperty);
    }

    public void AddSample(double value, double? secondary = null)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) value = 0;
        _primary[_head] = Math.Max(0, value);
        _secondary[_head] = secondary.HasValue && secondary.Value > 0 && secondary.Value < 140 ? secondary.Value : null;
        _head = (_head + 1) % MaxPoints;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w <= 4 || h <= 4) return;

        bool isDark = ActualThemeVariant != ThemeVariant.Light;
        var bg = new SolidColorBrush(isDark ? Color.Parse("#1B1B1B") : Color.Parse("#FAFAFA"));
        var accent = AccentColor;
        var borderPen = new Pen(new SolidColorBrush(Color.FromArgb(145, accent.R, accent.G, accent.B)), 1);
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(35, accent.R, accent.G, accent.B)), 1);

        context.DrawRectangle(bg, borderPen, new Rect(0.5, 0.5, w - 1, h - 1), 3, 3);

        for (int i = 1; i <= 3; i++)
        {
            double y = Math.Round(h * (i / 4.0)) + 0.5;
            context.DrawLine(gridPen, new Point(1, y), new Point(w - 1, y));
        }

        int vCols = Math.Max(4, (int)(w / 38));
        double vxStep = w / vCols;
        for (int i = 1; i < vCols; i++)
        {
            double x = Math.Round(i * vxStep) + 0.5;
            context.DrawLine(gridPen, new Point(x, 1), new Point(x, h - 1));
        }

        double maxVal = 100.0;
        if (AutoScale)
        {
            double peak = _primary.Max();
            maxVal = UnitSuffix == "W"
                ? (peak <= 25 ? 25 : peak <= 50 ? 50 : peak <= 100 ? 100 : peak <= 250 ? 250 : Math.Ceiling(peak * 1.2))
                : (peak <= 100 ? 100 : peak <= 1024 ? 1024 : peak <= 10240 ? 10240 : Math.Ceiling(peak * 1.2));
        }

        const double padTop = 5;
        const double padBottom = 2;
        double usableH = Math.Max(1, h - padTop - padBottom);
        double stepX = (w - 2) / (MaxPoints - 1);

        var areaGeom = new StreamGeometry();
        var lineGeom = new StreamGeometry();
        using (var aCtx = areaGeom.Open())
        using (var lCtx = lineGeom.Open())
        {
            for (int i = 0; i < MaxPoints; i++)
            {
                int idx = (_head + i) % MaxPoints;
                double x = 1 + i * stepX;
                double ratio = Math.Clamp(_primary[idx] / maxVal, 0, 1);
                double y = padTop + usableH * (1.0 - ratio);
                var pt = new Point(x, y);

                if (i == 0)
                {
                    aCtx.BeginFigure(new Point(1, h - 1), isFilled: true);
                    aCtx.LineTo(pt);
                    lCtx.BeginFigure(pt, isFilled: false);
                }
                else
                {
                    aCtx.LineTo(pt);
                    lCtx.LineTo(pt);
                }
            }
            aCtx.LineTo(new Point(w - 1, h - 1));
            aCtx.EndFigure(true);
            lCtx.EndFigure(false);
        }

        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(52, accent.R, accent.G, accent.B)), null, areaGeom);
        context.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 1.6), lineGeom);

        // Optional secondary temperature dashed curve
        var tempGeom = new StreamGeometry();
        bool hasTemp = false;
        using (var tCtx = tempGeom.Open())
        {
            bool open = false;
            for (int i = 0; i < MaxPoints; i++)
            {
                int idx = (_head + i) % MaxPoints;
                double? t = _secondary[idx];
                if (t.HasValue)
                {
                    double x = 1 + i * stepX;
                    double y = padTop + usableH * (1.0 - Math.Clamp(t.Value / 100.0, 0, 1));
                    var pt = new Point(x, y);
                    if (!open) { tCtx.BeginFigure(pt, false); open = true; }
                    else tCtx.LineTo(pt);
                    hasTemp = true;
                }
                else if (open)
                {
                    tCtx.EndFigure(false);
                    open = false;
                }
            }
            if (open) tCtx.EndFigure(false);
        }

        if (hasTemp)
        {
            var dashPen = new Pen(new SolidColorBrush(Color.Parse("#F59E0B")), 1.3, new DashStyle([3, 2], 0));
            context.DrawGeometry(null, dashPen, tempGeom);
        }

        string label = AutoScale && UnitSuffix == "KB/s" && maxVal >= 1024
            ? $"{maxVal / 1024:0.#} MB/s"
            : $"{maxVal:0}{UnitSuffix}";
        var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 9.5, new SolidColorBrush(isDark ? Color.Parse("#888888") : Color.Parse("#666666")));
        context.DrawText(ft, new Point(Math.Max(3, w - ft.Width - 5), 2));
    }
}
