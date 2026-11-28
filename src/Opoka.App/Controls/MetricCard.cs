using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Opoka.App.Infrastructure;

namespace Opoka.App.Controls;

/// <summary>Live metric tile: label, big value, ring gauge, sparkline and session min/max.</summary>
public sealed class MetricCard : Border
{
    readonly TextBlock _value, _sub, _minmax, _ringText;
    readonly RingGauge _ring;
    public Sparkline Chart { get; }
    double _min = double.MaxValue, _max = double.MinValue;
    readonly string _unit;

    public MetricCard(string title, string glyph, string unit = "%", bool ring = true, double chartMax = 100, string? strokeKey = null)
    {
        _unit = unit;
        Style = (Style)Application.Current.FindResource("CardHover");
        Padding = new Thickness(18, 16, 18, 14);
        Margin = new Thickness(0, 0, 14, 14);

        var stroke = Res.Brush(strokeKey ?? "AccentBright");
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Kit.Icon(glyph, stroke, 13));
        var t = Kit.Text(title.ToUpperInvariant(), "Overline"); t.Margin = new Thickness(8, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(t);
        grid.Children.Add(head);

        var vals = new StackPanel { Margin = new Thickness(0, 10, 0, 8) };
        _value = Kit.Text("—", "Metric");
        _sub = Kit.Text(" ", "Caption");
        vals.Children.Add(_value); vals.Children.Add(_sub);
        Grid.SetRow(vals, 1);
        grid.Children.Add(vals);

        _ring = new RingGauge { Width = 50, Height = 50, Stroke = stroke, Thickness = 5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = ring ? Visibility.Visible : Visibility.Collapsed };
        _ringText = Kit.Text("", "Caption"); _ringText.HorizontalAlignment = HorizontalAlignment.Center; _ringText.VerticalAlignment = VerticalAlignment.Center; _ringText.FontSize = 10.5;
        var ringHost = new Grid { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, 0, 0) };
        ringHost.Children.Add(_ring); ringHost.Children.Add(_ringText);
        Grid.SetRowSpan(ringHost, 2);
        grid.Children.Add(ringHost);

        Chart = new Sparkline { Stroke = stroke, Max = chartMax };
        Grid.SetRow(Chart, 2);
        grid.Children.Add(Chart);

        _minmax = Kit.Text("min — · max —", "Caption"); _minmax.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetRow(_minmax, 3);
        grid.Children.Add(_minmax);
        Child = grid;
    }

    /// <summary>value null → sensor not available (shows N/A, chart untouched).</summary>
    public void Update(double? value, string display, string sub, double? ringPercent = null)
    {
        _value.Text = display;
        _sub.Text = sub;
        if (value is { } v)
        {
            Chart.Push(v);
            _min = Math.Min(_min, v); _max = Math.Max(_max, v);
            _minmax.Text = $"min {Fmt(_min)} · max {Fmt(_max)}";
        }
        if (ringPercent is { } r) { _ring.AnimateTo(r); _ringText.Text = $"{r:0}%"; }
    }

    string Fmt(double v) => _unit == "B/s" ? Opoka.Core.Common.Format.Rate(v) : $"{v:0}{_unit}";
}
