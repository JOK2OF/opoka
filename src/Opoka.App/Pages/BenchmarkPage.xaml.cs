using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Opoka.App.Controls;
using Opoka.App.Infrastructure;
using Opoka.Core.Benchmark;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App.Pages;

public partial class BenchmarkPage : UserControl
{
    public sealed class SessionVm(BenchmarkSession s) : Observable
    {
        public BenchmarkSession S { get; } = s;
        public string Name => S.Name;
        public string Meta => $"{S.Started:dd/MM HH:mm} · {S.DurationSec:0}s" + (S.Process != null ? $" · {S.Process}" : "") + (S.Frames is { } f ? $" · {f.AvgFps:0} FPS" : "");
        bool _cmp;
        public bool Compare { get => _cmp; set => Set(ref _cmp, value); }
    }

    readonly BenchmarkRecorder _rec = BenchmarkRecorder.Shared;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    List<SessionVm> _sessions = [];
    int _limit;

    public BenchmarkPage()
    {
        InitializeComponent();
        _tick.Tick += (_, _) => Tick();
        Loaded += (_, _) => { LoadSessions(); SyncButton(); if (_rec.IsRecording) _tick.Start(); };
        Unloaded += (_, _) => { if (!_rec.IsRecording) _tick.Stop(); };
        ShowEmpty();
    }

    void LoadSessions(Guid? select = null)
    {
        _sessions = BenchmarkStore.Default.Load().Select(s => new SessionVm(s)).ToList();
        Sessions.ItemsSource = _sessions;
        Sessions.SelectedItem = _sessions.FirstOrDefault(s => s.S.Id == select) ?? _sessions.FirstOrDefault();
        if (_sessions.Count == 0) ShowEmpty();
    }

    void ShowEmpty()
    {
        Detail.Children.Clear();
        Detail.Children.Add(Kit.Text("No session yet", "H2"));
        Detail.Children.Add(Kit.Text("Start a recording, play for the chosen duration, then compare sessions recorded before and after applying a preset. " +
            "CPU, GPU, RAM and temperatures are always recorded. FPS, 1% low and frame times are recorded only while PresentMon capture is running (Gaming Overlay page) — OPOKA never estimates them.", "Body"));
    }

    void SyncButton() => RecordText.Text = _rec.IsRecording ? "Stop & save" : "Start recording";

    async void Record_Click(object s, RoutedEventArgs e)
    {
        if (_rec.IsRecording) { StopAndSave(); return; }
        var pm = HardwareMonitor.Shared.PresentMon;
        if (pm.Status != FpsSourceStatus.Running && !await Ui.ConfirmAsync("Record without FPS?",
                $"FPS capture is not running ({pm.StatusText}). The session will contain CPU/GPU/RAM/temperature data only. Start PresentMon from the Gaming Overlay page to record frame times.", "Record anyway"))
            return;
        _limit = int.Parse((string)((ComboBoxItem)Duration.SelectedItem).Tag);
        _rec.Start(NameBox.Text, NotesBox.Text);
        _tick.Start();
        SyncButton();
    }

    void Tick()
    {
        Elapsed.Text = _rec.Elapsed.ToString(@"mm\:ss");
        var fs = _rec.LiveFrameStats();
        var snap = HardwareMonitor.Shared.Last;
        LiveStats.Text = (_rec.IsRecording ? "● Recording  " : "") +
            (fs != null ? $"Avg {fs.AvgFps:0} FPS · 1% low {fs.OnePercentLow:0} · {fs.Frames} frames" : "No frame data") +
            (snap != null ? $"   ·   CPU {snap.CpuPercent:0}%  GPU {Res.Na(snap.GpuPercent, "0", "%")}" : "");
        if (_rec.IsRecording && _limit > 0 && _rec.Elapsed.TotalSeconds >= _limit) StopAndSave();
    }

    void StopAndSave()
    {
        var s = _rec.Stop();
        _tick.Stop();
        SyncButton();
        LiveStats.Text = $"Saved \"{s.Name}\"";
        Ui.Toast("Benchmark saved", $"{s.Name} · {s.Samples.Count} samples · {s.Frametimes.Count} frames", ToastKind.Success);
        LoadSessions(s.Id);
    }

    void Session_Selected(object s, SelectionChangedEventArgs e)
    {
        if (_sessions.Count(x => x.Compare) == 2) return;
        if (Sessions.SelectedItem is SessionVm vm) ShowSession(vm.S);
    }

    void Compare_Click(object s, RoutedEventArgs e)
    {
        var chosen = _sessions.Where(x => x.Compare).ToList();
        if (chosen.Count > 2) { ((SessionVm)((FrameworkElement)s).DataContext).Compare = false; Ui.Toast("Compare two sessions at a time"); return; }
        if (chosen.Count == 2) ShowCompare(chosen.OrderBy(x => x.S.Started).First().S, chosen.OrderBy(x => x.S.Started).Last().S);
        else if (Sessions.SelectedItem is SessionVm vm) ShowSession(vm.S);
    }

    static string N(double? v, string f = "0.0") => v is { } x ? x.ToString(f) : "—";

    void Table(IEnumerable<string[]> rows, string[] header)
    {
        var g = new Grid { Margin = new Thickness(0, 8, 0, 12) };
        for (int c = 0; c < header.Length; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(1.4, GridUnitType.Star) : new GridLength(1, GridUnitType.Star) });
        int r = 0;
        foreach (var row in new[] { header }.Concat(rows))
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < row.Length; c++)
            {
                var t = r == 0 ? Kit.Text(row[c], "Overline") : Kit.Text(row[c], c == 0 ? "Body" : "MonoText");
                if (r > 0 && c > 0) t.Foreground = Res.Brush(row[c].StartsWith('+') ? "Success" : row[c].StartsWith('−') ? "Danger" : "Text1");
                t.Margin = new Thickness(0, 0, 0, 7);
                Grid.SetRow(t, r); Grid.SetColumn(t, c);
                g.Children.Add(t);
            }
            r++;
        }
        Detail.Children.Add(g);
    }

    void Chart(string label, IEnumerable<double> values, string brush, double max = 100)
    {
        var v = values.ToList();
        if (v.Count < 2) return;
        Detail.Children.Add(Kit.Text(label, "Overline"));
        var sp = new Sparkline { Height = 70, Capacity = v.Count, Max = max, Stroke = Res.Brush(brush), Margin = new Thickness(0, 6, 0, 14) };
        sp.SetValues(v);
        Detail.Children.Add(sp);
    }

    void ShowSession(BenchmarkSession s)
    {
        Detail.Children.Clear();
        Detail.Children.Add(Kit.Text(s.Name, "H1", 22));
        Detail.Children.Add(Kit.Text($"{s.Started:F} · {s.DurationSec:0} s · {s.Samples.Count} samples · {s.Process ?? "no FPS source"}", "Caption"));
        if (s.Notes.Length > 0) Detail.Children.Add(Kit.Text(s.Notes, "Body"));
        Detail.Children.Add(Kit.Text($"{s.Machine} · {s.Windows}", "Caption"));

        var f = s.Frames;
        if (f != null)
            Table([
                ["Average FPS", N(f.AvgFps)], ["1% low (avg of slowest 1%)", N(f.OnePercentLow)],
                ["0.1% low", f.PointOnePercentLow is { } p ? N(p) : $"needs ≥ {FrameStats.MinFramesForPointOne} frames"],
                ["Avg frame time", N(f.AvgFrametimeMs, "0.00") + " ms"], ["99th percentile frame time", N(f.P99FrametimeMs, "0.00") + " ms"],
                ["Frame time std. deviation", N(f.StdDevMs, "0.00") + " ms"], ["Frames", f.Frames.ToString("N0")],
            ], ["FRAMES", "VALUE"]);
        else Detail.Children.Add(Kit.Text("\nNo FPS statistics: fewer than 100 frames were captured (PresentMon was not running, or no game was in the foreground).", "Body", fg: Res.Brush("Warning")));

        string[] Row(string n, MetricStats? m, string u) => [n, N(m?.Avg) + u, N(m?.Min) + u, N(m?.Max) + u];
        Table([Row("CPU usage", s.Cpu, "%"), Row("GPU usage", s.Gpu, "%"), Row("RAM usage", s.Ram, "%"), Row("GPU temperature", s.GpuTemp, "°C")], ["HARDWARE", "AVG", "MIN", "MAX"]);

        if (s.Frametimes.Count > 1) Chart("FRAME TIME (ms)", s.Frametimes, "AccentBright", double.NaN);
        Chart("CPU %", s.Samples.Select(x => x.Cpu), "AccentBright");
        Chart("GPU %", s.Samples.Select(x => x.Gpu ?? double.NaN), "Info");

        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Btn(string t, RoutedEventHandler h, string style = "GhostButton") { var b = new Button { Content = t, Style = (Style)FindResource(style), Margin = new Thickness(0, 0, 8, 8) }; b.Click += h; buttons.Children.Add(b); }
        Btn("Export CSV", (_, _) => Export(s, "csv"));
        Btn("Export JSON", (_, _) => Export(s, "json"));
        Btn("Delete", async (_, _) =>
        {
            if (!await Ui.ConfirmAsync("Delete session?", s.Name, "Delete", danger: true)) return;
            BenchmarkStore.Default.Delete(s); LoadSessions();
        }, "DangerButton");
        Detail.Children.Add(buttons);
    }

    void ShowCompare(BenchmarkSession a, BenchmarkSession b)
    {
        Detail.Children.Clear();
        Detail.Children.Add(Kit.Text("Comparison", "H1", 22));
        Detail.Children.Add(Kit.Text($"A = {a.Name} ({a.Started:g})   ·   B = {b.Name} ({b.Started:g})", "Caption"));
        Detail.Children.Add(Kit.Text("Differences are computed from recorded data only. Run comparable scenes for comparable results.", "Caption"));

        // higherIsBetter decides whether a positive delta is shown as an improvement (+, green) or regression (−, red).
        string[] Row(string name, double? va, double? vb, bool higherIsBetter, string unit = "")
        {
            if (va is not { } x || vb is not { } y) return [name, N(va) + unit, N(vb) + unit, "—"];
            var d = y - x;
            var pct = x != 0 ? $" ({d / x * 100:+0.0;-0.0}%)" : "";
            var better = higherIsBetter ? d > 0 : d < 0;
            var sign = Math.Abs(d) < 1e-9 ? "" : better ? "+" : "−";
            return [name, N(x) + unit, N(y) + unit, $"{sign}{Math.Abs(d):0.0}{unit}{pct}"];
        }
        Table([
            Row("Average FPS", a.Frames?.AvgFps, b.Frames?.AvgFps, true),
            Row("1% low", a.Frames?.OnePercentLow, b.Frames?.OnePercentLow, true),
            Row("0.1% low", a.Frames?.PointOnePercentLow, b.Frames?.PointOnePercentLow, true),
            Row("Avg frame time", a.Frames?.AvgFrametimeMs, b.Frames?.AvgFrametimeMs, false, " ms"),
            Row("Frame time std. dev.", a.Frames?.StdDevMs, b.Frames?.StdDevMs, false, " ms"),
            Row("CPU usage (avg)", a.Cpu?.Avg, b.Cpu?.Avg, false, "%"),
            Row("GPU usage (avg)", a.Gpu?.Avg, b.Gpu?.Avg, true, "%"),
            Row("RAM usage (avg)", a.Ram?.Avg, b.Ram?.Avg, false, "%"),
            Row("GPU temperature (avg)", a.GpuTemp?.Avg, b.GpuTemp?.Avg, false, "°C"),
        ], ["METRIC", "A", "B", "B vs A"]);
    }

    static void Export(BenchmarkSession s, string kind)
    {
        var dlg = new SaveFileDialog { Filter = kind == "csv" ? "CSV (*.csv)|*.csv" : "JSON (*.json)|*.json", FileName = string.Concat(s.Name.Split(System.IO.Path.GetInvalidFileNameChars())) + "." + kind };
        if (dlg.ShowDialog() != true) return;
        System.IO.File.WriteAllText(dlg.FileName, kind == "csv" ? s.ToCsv() : JsonSerializer.Serialize(s, Json.Options));
        Ui.Toast("Exported", dlg.FileName, ToastKind.Success);
    }
}
