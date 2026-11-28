using System.Windows;
using System.Windows.Controls;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App.Pages;

public partial class HardwarePage : UserControl
{
    readonly Dictionary<string, TextBlock> _v = [];
    readonly List<(ProgressBar bar, TextBlock text)> _cores = [];
    IDisposable? _sub;

    public HardwarePage()
    {
        InitializeComponent();
        var si = SystemInfo.Current;
        CpuName.Text = si.CpuName;
        GpuName.Text = si.PrimaryGpu?.Name ?? "No GPU detected";

        Stat(CpuStats, "cpu.freq", "Frequency"); Stat(CpuStats, "cpu.temp", "Temperature", "OPOKA reads no CPU temperature: on modern AMD/Intel CPUs it requires a kernel driver, which OPOKA intentionally does not install.");
        Stat(CpuStats, "cpu.power", "Package power", "Requires a kernel sensor driver — not installed by OPOKA.");
        Stat(CpuStats, "cpu.cores", "Cores / threads"); Stat(CpuStats, "cpu.base", "Base clock"); Stat(CpuStats, "cpu.peak", "Session peak");
        _v["cpu.cores"].Text = $"{si.CpuCores} / {si.CpuThreads}";
        _v["cpu.base"].Text = $"{si.CpuBaseMhz} MHz";
        _v["cpu.temp"].Text = "N/A"; _v["cpu.power"].Text = "N/A";

        foreach (var (k, l) in new[] { ("gpu.temp", "Edge temp"), ("gpu.hot", "Hotspot"), ("gpu.memtemp", "VRAM temp"), ("gpu.core", "Core clock"), ("gpu.mem", "Memory clock"), ("gpu.vram", "VRAM"), ("gpu.power", "Power"), ("gpu.fan", "Fan"), ("gpu.peak", "Session peak") })
            Stat(GpuStats, k, l);
        foreach (var (k, l) in new[] { ("ram.used", "Used"), ("ram.free", "Available"), ("ram.total", "Total"), ("ram.pct", "Load") }) Stat(RamStats, k, l);
        foreach (var (k, l) in new[] { ("net.down", "Download"), ("net.up", "Upload"), ("net.peakdown", "Peak ↓"), ("net.peakup", "Peak ↑") }) Stat(NetStats, k, l);

        for (int i = 0; i < si.CpuThreads; i++)
        {
            var bar = new ProgressBar { Maximum = 100, Height = 4, Margin = new Thickness(0, 3, 8, 0) };
            var t = Kit.Text($"T{i}", "Caption", 10);
            Cores.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 0, 8), Children = { t, bar } });
            _cores.Add((bar, t));
        }

        Volumes.ItemsSource = SystemInfo.Drives().Select(d => new { Title = $"{d.Name} {d.Label} · {d.Format}".Trim(), Percent = d.UsedPercent, Text = $"{Format.Bytes(d.Used)} / {Format.Bytes(d.Total)}" }).ToList();
        Loaded += (_, _) => _sub = HardwareMonitor.Shared.Subscribe(s => Dispatcher.BeginInvoke(() => OnSample(s)));
        Unloaded += (_, _) => { _sub?.Dispose(); _sub = null; };
    }

    void Stat(Panel host, string key, string label, string? tip = null)
    {
        var v = Kit.Text("—", "H3", 15); v.FontFamily = (System.Windows.Media.FontFamily)FindResource("Display");
        var sp = Kit.Stack(Kit.Text(label, "Caption"), v);
        sp.Margin = new Thickness(0, 0, 10, 12);
        if (tip != null) sp.ToolTip = tip;
        host.Children.Add(sp);
        _v[key] = v;
    }

    double _cpuPeak, _gpuPeak, _downPeak, _upPeak;

    void OnSample(HardwareSnapshot s)
    {
        CpuNow.Text = $"{s.CpuPercent:0}%";
        CpuChart.Push(s.CpuPercent);
        _cpuPeak = Math.Max(_cpuPeak, s.CpuPercent);
        _v["cpu.freq"].Text = Res.Na(s.CpuMhz, "0", " MHz");
        _v["cpu.peak"].Text = $"{_cpuPeak:0}%";
        for (int i = 0; i < Math.Min(_cores.Count, s.CorePercents.Length); i++) { _cores[i].bar.Value = s.CorePercents[i]; _cores[i].text.Text = $"T{i}  {s.CorePercents[i]:0}%"; }

        var g = s.Gpu;
        GpuNow.Text = Res.Na(s.GpuPercent, "0", "%");
        if (s.GpuPercent is { } gp) { GpuChart.Push(gp); _gpuPeak = Math.Max(_gpuPeak, gp); }
        _v["gpu.temp"].Text = Res.Na(g.TempC, "0", " °C");
        _v["gpu.hot"].Text = Res.Na(g.HotspotC, "0", " °C");
        _v["gpu.memtemp"].Text = Res.Na(g.MemTempC, "0", " °C");
        _v["gpu.core"].Text = Res.Na(g.CoreMhz, "0", " MHz");
        _v["gpu.mem"].Text = Res.Na(g.MemMhz, "0", " MHz");
        _v["gpu.vram"].Text = s.VramUsed is { } vu ? $"{Format.Bytes(vu)}" + (s.VramTotal is { } vt ? $" / {Format.Bytes(vt)}" : "") : "N/A";
        _v["gpu.power"].Text = Res.Na(g.PowerW, "0", " W");
        _v["gpu.fan"].Text = g.FanRpm is { } rpm ? $"{rpm:0} rpm" + (g.FanPercent is { } fp ? $" · {fp:0}%" : "") : Res.Na(g.FanPercent, "0", "%");
        _v["gpu.peak"].Text = $"{_gpuPeak:0}%";
        GpuSource.Text = $"Sensors: {HardwareMonitor.Shared.GpuSensorSource}. Usage and VRAM come from Windows GPU counters (same as Task Manager). N/A = not exposed by this GPU/driver.";

        RamChart.Push(s.RamPercent);
        _v["ram.used"].Text = Format.Bytes(s.RamUsed);
        _v["ram.free"].Text = Format.Bytes(s.RamTotal - s.RamUsed);
        _v["ram.total"].Text = Format.Bytes(s.RamTotal);
        _v["ram.pct"].Text = $"{s.RamPercent:0}%";

        DownChart.Push(s.NetDownBps); UpChart.Push(s.NetUpBps);
        _downPeak = Math.Max(_downPeak, s.NetDownBps); _upPeak = Math.Max(_upPeak, s.NetUpBps);
        _v["net.down"].Text = Format.Rate(s.NetDownBps);
        _v["net.up"].Text = Format.Rate(s.NetUpBps);
        _v["net.peakdown"].Text = Format.Rate(_downPeak);
        _v["net.peakup"].Text = Format.Rate(_upPeak);

        DiskActivity.ItemsSource = s.Disks.Select(d => new { d.Name, Text = $"{d.ActivePercent:0}% active · R {Format.Rate(d.ReadBps)} · W {Format.Rate(d.WriteBps)}" }).ToList();
    }
}
