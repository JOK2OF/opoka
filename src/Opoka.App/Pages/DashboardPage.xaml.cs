using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Opoka.App.Controls;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;
using Opoka.Core.Presets;
using Opoka.Core.Startup;
using Opoka.Core.Tweaks;

namespace Opoka.App.Pages;

public partial class DashboardPage : UserControl
{
    readonly MetricCard _cpu, _gpu, _ram, _net;
    IDisposable? _sub;

    public DashboardPage()
    {
        InitializeComponent();
        _cpu = new MetricCard("CPU", "");
        _gpu = new MetricCard("GPU", "");
        _ram = new MetricCard("Memory", "", strokeKey: "Info");
        _net = new MetricCard("Network", "", "B/s", ring: false, chartMax: double.NaN, strokeKey: "Success");
        foreach (var c in new[] { _cpu, _gpu, _ram, _net }) LiveCards.Children.Add(c);

        AddAction("", "Analyse PC", () => Ui.Navigate("Scan"));
        AddAction("", "Recommended", () => _ = ApplyPreset("opoka-default"));
        AddAction("", "Gaming mode", () => _ = ApplyPreset("opoka-gaming"));
        AddAction("", "Safe cleanup", () => Ui.Navigate("Cleanup"));
        AddAction("", "Manage apps", () => Ui.Navigate("Remove"));
        AddAction("", "Monitoring", () => Ui.Navigate("Hardware"));

        FillSpecs();
        Loaded += (_, _) => { _sub = HardwareMonitor.Shared.Subscribe(s => Dispatcher.BeginInvoke(() => OnSample(s))); _ = RefreshStateAsync(); };
        Unloaded += (_, _) => { _sub?.Dispose(); _sub = null; };
    }

    void AddAction(string glyph, string label, Action act)
    {
        var sp = new StackPanel();
        var ic = Kit.Icon(glyph, Res.Brush("AccentBright"), 17); ic.HorizontalAlignment = HorizontalAlignment.Left;
        sp.Children.Add(ic);
        var t = Kit.Text(label, "H3"); t.FontSize = 12.5; t.Margin = new Thickness(0, 10, 0, 0);
        sp.Children.Add(t);
        var b = new Button { Content = sp, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 8, 8) };
        b.Click += (_, _) => act();
        QuickActions.Children.Add(b);
    }

    async Task ApplyPreset(string id)
    {
        var p = PresetManager.BuiltIns.First(x => x.Id == id);
        if (await ApplyFlow.ReviewAndApplyAsync(p.Tweaks, p.Name) != null) await RefreshStateAsync();
    }

    void FillSpecs()
    {
        var si = SystemInfo.Current;
        var gpu = si.PrimaryGpu;
        var rows = new (string, string)[]
        {
            ("Computer", si.ComputerName),
            ("Windows", $"{si.Os.Friendly} · build {si.Os.BuildText}"),
            ("Processor", si.CpuName),
            ("Cores", $"{si.CpuCores} cores · {si.CpuThreads} threads · {si.CpuBaseMhz} MHz base"),
            ("Graphics", gpu == null ? "N/A" : $"{gpu.Name}" + (gpu.VramBytes > 0 ? $" · {Format.Bytes(gpu.VramBytes)}" : "")),
            ("Memory", Format.Bytes(si.RamBytes) + " installed"),
            ("Uptime", Format.Duration(SystemInfo.Uptime)),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            SpecGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Kit.Text(rows[i].Item1, "Caption"); l.Margin = new Thickness(0, 0, 0, 9);
            var v = Kit.Text(rows[i].Item2, "H3"); v.FontWeight = FontWeights.Normal; v.FontSize = 12.5;
            Grid.SetRow(l, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
            SpecGrid.Children.Add(l); SpecGrid.Children.Add(v);
        }
        Drives.ItemsSource = SystemInfo.Drives().Select(d => new
        {
            Title = $"{d.Name} {d.Label}".Trim(), Percent = d.UsedPercent,
            Text = $"{Format.Bytes(d.Free)} free / {Format.Bytes(d.Total)}",
        }).ToList();
    }

    void OnSample(HardwareSnapshot s)
    {
        _cpu.Update(s.CpuPercent, $"{s.CpuPercent:0}%", s.CpuMhz is { } mhz ? $"{mhz / 1000:0.00} GHz · temp N/A" : "Frequency N/A", s.CpuPercent);
        var gpuSub = string.Join(" · ", new[] { s.Gpu.TempC is { } t ? $"{t:0}°C" : "temp N/A", s.Gpu.CoreMhz is { } c ? $"{c:0} MHz" : null }.Where(x => x != null));
        _gpu.Update(s.GpuPercent, s.GpuPercent is { } g ? $"{g:0}%" : "N/A", gpuSub, s.GpuPercent);
        _ram.Update(s.RamPercent, $"{s.RamPercent:0}%", $"{Format.Bytes(s.RamUsed)} of {Format.Bytes(s.RamTotal)}", s.RamPercent);
        _net.Update(s.NetDownBps, Format.Rate(s.NetDownBps), $"↓ download · ↑ {Format.Rate(s.NetUpBps)}");
    }

    async Task RefreshStateAsync()
    {
        var (recommended, applied, procs, startup, warnings) = await Task.Run(() =>
        {
            var def = PresetManager.BuiltIns.First(p => p.Id == "opoka-default");
            int rec = def.Tweaks.Select(TweakEngine.Plan).Count(p => p.State is TweakState.NotApplied or TweakState.Partial);
            int app = TweakEngine.Default.History.All.Count(e => e.CanRestore);
            int pc = Process.GetProcesses().Length;
            int st = StartupManager.List().Count(i => i.Enabled);
            for (int i = 0; i < 50 && HardwareMonitor.Shared.Last == null; i++) Thread.Sleep(100); // sensor source is known after the first sample
            var warn = new List<string>();
            foreach (var d in SystemInfo.Drives().Where(d => d.UsedPercent > 90)) warn.Add($"{d.Name} is {d.UsedPercent:0}% full");
            if (Native_MemoryLoad() > 90) warn.Add("Memory usage above 90%");
            return (rec, app, pc, st, warn);
        });

        StatApplied.Text = applied.ToString();
        StatRecommended.Text = recommended.ToString();
        if (warnings.Count > 0) { HealthText.Text = "Needs attention"; HealthDot.Fill = Res.Brush("Warning"); HealthSub.Text = string.Join(" · ", warnings) + ". Open PC Scan for details."; }
        else if (recommended > 0) { HealthText.Text = "Can be improved"; HealthDot.Fill = Res.Brush("AccentBright"); HealthSub.Text = $"{recommended} safe, reversible change(s) from OPOKA DEFAULT are not applied yet. Nothing changes until you review and confirm."; }
        else { HealthText.Text = "Optimised"; HealthDot.Fill = Res.Brush("Success"); HealthSub.Text = "The OPOKA DEFAULT configuration is fully applied. Run a PC Scan for a deeper look."; }

        StateList.ItemsSource = new[]
        {
            Row("Running processes", procs.ToString()),
            Row("Startup programs enabled", startup.ToString(), startup > 8 ? "Warning" : "Text1"),
            Row("Recommended changes", recommended.ToString(), recommended > 0 ? "AccentBright" : "Success"),
            Row("OPOKA changes active", applied.ToString()),
            Row("Detected issues", warnings.Count.ToString(), warnings.Count > 0 ? "Warning" : "Success"),
            Row("Privileges", Elevation.IsAdmin ? "Administrator" : "Standard user", Elevation.IsAdmin ? "Success" : "Text2"),
            Row("Sensor source", HardwareMonitor.Shared.GpuSensorSource),
        };
    }

    static uint Native_MemoryLoad() => (uint)(HardwareMonitor.Shared.Last?.RamPercent ?? 0);

    static object Row(string label, string value, string brush = "Text1") => new { Label = label, Value = value, Brush = Res.Brush(brush) };

    void Scan_Click(object s, RoutedEventArgs e) => Ui.Navigate("Scan");
    void Recommended_Click(object s, RoutedEventArgs e) => _ = ApplyPreset("opoka-default");
}
