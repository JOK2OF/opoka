using System.Diagnostics;
using System.Runtime.InteropServices;
using Opoka.Core.Common;

namespace Opoka.Core.Monitoring;

public enum FpsSourceStatus { NotConfigured, NeedsAdmin, Stopped, Starting, Running, Error }

public sealed record FpsReading(double Fps, double FrametimeMs, string Process, int Pid);

/// <summary>
/// Frame timing via Intel PresentMon (open source, MIT). PresentMon reads the Windows ETW present events —
/// it injects nothing into games, so it does not interfere with anti-cheat. It needs administrator rights.
/// OPOKA does not bundle or download it: the user points Settings to their PresentMon executable.
/// FPS shown is for the foreground window's process.
/// </summary>
public sealed class PresentMonSource
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    public FpsSourceStatus Status { get; private set; } = FpsSourceStatus.Stopped;
    public string StatusText { get; private set; } = "Not started";
    public event Action<int, string, double>? Frame; // pid, process, frametime ms
    public event Action? StatusChanged;

    readonly object _gate = new();
    readonly Dictionary<int, Queue<(long ticks, double ms)>> _frames = [];
    readonly Dictionary<int, string> _names = [];
    Process? _proc;

    static readonly string[] FrametimeColumns = ["MsBetweenPresents", "FrameTime", "msBetweenPresents"];

    void SetStatus(FpsSourceStatus s, string text) { Status = s; StatusText = text; Log.Info($"PresentMon: {text}"); StatusChanged?.Invoke(); }

    public void Start()
    {
        if (_proc is { HasExited: false }) return;
        var path = AppSettings.Current.PresentMonPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { SetStatus(FpsSourceStatus.NotConfigured, "PresentMon not configured — set its path in Settings"); return; }
        if (!Elevation.IsAdmin) { SetStatus(FpsSourceStatus.NeedsAdmin, "FPS capture needs OPOKA running as administrator (ETW)"); return; }
        SetStatus(FpsSourceStatus.Starting, "Starting PresentMon…");
        _ = Task.Run(() => RunAsync(path));
    }

    public void Stop()
    {
        try { if (_proc is { HasExited: false }) _proc.Kill(true); } catch { }
        _proc = null;
        lock (_gate) { _frames.Clear(); }
        SetStatus(FpsSourceStatus.Stopped, "Stopped");
    }

    async Task RunAsync(string path)
    {
        // PresentMon 2.x syntax first, then 1.x for older builds.
        foreach (var args in new[] { "--output_stdout --no_console_stats --stop_existing_session --session_name OPOKA_PM", "-output_stdout -stop_existing_session -session_name OPOKA_PM" })
        {
            var started = DateTime.UtcNow;
            var ok = await RunOnce(path, args);
            if (ok || (DateTime.UtcNow - started).TotalSeconds > 5) return;
        }
        SetStatus(FpsSourceStatus.Error, "PresentMon exited immediately — check the path/version in Settings");
    }

    async Task<bool> RunOnce(string path, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(path, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            _proc = Process.Start(psi);
            if (_proc == null) return false;
            var p = _proc;
            int colApp = -1, colPid = -1, colFt = -1;
            bool any = false;
            while (await p.StandardOutput.ReadLineAsync() is { } line)
            {
                var c = line.Split(',');
                if (colFt < 0)
                {
                    if (!line.StartsWith("Application", StringComparison.OrdinalIgnoreCase)) continue;
                    colApp = Array.IndexOf(c, "Application");
                    colPid = Array.IndexOf(c, "ProcessID");
                    colFt = FrametimeColumns.Select(n => Array.FindIndex(c, x => x.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(i => i >= 0, -1);
                    if (colFt < 0 || colPid < 0) { SetStatus(FpsSourceStatus.Error, "Unrecognised PresentMon CSV format"); try { p.Kill(); } catch { } return true; }
                    SetStatus(FpsSourceStatus.Running, "Capturing frame times (foreground app)");
                    any = true;
                    continue;
                }
                if (c.Length <= Math.Max(colFt, colPid) || !int.TryParse(c[colPid], out var pid)) continue;
                if (!double.TryParse(c[colFt], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms) || ms <= 0 || ms > 5000) continue;
                var app = colApp >= 0 ? c[colApp] : pid.ToString();
                AddFrame(pid, app, ms);
            }
            if (Status == FpsSourceStatus.Running) SetStatus(FpsSourceStatus.Stopped, "PresentMon stopped");
            return any;
        }
        catch (Exception ex) { SetStatus(FpsSourceStatus.Error, "PresentMon failed: " + ex.Message); return true; }
    }

    internal void AddFrame(int pid, string app, double ms)
    {
        var now = Environment.TickCount64;
        lock (_gate)
        {
            if (!_frames.TryGetValue(pid, out var q)) _frames[pid] = q = new();
            q.Enqueue((now, ms));
            _names[pid] = app;
            while (q.Count > 0 && now - q.Peek().ticks > 1000) q.Dequeue();
        }
        Frame?.Invoke(pid, app, ms);
    }

    public static int ForegroundPid() { GetWindowThreadProcessId(GetForegroundWindow(), out var pid); return (int)pid; }

    /// <summary>FPS over the last second for the foreground process, or null if it presents no frames.</summary>
    public FpsReading? Current(int? pid = null)
    {
        int target = pid ?? ForegroundPid();
        var now = Environment.TickCount64;
        lock (_gate)
        {
            if (!_frames.TryGetValue(target, out var q)) return null;
            while (q.Count > 0 && now - q.Peek().ticks > 1000) q.Dequeue();
            if (q.Count < 2) return null;
            var avg = q.Average(f => f.ms);
            return new FpsReading(1000.0 / avg, avg, _names.GetValueOrDefault(target, ""), target);
        }
    }
}
