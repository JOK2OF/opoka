using System.Diagnostics;
using System.Net.NetworkInformation;
using Opoka.Core.Common;

namespace Opoka.Core.Monitoring;

public sealed record DiskActivity(string Name, double ActivePercent, double ReadBps, double WriteBps);

public sealed record HardwareSnapshot
{
    public DateTime Time { get; init; } = DateTime.Now;
    public double CpuPercent { get; init; }
    public double[] CorePercents { get; init; } = [];
    public double? CpuMhz { get; init; }
    public double? CpuTempC { get; init; } // never populated without a kernel sensor driver — kept explicit for the UI
    public long RamUsed { get; init; }
    public long RamTotal { get; init; }
    public double RamPercent => RamTotal == 0 ? 0 : RamUsed * 100.0 / RamTotal;
    public double? GpuPercent { get; init; }
    public GpuReading Gpu { get; init; } = new();
    public long? VramUsed { get; init; }
    public long? VramTotal { get; init; }
    public double NetDownBps { get; init; }
    public double NetUpBps { get; init; }
    public List<DiskActivity> Disks { get; init; } = [];
    public double? Fps { get; init; }
    public double? FrametimeMs { get; init; }
    public string? FpsProcess { get; init; }
}

/// <summary>
/// One shared sampler for the whole app. It only runs while something is subscribed (a visible page, the
/// overlay or a benchmark) and samples at the user's configured interval, so OPOKA stays idle when hidden.
/// </summary>
public sealed class HardwareMonitor
{
    public static HardwareMonitor Shared { get; } = new();

    public event Action<HardwareSnapshot>? Updated;
    public HardwareSnapshot? Last { get; private set; }
    public IReadOnlyDictionary<int, double> GpuByPid { get; private set; } = new Dictionary<int, double>();
    public string GpuSensorSource => _gpuSensors?.Source ?? "Windows performance counters";
    public PresentMonSource PresentMon { get; } = new();

    readonly object _gate = new();
    int _subscribers;
    CancellationTokenSource? _cts;

    PerformanceCounter? _cpuTotal, _cpuPerf, _diskIdle, _diskRead, _diskWrite;
    PerformanceCounter[] _cores = [];
    readonly PerformanceCounterCategory _physDisk = new("PhysicalDisk");
    Dictionary<string, (CounterSample idle, CounterSample read, CounterSample write)> _diskPrev = [];
    GpuCounters? _gpu;
    IGpuSensors? _gpuSensors;
    bool _initialised;
    long _lastRx, _lastTx;
    DateTime _lastNet;

    public IDisposable Subscribe(Action<HardwareSnapshot> handler)
    {
        Updated += handler;
        lock (_gate) { if (_subscribers++ == 0) Start(); }
        if (Last != null) handler(Last);
        return new Unsub(this, handler);
    }

    sealed class Unsub(HardwareMonitor m, Action<HardwareSnapshot> h) : IDisposable
    {
        bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            m.Updated -= h;
            lock (m._gate) { if (--m._subscribers == 0) m.Stop(); }
        }
    }

    void Start()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            if (!_initialised) Init();
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var s = Sample();
                    Last = s;
                    Updated?.Invoke(s);
                }
                catch (Exception ex) { Log.Error("Monitoring sample failed", ex); }
                try { await Task.Delay(AppSettings.Current.RefreshIntervalMs, ct); } catch (OperationCanceledException) { }
            }
        }, ct);
    }

    void Stop() { _cts?.Cancel(); _cts = null; }

    void Init()
    {
        _initialised = true;
        PerformanceCounter? Pc(string cat, string counter, string inst)
        {
            try { var c = new PerformanceCounter(cat, counter, inst, readOnly: true); c.NextValue(); return c; }
            catch (Exception ex) { Log.Warn($"Counter {cat}\\{counter} unavailable: {ex.Message}"); return null; }
        }
        _cpuTotal = Pc("Processor Information", "% Processor Utility", "_Total") ?? Pc("Processor", "% Processor Time", "_Total");
        _cpuPerf = Pc("Processor Information", "% Processor Performance", "_Total");
        _diskIdle = Pc("PhysicalDisk", "% Idle Time", "_Total");
        _diskRead = Pc("PhysicalDisk", "Disk Read Bytes/sec", "_Total");
        _diskWrite = Pc("PhysicalDisk", "Disk Write Bytes/sec", "_Total");
        try
        {
            _cores = new PerformanceCounterCategory("Processor Information").GetInstanceNames()
                .Where(n => !n.Contains("_Total")).OrderBy(n => int.Parse(n.Split(',')[0])).ThenBy(n => int.Parse(n.Split(',')[1]))
                .Select(n => Pc("Processor Information", "% Processor Utility", n)).OfType<PerformanceCounter>().ToArray();
        }
        catch (Exception ex) { Log.Warn("Per-core counters unavailable: " + ex.Message); }
        try { _gpu = new GpuCounters(); _gpu.Sample(); } catch (Exception ex) { _gpu = null; Log.Warn("GPU counters unavailable: " + ex.Message); }
        _gpuSensors = GpuSensorFactory.Create(SystemInfo.Current.PrimaryGpu?.Name);
        (_lastRx, _lastTx) = NetTotals();
        _lastNet = DateTime.UtcNow;
    }

    HardwareSnapshot Sample()
    {
        var mem = Native.Memory();
        var (gpuPct, perPid, vramUsed) = _gpu?.Sample() ?? (null, new Dictionary<int, double>(), null);
        GpuByPid = perPid;
        GpuReading g = new();
        try { g = _gpuSensors?.Read() ?? new(); } catch (Exception ex) { Log.Warn("GPU sensor read failed: " + ex.Message); }

        var (rx, tx) = NetTotals();
        var now = DateTime.UtcNow;
        var dt = Math.Max(0.001, (now - _lastNet).TotalSeconds);
        double down = Math.Max(0, (rx - _lastRx) / dt), up = Math.Max(0, (tx - _lastTx) / dt);
        (_lastRx, _lastTx, _lastNet) = (rx, tx, now);

        double? perf = _cpuPerf?.NextValue();
        var fps = PresentMon.Current();
        return new HardwareSnapshot
        {
            CpuPercent = Math.Clamp(_cpuTotal?.NextValue() ?? 0, 0, 100),
            CorePercents = _cores.Select(c => (double)Math.Clamp(c.NextValue(), 0, 100)).ToArray(),
            CpuMhz = perf is { } p && SystemInfo.Current.CpuBaseMhz > 0 ? p / 100.0 * SystemInfo.Current.CpuBaseMhz : null,
            RamTotal = (long)mem.ullTotalPhys, RamUsed = (long)(mem.ullTotalPhys - mem.ullAvailPhys),
            GpuPercent = g.Utilization ?? gpuPct,
            Gpu = g,
            VramUsed = g.VramUsed ?? vramUsed,
            VramTotal = g.VramTotal ?? (SystemInfo.Current.PrimaryGpu?.VramBytes is > 0 and var v ? v : null),
            NetDownBps = down, NetUpBps = up,
            Disks = SampleDisks(),
            Fps = fps?.Fps, FrametimeMs = fps?.FrametimeMs, FpsProcess = fps?.Process,
        };
    }

    List<DiskActivity> SampleDisks()
    {
        var list = new List<DiskActivity>();
        try
        {
            var data = _physDisk.ReadCategory();
            var idle = data["% Idle Time"]; var read = data["Disk Read Bytes/sec"]; var write = data["Disk Write Bytes/sec"];
            var next = new Dictionary<string, (CounterSample, CounterSample, CounterSample)>();
            foreach (InstanceData d in idle.Values)
            {
                var name = d.InstanceName;
                if (name == "_Total") continue;
                var cur = (d.Sample, read[name].Sample, write[name].Sample);
                next[name] = cur;
                if (_diskPrev.TryGetValue(name, out var o))
                    list.Add(new DiskActivity(name, Math.Clamp(100 - CounterSample.Calculate(o.idle, cur.Item1), 0, 100),
                        CounterSample.Calculate(o.read, cur.Item2), CounterSample.Calculate(o.write, cur.Item3)));
            }
            _diskPrev = next;
        }
        catch { }
        return list.OrderBy(d => d.Name).ToList();
    }

    static (long rx, long tx) NetTotals()
    {
        long rx = 0, tx = 0;
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try { var s = n.GetIPStatistics(); rx += s.BytesReceived; tx += s.BytesSent; } catch { }
        }
        return (rx, tx);
    }
}
