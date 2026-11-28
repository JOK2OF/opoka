using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;
using Opoka.Core.Common;
using Opoka.Core.Tweaks;

namespace Opoka.Core.Services;

public sealed record ServiceRow(string Name, string DisplayName, string Status, string StartType, string Description, Tweak? Tweak)
{
    public bool Configurable => Tweak != null;
}

public static class ServiceQueries
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string src, StringBuilder buf, int cap, IntPtr reserved);

    static string Resolve(string? s)
    {
        if (string.IsNullOrEmpty(s) || !s.StartsWith('@')) return s ?? "";
        var sb = new StringBuilder(1024);
        return SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : "";
    }

    /// <summary>All services. Only those backed by a curated tweak are editable; the rest are read-only by design.</summary>
    public static List<ServiceRow> List()
    {
        var curated = TweakCatalog.All.Where(t => t.Id.StartsWith("svc.")).ToDictionary(t => t.Id[4..], StringComparer.OrdinalIgnoreCase);
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        return ServiceController.GetServices().Select(s =>
        {
            string status, start, desc = "";
            try { status = s.Status.ToString(); } catch { status = "Unknown"; }
            try { start = s.StartType.ToString(); } catch { start = "Unknown"; }
            try
            {
                using var k = root?.OpenSubKey(s.ServiceName);
                desc = Resolve(k?.GetValue("Description") as string);
                if (start == "Automatic" && k?.GetValue("DelayedAutostart") is int d && d == 1) start = "Automatic (delayed)";
            }
            catch { }
            var row = new ServiceRow(s.ServiceName, s.DisplayName, status, start, desc, curated.GetValueOrDefault(s.ServiceName));
            s.Dispose();
            return row;
        }).OrderBy(r => r.DisplayName).ToList();
    }
}

public sealed record AdapterRow(string Name, string Type, string Status, string Speed, string IPv4, string Gateway, string Dns, string Mac);
public sealed record PingResult(string Host, int Sent, int Received, double? AvgMs, double? MinMs, double? MaxMs, double? JitterMs)
{
    public double LossPercent => Sent == 0 ? 0 : (Sent - Received) * 100.0 / Sent;
}

public static class NetworkTools
{
    public static List<AdapterRow> Adapters() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            // Windows also lists filter/QoS pseudo-interfaces; only adapters with an IPv4 address are meaningful here.
            .Where(n => { try { return n.GetIPProperties().UnicastAddresses.Any(u => u.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork); } catch { return false; } })
            .OrderByDescending(n => n.OperationalStatus == OperationalStatus.Up)
            .Select(n =>
            {
                var ip = n.GetIPProperties();
                string Join(IEnumerable<System.Net.IPAddress> a) => string.Join(", ", a.Where(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork));
                return new AdapterRow(n.Name, n.NetworkInterfaceType.ToString(), n.OperationalStatus.ToString(),
                    n.Speed > 0 ? n.Speed >= 1_000_000_000 ? $"{n.Speed / 1e9:0.#} Gbps" : $"{n.Speed / 1e6:0} Mbps" : "—",
                    Join(ip.UnicastAddresses.Select(u => u.Address)), Join(ip.GatewayAddresses.Select(g => g.Address)), Join(ip.DnsAddresses),
                    string.Join(":", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))));
            }).ToList();

    public static string? DefaultGateway() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString();

    public static async Task<PingResult> PingAsync(string host, int count = 10)
    {
        using var p = new Ping();
        var times = new List<double>();
        for (int i = 0; i < count; i++)
        {
            try { var r = await p.SendPingAsync(host, 2000); if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); } catch { }
            await Task.Delay(200);
        }
        double? jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : null;
        return new PingResult(host, count, times.Count, times.Count > 0 ? times.Average() : null, times.Count > 0 ? times.Min() : null, times.Count > 0 ? times.Max() : null, jitter);
    }

    public static async Task<string> FlushDnsAsync()
    {
        var r = await ProcessRunner.RunAsync("ipconfig.exe", "/flushdns", 15_000, encoding: ProcessRunner.Oem);
        Log.Info("ipconfig /flushdns: " + r.StdOut.Trim());
        return r.Ok ? "DNS resolver cache flushed." : (r.StdOut + r.StdErr).Trim();
    }
}

public sealed record ProcessRow(int Pid, string Name, double CpuPercent, long MemoryBytes, double? GpuPercent, string? Path, string? Description, bool Critical);

/// <summary>Process sampling with CPU% computed from processor-time deltas between calls.</summary>
public sealed class ProcessSampler
{
    readonly Dictionary<int, TimeSpan> _prevCpu = [];
    DateTime _prevTime = DateTime.UtcNow;
    readonly Dictionary<int, (string? path, string? desc)> _meta = [];

    /// <summary>Processes whose termination crashes or logs off Windows; OPOKA refuses to end them.</summary>
    public static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "dwm",
        "fontdrvhost", "Memory Compression", "MsMpEng", "NisSrv", "SecurityHealthService", "audiodg", "conhost", "sihost", "ctfmon", "spoolsv",
    };

    public List<ProcessRow> Sample(IReadOnlyDictionary<int, double> gpuByPid)
    {
        var now = DateTime.UtcNow;
        var dt = Math.Max(0.05, (now - _prevTime).TotalSeconds) * Environment.ProcessorCount;
        _prevTime = now;
        var rows = new List<ProcessRow>();
        var seen = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                seen.Add(p.Id);
                double cpu = 0;
                try
                {
                    var t = p.TotalProcessorTime;
                    if (_prevCpu.TryGetValue(p.Id, out var old)) cpu = Math.Clamp((t - old).TotalSeconds / dt * 100, 0, 100);
                    _prevCpu[p.Id] = t;
                }
                catch { } // access denied for protected processes
                if (!_meta.TryGetValue(p.Id, out var meta))
                {
                    try { var m = p.MainModule; meta = (m?.FileName, m?.FileVersionInfo.FileDescription); } catch { meta = (null, null); }
                    _meta[p.Id] = meta;
                }
                long mem = 0;
                try { mem = p.WorkingSet64; } catch { }
                rows.Add(new ProcessRow(p.Id, p.ProcessName, cpu, mem, gpuByPid.TryGetValue(p.Id, out var g) ? g : null, meta.path,
                    string.IsNullOrWhiteSpace(meta.desc) ? null : meta.desc, Critical.Contains(p.ProcessName) || p.Id <= 4));
            }
        }
        foreach (var dead in _prevCpu.Keys.Where(k => !seen.Contains(k)).ToList()) { _prevCpu.Remove(dead); _meta.Remove(dead); }
        return rows;
    }

    public static void Kill(ProcessRow row)
    {
        if (row.Critical) throw new InvalidOperationException($"{row.Name} is a critical Windows process; OPOKA will not end it.");
        using var p = Process.GetProcessById(row.Pid);
        p.Kill();
        Log.Info($"Ended process {row.Name} ({row.Pid})");
    }
}
