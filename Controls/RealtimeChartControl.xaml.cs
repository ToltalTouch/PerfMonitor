using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PerfMonitor.Helpers;

namespace PerfMonitor.Controls;

public partial class RealtimeChartControl : UserControl
{
    private const int MaxPoints = 60;
    private readonly ChartSurface _surface;

    public static readonly DependencyProperty AccentColorProperty =
        DependencyProperty.Register(
            nameof(AccentColor),
            typeof(Color),
            typeof(RealtimeChartControl),
            new PropertyMetadata(Color.FromRgb(76, 194, 255), OnAppearanceChanged));

    public static readonly DependencyProperty AutoScaleProperty =
        DependencyProperty.Register(
            nameof(AutoScale),
            typeof(bool),
            typeof(RealtimeChartControl),
            new PropertyMetadata(false, OnAppearanceChanged));

    public static readonly DependencyProperty UnitSuffixProperty =
        DependencyProperty.Register(
            nameof(UnitSuffix),
            typeof(string),
            typeof(RealtimeChartControl),
            new PropertyMetadata("%", OnAppearanceChanged));

    public static readonly DependencyProperty SecondaryColorProperty =
        DependencyProperty.Register(
            nameof(SecondaryColor),
            typeof(Color),
            typeof(RealtimeChartControl),
            new PropertyMetadata(Color.FromRgb(245, 158, 11), OnAppearanceChanged));

    public Color AccentColor
    {
        get => (Color)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public bool AutoScale
    {
        get => (bool)GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    public string UnitSuffix
    {
        get => (string)GetValue(UnitSuffixProperty);
        set => SetValue(UnitSuffixProperty, value);
    }

    public Color SecondaryColor
    {
        get => (Color)GetValue(SecondaryColorProperty);
        set => SetValue(SecondaryColorProperty, value);
    }

    public RealtimeChartControl()
    {
        InitializeComponent();
        _surface = new ChartSurface(MaxPoints);
        ChartHost.Children.Add(_surface);
        ApplyAppearance();

        ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, bool isDark)
    {
        _surface.SetTheme(isDark);
    }

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RealtimeChartControl ctrl)
            ctrl.ApplyAppearance();
    }

    private void ApplyAppearance()
    {
        Color accent = AccentColor;
        var borderBrush = new SolidColorBrush(Color.FromArgb(135, accent.R, accent.G, accent.B));
        borderBrush.Freeze();
        ChartFrame.BorderBrush = borderBrush;

        _surface.Configure(accent, SecondaryColor, AutoScale, UnitSuffix);
    }

    public void AddSample(double usageValue, double? temperatureC = null)
    {
        _surface.AddSample(usageValue, temperatureC);
    }

    /// <summary>
    /// Atomic, zero-flicker DrawingContext chart renderer with frozen brushes, pens, and StreamGeometry.
    /// Draws background, grid, area fill, usage line, temperature line, and scale label in a single pass.
    /// </summary>
    private sealed class ChartSurface : FrameworkElement
    {
        private static readonly SolidColorBrush DarkBgBrush = CreateFrozenBrush(Color.FromRgb(27, 27, 27));
        private static readonly SolidColorBrush LightBgBrush = CreateFrozenBrush(Color.FromRgb(250, 250, 250));
        private static readonly SolidColorBrush DarkLabelBrush = CreateFrozenBrush(Color.FromRgb(136, 136, 136));
        private static readonly SolidColorBrush LightLabelBrush = CreateFrozenBrush(Color.FromRgb(102, 102, 102));
        private static readonly Typeface LabelTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        private SolidColorBrush _bgBrush = ThemeManager.IsDarkActive ? DarkBgBrush : LightBgBrush;
        private SolidColorBrush _labelBrush = ThemeManager.IsDarkActive ? DarkLabelBrush : LightLabelBrush;

        private readonly int _maxPoints;
        private readonly double[] _usageBuffer;
        private readonly double?[] _tempBuffer;
        private int _head; // circular buffer index of oldest sample

        private SolidColorBrush _areaBrush = CreateFrozenBrush(Color.FromArgb(52, 76, 194, 255));
        private Pen _linePen = CreateFrozenPen(Color.FromRgb(76, 194, 255), 1.6);
        private Pen _gridPen = CreateFrozenPen(Color.FromArgb(32, 76, 194, 255), 1.0);
        private Pen _secondaryPen = CreateFrozenDashedPen(Color.FromArgb(225, 245, 158, 11), 1.3);
        private bool _autoScale;
        private string _unitSuffix = "%";

        public ChartSurface(int maxPoints)
        {
            _maxPoints = maxPoints;
            _usageBuffer = new double[maxPoints];
            _tempBuffer = new double?[maxPoints];
            IsHitTestVisible = false;
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
        }

        public void SetTheme(bool isDark)
        {
            _bgBrush = isDark ? DarkBgBrush : LightBgBrush;
            _labelBrush = isDark ? DarkLabelBrush : LightLabelBrush;
            InvalidateVisual();
        }

        public void Configure(Color accent, Color secondary, bool autoScale, string unitSuffix)
        {
            _areaBrush = CreateFrozenBrush(Color.FromArgb(52, accent.R, accent.G, accent.B));
            _linePen = CreateFrozenPen(accent, 1.6);
            _gridPen = CreateFrozenPen(Color.FromArgb(32, accent.R, accent.G, accent.B), 1.0);
            _secondaryPen = CreateFrozenDashedPen(Color.FromArgb(230, secondary.R, secondary.G, secondary.B), 1.4);
            _autoScale = autoScale;
            _unitSuffix = unitSuffix ?? "%";
            InvalidateVisual();
        }

        public void AddSample(double usageValue, double? temperatureC)
        {
            if (double.IsNaN(usageValue) || double.IsInfinity(usageValue))
                usageValue = 0;

            _usageBuffer[_head] = Math.Max(0, usageValue);
            _tempBuffer[_head] = temperatureC.HasValue && temperatureC.Value > 0 && temperatureC.Value < 140
                ? temperatureC.Value
                : null;

            _head = (_head + 1) % _maxPoints;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 2 || h <= 2) return;

            // 1. Solid opaque background painted atomically first (eliminates any flash/flicker)
            dc.DrawRectangle(_bgBrush, null, new Rect(0, 0, w, h));

            // 2. Horizontal + vertical Task Manager grid lines
            for (int i = 1; i <= 3; i++)
            {
                double y = Math.Round(h * (i / 4.0)) + 0.5;
                dc.DrawLine(_gridPen, new Point(0, y), new Point(w, y));
            }

            int vCount = Math.Max(4, (int)(w / 36));
            double vStep = w / vCount;
            for (int i = 1; i < vCount; i++)
            {
                double x = Math.Round(i * vStep) + 0.5;
                dc.DrawLine(_gridPen, new Point(x, 0), new Point(x, h));
            }

            // 3. Determine vertical scale
            double maxVal = 100.0;
            if (_autoScale)
            {
                double peak = 0;
                for (int i = 0; i < _maxPoints; i++)
                {
                    if (_usageBuffer[i] > peak)
                        peak = _usageBuffer[i];
                }

                if (_unitSuffix == "W")
                {
                    maxVal = peak switch
                    {
                        <= 25 => 25,
                        <= 50 => 50,
                        <= 100 => 100,
                        <= 150 => 150,
                        <= 250 => 250,
                        <= 400 => 400,
                        _ => Math.Ceiling(peak * 1.2)
                    };
                }
                else
                {
                    maxVal = peak switch
                    {
                        <= 100 => 100,
                        <= 512 => 512,
                        <= 1024 => 1024,
                        <= 5120 => 5120,
                        <= 10240 => 10240,
                        <= 51200 => 51200,
                        _ => Math.Ceiling(peak * 1.2)
                    };
                }
            }

            const double padTop = 4;
            const double padBottom = 1;
            double usableH = Math.Max(1, h - padTop - padBottom);
            double stepX = w / (_maxPoints - 1);

            // 4. Build frozen StreamGeometries for usage area + usage stroke
            var areaGeom = new StreamGeometry();
            var lineGeom = new StreamGeometry();

            using (var areaCtx = areaGeom.Open())
            using (var lineCtx = lineGeom.Open())
            {
                for (int i = 0; i < _maxPoints; i++)
                {
                    int bufIdx = (_head + i) % _maxPoints;
                    double x = i * stepX;
                    double ratio = Math.Clamp(_usageBuffer[bufIdx] / maxVal, 0, 1);
                    double y = padTop + usableH * (1.0 - ratio);
                    var pt = new Point(x, y);

                    if (i == 0)
                    {
                        areaCtx.BeginFigure(new Point(0, h), isFilled: true, isClosed: true);
                        areaCtx.LineTo(pt, isStroked: false, isSmoothJoin: false);
                        lineCtx.BeginFigure(pt, isFilled: false, isClosed: false);
                    }
                    else
                    {
                        areaCtx.LineTo(pt, isStroked: false, isSmoothJoin: false);
                        lineCtx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                    }
                }

                areaCtx.LineTo(new Point(w, h), isStroked: false, isSmoothJoin: false);
            }

            areaGeom.Freeze();
            lineGeom.Freeze();

            dc.DrawGeometry(_areaBrush, null, areaGeom);
            dc.DrawGeometry(null, _linePen, lineGeom);

            // 5. Optional dashed temperature line (0..100 °C)
            bool hasTemp = false;
            var tempGeom = new StreamGeometry();
            using (var tempCtx = tempGeom.Open())
            {
                bool figureOpen = false;
                for (int i = 0; i < _maxPoints; i++)
                {
                    int bufIdx = (_head + i) % _maxPoints;
                    double? t = _tempBuffer[bufIdx];
                    if (t.HasValue)
                    {
                        double x = i * stepX;
                        double ratio = Math.Clamp(t.Value / 100.0, 0, 1);
                        double y = padTop + usableH * (1.0 - ratio);
                        var pt = new Point(x, y);
                        if (!figureOpen)
                        {
                            tempCtx.BeginFigure(pt, isFilled: false, isClosed: false);
                            figureOpen = true;
                        }
                        else
                        {
                            tempCtx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                        }
                        hasTemp = true;
                    }
                    else
                    {
                        figureOpen = false;
                    }
                }
            }

            if (hasTemp)
            {
                tempGeom.Freeze();
                dc.DrawGeometry(null, _secondaryPen, tempGeom);
            }

            // 6. Scale hint label (top-right)
            string scaleText = _autoScale ? FormatAutoScaleLabel(maxVal) : $"100{_unitSuffix}";
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var formatted = new FormattedText(
                scaleText,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                9.5,
                _labelBrush,
                dpi);
            dc.DrawText(formatted, new Point(Math.Max(2, w - formatted.Width - 4), 2));
        }

        private string FormatAutoScaleLabel(double maxVal)
        {
            if (_unitSuffix == "KB/s")
            {
                if (maxVal >= 1024)
                    return $"{maxVal / 1024:0.#} MB/s";
                return $"{maxVal:0} KB/s";
            }
            return $"{maxVal:0}{_unitSuffix}";
        }

        private static SolidColorBrush CreateFrozenBrush(Color color)
        {
            var b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }

        private static Pen CreateFrozenPen(Color color, double thickness)
        {
            var p = new Pen(CreateFrozenBrush(color), thickness)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            p.Freeze();
            return p;
        }

        private static Pen CreateFrozenDashedPen(Color color, double thickness)
        {
            var p = new Pen(CreateFrozenBrush(color), thickness)
            {
                DashStyle = new DashStyle([3, 2], 0),
                LineJoin = PenLineJoin.Round
            };
            p.Freeze();
            return p;
        }
    }
}
