using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Opoka.App.Controls;

/// <summary>Lightweight live chart: smooth curve + gradient area, drawn directly (no chart library, no visual tree per point).</summary>
public sealed class Sparkline : FrameworkElement
{
    readonly List<double> _values = [];

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0xA7, 0x8B, 0xFA)), FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    /// <summary>Fixed maximum (e.g. 100 for percentages). NaN = auto-scale to the data.</summary>
    public double Max { get; set; } = 100;
    public int Capacity { get; set; } = 60;
    public bool ShowGrid { get; set; } = true;
    public double StrokeThickness { get; set; } = 1.6;

    public void Push(double v)
    {
        if (double.IsNaN(v)) return;
        _values.Add(v);
        if (_values.Count > Capacity) _values.RemoveAt(0);
        InvalidateVisual();
    }

    public void SetValues(IEnumerable<double> values)
    {
        _values.Clear();
        _values.AddRange(values.Where(v => !double.IsNaN(v)));
        InvalidateVisual();
    }

    public void Clear() { _values.Clear(); InvalidateVisual(); }

    static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)), 1) { DashStyle = new DashStyle([2, 4], 0) });
    static Pen Freeze(Pen p) { p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (ShowGrid)
            for (int i = 1; i <= 3; i++) { double y = Math.Round(h * i / 4) + 0.5; dc.DrawLine(GridPen, new Point(0, y), new Point(w, y)); }
        if (_values.Count < 2) return;

        double max = double.IsNaN(Max) ? Math.Max(1e-9, _values.Max() * 1.15) : Max;
        double step = w / (Capacity - 1);
        double x0 = w - (_values.Count - 1) * step;
        Point P(int i) => new(x0 + i * step, h - Math.Clamp(_values[i] / max, 0, 1) * (h - 2) - 1);

        var last = P(_values.Count - 1);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var l = line.Open())
        using (var a = area.Open())
        {
            var p0 = P(0);
            l.BeginFigure(p0, false, false);
            a.BeginFigure(new Point(p0.X, h), true, true);
            a.LineTo(p0, false, false);
            for (int i = 1; i < _values.Count; i++)
            {
                var prev = P(i - 1); var cur = P(i);
                var mid = new Point((prev.X + cur.X) / 2, (prev.Y + cur.Y) / 2);
                l.QuadraticBezierTo(prev, mid, true, true);
                a.QuadraticBezierTo(prev, mid, false, true);
            }
            l.LineTo(last, true, true);
            a.LineTo(last, false, true);
            a.LineTo(new Point(last.X, h), false, false);
        }
        line.Freeze(); area.Freeze();

        var c = (Stroke as SolidColorBrush)?.Color ?? Colors.MediumPurple;
        var fill = new LinearGradientBrush(Color.FromArgb(0x55, c.R, c.G, c.B), Color.FromArgb(0x00, c.R, c.G, c.B), 90);
        fill.Freeze();
        dc.DrawGeometry(fill, null, area);
        var pen = new Pen(Stroke, StrokeThickness) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
        dc.DrawEllipse(Stroke, null, last, 2.6, 2.6);
    }
}

/// <summary>Circular gauge (0–100) with an eased value transition.</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public double Thickness { get; set; } = 6;

    public void AnimateTo(double v)
    {
        v = Math.Clamp(double.IsNaN(v) ? 0 : v, 0, 100);
        if (!Motion.Enabled) { BeginAnimation(ValueProperty, null); Value = v; return; }
        BeginAnimation(ValueProperty, new DoubleAnimation(v, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    static readonly Pen Track = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), 6));
    static Pen Freeze(Pen p) { p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2 - Thickness / 2;
        var track = Track.Clone(); track.Thickness = Thickness;
        dc.DrawEllipse(null, track, c, r, r);
        double v = Math.Clamp(Value, 0, 100);
        if (v <= 0.1) return;
        double ang = v / 100 * 359.99 * Math.PI / 180;
        var start = new Point(c.X, c.Y - r);
        var end = new Point(c.X + r * Math.Sin(ang), c.Y - r * Math.Cos(ang));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(r, r), 0, v > 50, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }
}

/// <summary>The OPOKA mark: a 5×5 dot-matrix "O" with a lit violet core, echoing the dot-grid identity.</summary>
public sealed class PixelLogo : FrameworkElement
{
    static readonly string[] Pattern = [".###.", "#...#", "#.@.#", "#...#", ".##@."];

    protected override void OnRender(DrawingContext dc)
    {
        double cell = Math.Min(ActualWidth, ActualHeight) / 5;
        double pad = cell * 0.16;
        var white = new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF8));
        var violet = (Brush)FindResource("AccentBright");
        var dim = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 5; x++)
            {
                var ch = Pattern[y][x];
                var brush = ch switch { '#' => white, '@' => violet, _ => dim };
                var size = ch == '.' ? cell * 0.25 : cell - pad * 2;
                var off = (cell - size) / 2;
                dc.DrawRoundedRectangle(brush, null, new Rect(x * cell + off, y * cell + off, size, size), cell * 0.12, cell * 0.12);
            }
    }
}

/// <summary>Honours the Windows "Animation effects" setting and OPOKA's own animation toggle.</summary>
public static class Motion
{
    public static bool Enabled => SystemParameters.ClientAreaAnimation && Opoka.Core.Common.AppSettings.Current.Animations;
}
