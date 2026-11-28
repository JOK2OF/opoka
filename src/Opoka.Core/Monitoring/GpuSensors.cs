using System.Diagnostics;
using System.Runtime.InteropServices;
using Opoka.Core.Common;

namespace Opoka.Core.Monitoring;

/// <summary>Vendor sensor values. Null always means "not exposed by this hardware/driver" — never a guess.</summary>
public sealed record GpuReading
{
    public double? TempC { get; init; }
    public double? HotspotC { get; init; }
    public double? MemTempC { get; init; }
    public double? CoreMhz { get; init; }
    public double? MemMhz { get; init; }
    public double? PowerW { get; init; }
    public double? FanRpm { get; init; }
    public double? FanPercent { get; init; }
    public double? Utilization { get; init; }
    public long? VramUsed { get; init; }
    public long? VramTotal { get; init; }
}

public interface IGpuSensors : IDisposable
{
    string Source { get; }
    GpuReading Read();
}

public static class GpuSensorFactory
{
    /// <summary>Tries NVIDIA NVML then AMD ADL. Both ship with the vendor driver; OPOKA bundles no kernel driver.</summary>
    public static IGpuSensors? Create(string? preferredName)
    {
        foreach (var make in new Func<string?, IGpuSensors?>[] { NvmlSensors.TryCreate, AdlSensors.TryCreate })
        {
            try { if (make(preferredName) is { } s) { Log.Info($"GPU sensors: {s.Source}"); return s; } }
            catch (Exception ex) { Log.Warn($"GPU sensor init failed: {ex.Message}"); }
        }
        Log.Info("GPU sensors: none available (temperatures/clocks will show N/A)");
        return null;
    }
}

/// <summary>NVIDIA Management Library (nvml.dll installed with the GeForce driver).</summary>
sealed class NvmlSensors : IGpuSensors
{
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlShutdown();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint t);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint mw);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr dev, out uint pct);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out Util u);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out Mem m);
    [StructLayout(LayoutKind.Sequential)] struct Util { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong Total, Free, Used; }

    readonly IntPtr _dev;
    NvmlSensors(IntPtr dev) => _dev = dev;
    public string Source => "NVIDIA NVML";

    public static IGpuSensors? TryCreate(string? _)
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "nvml.dll"))) return null;
        if (nvmlInit_v2() != 0) return null;
        if (nvmlDeviceGetHandleByIndex_v2(0, out var dev) != 0) { nvmlShutdown(); return null; }
        return new NvmlSensors(dev);
    }

    public GpuReading Read()
    {
        static double? V(int rc, uint v, double scale = 1) => rc == 0 ? v * scale : null;
        bool util = nvmlDeviceGetUtilizationRates(_dev, out var u) == 0;
        bool mem = nvmlDeviceGetMemoryInfo(_dev, out var m) == 0;
        return new GpuReading
        {
            TempC = V(nvmlDeviceGetTemperature(_dev, 0, out var t), t),
            CoreMhz = V(nvmlDeviceGetClockInfo(_dev, 0, out var c), c),
            MemMhz = V(nvmlDeviceGetClockInfo(_dev, 2, out var mc), mc),
            PowerW = V(nvmlDeviceGetPowerUsage(_dev, out var p), p, 0.001),
            FanPercent = V(nvmlDeviceGetFanSpeed(_dev, out var f), f),
            Utilization = util ? u.Gpu : null,
            VramUsed = mem ? (long)m.Used : null,
            VramTotal = mem ? (long)m.Total : null,
        };
    }

    public void Dispose() => nvmlShutdown();
}

/// <summary>AMD Display Library (atiadlxx.dll installed with Adrenalin). Uses the Overdrive PMLog sensor table.</summary>
sealed class AdlSensors : IGpuSensors
{
    const string Dll = "atiadlxx.dll";
    delegate IntPtr MallocCb(int size);
    static readonly MallocCb Malloc = size => Marshal.AllocHGlobal(size); // kept alive: ADL holds this pointer

    [DllImport(Dll)] static extern int ADL2_Main_Control_Create(MallocCb cb, int enumConnected, out IntPtr ctx);
    [DllImport(Dll)] static extern int ADL2_Main_Control_Destroy(IntPtr ctx);
    [DllImport(Dll)] static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr ctx, out int n);
    [DllImport(Dll)] static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr ctx, IntPtr info, int size);
    [DllImport(Dll)] static extern int ADL2_New_QueryPMLogData_Get(IntPtr ctx, int adapter, IntPtr output);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct AdapterInfo
    {
        public int Size, AdapterIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string UDID;
        public int BusNumber, DeviceNumber, FunctionNumber, VendorID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AdapterName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DisplayName;
        public int Present, Exist;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPath;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPathExt;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string PNPString;
        public int OSDisplayIndex;
    }

    // ADL_PMLOG_* sensor indices (adl_defines.h)
    const int GfxClk = 1, MemClk = 2, TempEdge = 8, TempMem = 9, FanRpm = 14, FanPct = 15, ActivityGfx = 19, AsicPower = 23, TempHotspot = 27;
    const int MaxSensors = 256, OutputSize = 4 + MaxSensors * 8;

    readonly IntPtr _ctx;
    readonly int _adapter;
    readonly IntPtr _buf = Marshal.AllocHGlobal(OutputSize);
    public string Source { get; }

    AdlSensors(IntPtr ctx, int adapter, string name) { _ctx = ctx; _adapter = adapter; Source = $"AMD ADL ({name})"; }

    public static IGpuSensors? TryCreate(string? preferredName)
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, Dll))) return null;
        if (ADL2_Main_Control_Create(Malloc, 1, out var ctx) != 0) return null;
        if (ADL2_Adapter_NumberOfAdapters_Get(ctx, out var n) != 0 || n <= 0) { ADL2_Main_Control_Destroy(ctx); return null; }

        int size = Marshal.SizeOf<AdapterInfo>();
        var mem = Marshal.AllocHGlobal(size * n);
        try
        {
            if (ADL2_Adapter_AdapterInfo_Get(ctx, mem, size * n) != 0) { ADL2_Main_Control_Destroy(ctx); return null; }
            var adapters = Enumerable.Range(0, n).Select(i => Marshal.PtrToStructure<AdapterInfo>(mem + i * size))
                .Where(a => a.Present != 0 && a.VendorID == 1002).DistinctBy(a => a.BusNumber)
                // The discrete card (largest VRAM in the registry) first; integrated Radeon graphics last.
                .OrderByDescending(a => preferredName != null && a.AdapterName.Trim() == preferredName.Trim()).ToList();
            var probe = Marshal.AllocHGlobal(OutputSize);
            try
            {
                foreach (var a in adapters)
                {
                    Marshal.WriteInt32(probe, OutputSize);
                    if (ADL2_New_QueryPMLogData_Get(ctx, a.AdapterIndex, probe) == 0 && Marshal.ReadInt32(probe, 4 + GfxClk * 8) != 0)
                        return new AdlSensors(ctx, a.AdapterIndex, a.AdapterName.Trim());
                }
            }
            finally { Marshal.FreeHGlobal(probe); }
        }
        finally { Marshal.FreeHGlobal(mem); }
        ADL2_Main_Control_Destroy(ctx);
        return null;
    }

    public GpuReading Read()
    {
        Marshal.WriteInt32(_buf, OutputSize);
        if (ADL2_New_QueryPMLogData_Get(_ctx, _adapter, _buf) != 0) return new GpuReading();
        double? S(int i) => Marshal.ReadInt32(_buf, 4 + i * 8) != 0 ? Marshal.ReadInt32(_buf, 4 + i * 8 + 4) : null;
        return new GpuReading
        {
            TempC = S(TempEdge), HotspotC = S(TempHotspot), MemTempC = S(TempMem),
            CoreMhz = S(GfxClk), MemMhz = S(MemClk), PowerW = S(AsicPower),
            FanRpm = S(FanRpm), FanPercent = S(FanPct), Utilization = S(ActivityGfx),
        };
    }

    /// <summary>Diagnostics: every sensor index the driver reports as supported.</summary>
    internal Dictionary<int, int> DumpSupported()
    {
        Marshal.WriteInt32(_buf, OutputSize);
        var d = new Dictionary<int, int>();
        if (ADL2_New_QueryPMLogData_Get(_ctx, _adapter, _buf) != 0) return d;
        for (int i = 0; i < MaxSensors; i++)
            if (Marshal.ReadInt32(_buf, 4 + i * 8) != 0) d[i] = Marshal.ReadInt32(_buf, 4 + i * 8 + 4);
        return d;
    }

    public void Dispose() { ADL2_Main_Control_Destroy(_ctx); Marshal.FreeHGlobal(_buf); }
}

/// <summary>
/// GPU utilisation and VRAM from the Windows "GPU Engine"/"GPU Adapter Memory" counters — the same source as Task Manager.
/// Works for any vendor without admin rights.
/// </summary>
sealed class GpuCounters
{
    Dictionary<string, CounterSample> _prev = [];
    readonly PerformanceCounterCategory _engine = new("GPU Engine");
    readonly PerformanceCounterCategory _memory = new("GPU Adapter Memory");

    public (double? total, Dictionary<int, double> perPid, long? vramUsed) Sample()
    {
        // shortcut: the discrete adapter is the one using the most dedicated memory; revisit for multi-dGPU rigs.
        string? luid = null; long? vram = null;
        try
        {
            foreach (InstanceData d in _memory.ReadCategory()["Dedicated Usage"].Values)
                if (vram is null || d.RawValue > vram) { vram = d.RawValue; luid = LuidOf(d.InstanceName); }
        }
        catch { }

        var perEngine = new Dictionary<string, double>();
        var perPid = new Dictionary<int, double>();
        var next = new Dictionary<string, CounterSample>();
        try
        {
            foreach (InstanceData d in _engine.ReadCategory()["Utilization Percentage"].Values)
            {
                next[d.InstanceName] = d.Sample;
                if (!_prev.TryGetValue(d.InstanceName, out var old)) continue;
                var v = CounterSample.Calculate(old, d.Sample);
                if (v <= 0) continue;
                var name = d.InstanceName;
                if (luid != null && LuidOf(name) != luid) continue;
                var engKey = name[(name.IndexOf("_luid_", StringComparison.Ordinal) + 1)..];
                engKey = engKey[..engKey.IndexOf("_engtype", StringComparison.Ordinal)];
                perEngine[engKey] = perEngine.GetValueOrDefault(engKey) + v;
                if (int.TryParse(name.AsSpan(4, name.IndexOf('_', 4) - 4), out var pid))
                    perPid[pid] = Math.Max(perPid.GetValueOrDefault(pid), v);
            }
        }
        catch { return (null, perPid, vram); }
        bool first = _prev.Count == 0;
        _prev = next;
        return (first ? null : Math.Min(100, perEngine.Values.DefaultIfEmpty(0).Max()), perPid, vram);
    }

    static string? LuidOf(string instance)
    {
        int i = instance.IndexOf("luid_", StringComparison.Ordinal);
        int j = instance.IndexOf("_phys", StringComparison.Ordinal);
        return i >= 0 && j > i ? instance[i..j] : null;
    }
}
