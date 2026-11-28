using System.Text;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.Core.Benchmark;

public sealed record MetricSample(double T, double Cpu, double? Gpu, double Ram, double? GpuTemp, double? CpuMhz, double? GpuMhz, double? Fps);

public sealed record MetricStats(double Avg, double Min, double Max)
{
    public static MetricStats? Of(IEnumerable<double?> values)
    {
        var v = values.OfType<double>().ToList();
        return v.Count == 0 ? null : new MetricStats(v.Average(), v.Min(), v.Max());
    }
}

/// <summary>Frame statistics computed from real PresentMon frame times only.</summary>
public sealed record FrameStats(int Frames, double AvgFps, double OnePercentLow, double? PointOnePercentLow, double AvgFrametimeMs, double P99FrametimeMs, double StdDevMs)
{
    /// <summary>0.1% low needs enough frames for the slowest 0.1% to be more than a couple of frames.</summary>
    public const int MinFramesForPointOne = 2000;

    /// <summary>
    /// Avg FPS = frames / total time. "1% low" = average FPS of the slowest 1% of frames (same definition as
    /// CapFrameX / PresentMon "1% low average"). Returns null with fewer than 100 frames.
    /// </summary>
    public static FrameStats? Compute(IReadOnlyList<double> frametimesMs)
    {
        if (frametimesMs.Count < 100) return null;
        var sorted = frametimesMs.OrderByDescending(x => x).ToArray();
        double mean = frametimesMs.Average();
        double LowFps(double fraction) => 1000.0 / sorted.Take(Math.Max(1, (int)(sorted.Length * fraction))).Average();
        double var = frametimesMs.Sum(x => (x - mean) * (x - mean)) / frametimesMs.Count;
        return new FrameStats(frametimesMs.Count, 1000.0 / mean, LowFps(0.01),
            frametimesMs.Count >= MinFramesForPointOne ? LowFps(0.001) : null,
            mean, sorted[(int)(sorted.Length * 0.01)], Math.Sqrt(var));
    }
}

public sealed class BenchmarkSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTime Started { get; set; }
    public double DurationSec { get; set; }
    public string? Process { get; set; }
    public string Machine { get; set; } = $"{SystemInfo.Current.CpuName} / {SystemInfo.Current.PrimaryGpu?.Name}";
    public string Windows { get; set; } = WinVersion.Current.ToString();
    public List<MetricSample> Samples { get; set; } = [];
    public List<double> Frametimes { get; set; } = [];

    public FrameStats? Frames => FrameStats.Compute(Frametimes);
    public MetricStats? Cpu => MetricStats.Of(Samples.Select(s => (double?)s.Cpu));
    public MetricStats? Gpu => MetricStats.Of(Samples.Select(s => s.Gpu));
    public MetricStats? Ram => MetricStats.Of(Samples.Select(s => (double?)s.Ram));
    public MetricStats? GpuTemp => MetricStats.Of(Samples.Select(s => s.GpuTemp));

    public string ToCsv()
    {
        var sb = new StringBuilder("t_sec,cpu_pct,gpu_pct,ram_pct,gpu_temp_c,cpu_mhz,gpu_mhz,fps\r\n");
        static string N(double? v) => v?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "";
        foreach (var s in Samples) sb.AppendLine(string.Join(',', N(s.T), N(s.Cpu), N(s.Gpu), N(s.Ram), N(s.GpuTemp), N(s.CpuMhz), N(s.GpuMhz), N(s.Fps)));
        if (Frametimes.Count > 0)
        {
            sb.AppendLine().AppendLine("frame,frametime_ms");
            for (int i = 0; i < Frametimes.Count; i++) sb.AppendLine($"{i},{N(Frametimes[i])}");
        }
        return sb.ToString();
    }
}

public sealed class BenchmarkStore
{
    public static BenchmarkStore Default { get; } = new();
    static string PathOf(BenchmarkSession s) => Path.Combine(AppPaths.Benchmarks, $"{s.Id:N}.json");

    public List<BenchmarkSession> Load() =>
        Directory.EnumerateFiles(AppPaths.Benchmarks, "*.json").Select(Json.Load<BenchmarkSession>).OfType<BenchmarkSession>()
            .OrderByDescending(s => s.Started).ToList();

    public void Save(BenchmarkSession s) => Json.Save(PathOf(s), s);
    public void Delete(BenchmarkSession s) => File.Delete(PathOf(s));
}

/// <summary>Records hardware snapshots and (if PresentMon runs) every frame time for the duration of a session.</summary>
public sealed class BenchmarkRecorder
{
    readonly HardwareMonitor _monitor;
    readonly object _gate = new();
    readonly Dictionary<int, (string name, List<double> ft)> _frames = [];
    BenchmarkSession? _session;
    IDisposable? _sub;
    DateTime _t0;

    public BenchmarkRecorder(HardwareMonitor monitor) { _monitor = monitor; }
    public static BenchmarkRecorder Shared { get; } = new(HardwareMonitor.Shared);

    public bool IsRecording => _session != null;
    public TimeSpan Elapsed => IsRecording ? DateTime.Now - _t0 : TimeSpan.Zero;
    public event Action? StateChanged;

    public FrameStats? LiveFrameStats()
    {
        lock (_gate) return _frames.Count == 0 ? null : FrameStats.Compute(_frames.Values.MaxBy(f => f.ft.Count).ft);
    }

    public void Start(string name, string notes)
    {
        if (IsRecording) throw new InvalidOperationException("A benchmark is already recording.");
        lock (_gate) _frames.Clear();
        _t0 = DateTime.Now;
        _session = new BenchmarkSession { Name = string.IsNullOrWhiteSpace(name) ? $"Session {_t0:yyyy-MM-dd HH:mm}" : name.Trim(), Notes = notes, Started = _t0 };
        _monitor.PresentMon.Frame += OnFrame;
        _sub = _monitor.Subscribe(OnSnapshot);
        Log.Info($"Benchmark '{_session.Name}' started");
        StateChanged?.Invoke();
    }

    void OnFrame(int pid, string app, double ms)
    {
        if (app.Equals("dwm.exe", StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            if (!_frames.TryGetValue(pid, out var f)) _frames[pid] = f = (app, []);
            f.ft.Add(ms);
        }
    }

    void OnSnapshot(HardwareSnapshot s)
    {
        var sess = _session;
        if (sess == null) return;
        lock (_gate) sess.Samples.Add(new MetricSample((s.Time - _t0).TotalSeconds, s.CpuPercent, s.GpuPercent, s.RamPercent, s.Gpu.TempC, s.CpuMhz, s.Gpu.CoreMhz, s.Fps));
    }

    public BenchmarkSession Stop()
    {
        var s = _session ?? throw new InvalidOperationException("Not recording.");
        _sub?.Dispose();
        _monitor.PresentMon.Frame -= OnFrame;
        _session = null;
        s.DurationSec = (DateTime.Now - _t0).TotalSeconds;
        lock (_gate)
        {
            // The game is the process that presented the most frames during the run.
            if (_frames.Count > 0) { var top = _frames.Values.MaxBy(f => f.ft.Count); s.Process = top.name; s.Frametimes = top.ft; }
        }
        BenchmarkStore.Default.Save(s);
        Log.Info($"Benchmark '{s.Name}' saved: {s.Samples.Count} samples, {s.Frametimes.Count} frames");
        StateChanged?.Invoke();
        return s;
    }
}
