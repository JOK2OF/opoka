using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Opoka.App.Controls;
using Opoka.Core.Benchmark;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App.Overlay;

/// <summary>The overlay content. Rebuilt when the layout changes, values updated in place on each sample.</summary>
public sealed class OverlayView : Border
{
    public sealed record MetricDef(string Key, string Label, Func<HardwareSnapshot, string> Value, Func<HardwareSnapshot, double?>? Chart = null, double ChartMax = 100);

    public static readonly MetricDef[] Metrics =
    [
        new("FPS", "FPS", s => s.Fps is { } f ? $"{f:0}" : "—", s => s.Fps, double.NaN),
        new("Frametime", "FRAME", s => s.FrametimeMs is { } f ? $"{f:0.0} ms" : "—", s => s.FrametimeMs, double.NaN),
        new("CPU", "CPU", s => $"{s.CpuPercent:0}%", s => s.CpuPercent),
        new("CPUClock", "CPU CLK", s => s.CpuMhz is { } m ? $"{m:0} MHz" : "N/A"),
        new("CPUTemp", "CPU TEMP", s => s.CpuTempC is { } t ? $"{t:0}°C" : "N/A"),
        new("GPU", "GPU", s => s.GpuPercent is { } g ? $"{g:0}%" : "N/A", s => s.GpuPercent),
        new("GPUTemp", "GPU TEMP", s => s.Gpu.TempC is { } t ? $"{t:0}°C" : "N/A"),
        new("GPUClock", "GPU CLK", s => s.Gpu.CoreMhz is { } m ? $"{m:0} MHz" : "N/A"),
        new("RAM", "RAM", s => $"{s.RamUsed / 1073741824.0:0.0} GB · {s.RamPercent:0}%"),
        new("VRAM", "VRAM", s => s.VramUsed is { } v ? $"{v / 1073741824.0:0.0} GB" : "N/A"),
        new("Network", "NET", s => $"↓{Format.Rate(s.NetDownBps)} ↑{Format.Rate(s.NetUpBps)}"),
    ];

    readonly Dictionary<string, (TextBlock value, Sparkline? chart)> _cells = [];
    TextBlock? _rec, _stats;
    OverlayLayout _layout = new();

    public OverlayView() { Apply(AppSettings.Current.Overlay); }

    public void Apply(OverlayLayout layout)
    {
        _layout = layout.Clone();
        _cells.Clear();
        var accent = Brush(layout.AccentColor);
        var text = Brush(layout.TextColor);
        var bg = Color.FromArgb((byte)(Math.Clamp(layout.BackgroundOpacity, 0, 1) * 255), 8, 8, 12);
        Background = new SolidColorBrush(bg);
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, ((SolidColorBrush)accent).Color.R, ((SolidColorBrush)accent).Color.G, ((SolidColorBrush)accent).Color.B));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = layout.Mode == OverlayMode.Compact ? new Thickness(10, 5, 10, 5) : new Thickness(12, 9, 12, 9);
        Opacity = Math.Clamp(layout.Opacity, 0.2, 1);
        LayoutTransform = new ScaleTransform(layout.Scale, layout.Scale);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var font = (FontFamily)Application.Current.FindResource("Display");
        var chosen = Metrics.Where(m => layout.Metrics.Contains(m.Key)).ToList();

        if (layout.Mode == OverlayMode.Compact)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var m in chosen)
            {
                row.Children.Add(new TextBlock { Text = m.Label, Foreground = accent, FontFamily = font, FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(row.Children.Count == 0 ? 0 : 12, 0, 5, 0) });
                var v = new TextBlock { Text = "—", Foreground = text, FontFamily = font, FontSize = 14, FontWeight = FontWeights.SemiBold };
                row.Children.Add(v);
                _cells[m.Key] = (v, null);
            }
            Child = row;
            return;
        }

        var stack = new StackPanel { MinWidth = 170 };
        if (layout.Mode == OverlayMode.Benchmark)
        {
            _rec = new TextBlock { Foreground = Brush("#F87171"), FontFamily = font, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            _stats = new TextBlock { Foreground = text, FontFamily = font, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 6) };
            stack.Children.Add(_rec); stack.Children.Add(_stats);
        }
        foreach (var m in chosen)
        {
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = m.Label, Foreground = accent, FontFamily = font, FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var v = new TextBlock { Text = "—", Foreground = text, FontFamily = font, FontSize = m.Key == "FPS" ? 20 : 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(v, 1);
            g.Children.Add(v);
            stack.Children.Add(g);
            Sparkline? chart = null;
            if (m.Chart != null && m.Key is "FPS" or "Frametime" or "GPU" or "CPU")
            {
                chart = new Sparkline { Height = m.Key is "FPS" or "Frametime" ? 26 : 16, Capacity = 50, Max = m.ChartMax, Stroke = accent, ShowGrid = false, StrokeThickness = 1.3, Margin = new Thickness(0, 1, 0, 3) };
                stack.Children.Add(chart);
            }
            _cells[m.Key] = (v, chart);
        }
        Child = stack;
    }

    public void Update(HardwareSnapshot s)
    {
        foreach (var m in Metrics)
        {
            if (!_cells.TryGetValue(m.Key, out var c)) continue;
            c.value.Text = m.Value(s);
            if (c.chart != null && m.Chart?.Invoke(s) is { } v) c.chart.Push(v);
        }
        if (_layout.Mode != OverlayMode.Benchmark || _rec == null || _stats == null) return;
        var rec = BenchmarkRecorder.Shared;
        _rec.Text = rec.IsRecording ? $"● REC  {rec.Elapsed:mm\\:ss}" : "○ BENCHMARK IDLE";
        _stats.Text = rec.LiveFrameStats() is { } fs ? $"AVG {fs.AvgFps:0}   1% {fs.OnePercentLow:0}" + (fs.PointOnePercentLow is { } p ? $"   0.1% {p:0}" : "") : "AVG —   1% —";
    }

    static Brush Brush(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return Brushes.White; }
    }
}
