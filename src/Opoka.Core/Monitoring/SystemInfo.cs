using System.Runtime.InteropServices;
using Microsoft.Win32;
using Opoka.Core.Common;

namespace Opoka.Core.Monitoring;

public sealed record GpuInfo(string Name, string DriverVersion, long VramBytes);
public sealed record DriveSummary(string Name, string Label, string Format, long Total, long Free)
{
    public long Used => Total - Free;
    public double UsedPercent => Total == 0 ? 0 : Used * 100.0 / Total;
}

/// <summary>Static machine description read from the registry and Win32 — no WMI, no admin rights needed.</summary>
public sealed class SystemInfo
{
    public string ComputerName { get; init; } = Environment.MachineName;
    public string UserName { get; init; } = Environment.UserName;
    public WinVersion Os { get; init; } = WinVersion.Current;
    public string CpuName { get; init; } = "";
    public int CpuBaseMhz { get; init; }
    public int CpuCores { get; init; }
    public int CpuThreads { get; init; } = Environment.ProcessorCount;
    public List<GpuInfo> Gpus { get; init; } = [];
    public long RamBytes { get; init; }
    public bool IsLaptop { get; init; }

    public GpuInfo? PrimaryGpu => Gpus.OrderByDescending(g => g.VramBytes).FirstOrDefault();
    public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);

    public static List<DriveSummary> Drives() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new DriveSummary(d.Name.TrimEnd('\\'), d.VolumeLabel, d.DriveFormat, d.TotalSize, d.AvailableFreeSpace)).ToList();

    static SystemInfo? _current;
    public static SystemInfo Current => _current ??= Read();

    static SystemInfo Read()
    {
        using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return new SystemInfo
        {
            CpuName = (cpu?.GetValue("ProcessorNameString") as string ?? "Unknown CPU").Trim(),
            CpuBaseMhz = cpu?.GetValue("~MHz") is int mhz ? mhz : 0,
            CpuCores = Native.PhysicalCoreCount(),
            Gpus = ReadGpus(),
            RamBytes = Native.InstalledRamBytes(),
            IsLaptop = Native.HasBattery(),
        };
    }

    static List<GpuInfo> ReadGpus()
    {
        var list = new List<GpuInfo>();
        const string cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        using var root = Registry.LocalMachine.OpenSubKey(cls);
        if (root == null) return list;
        foreach (var sub in root.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
        {
            try
            {
                using var k = root.OpenSubKey(sub);
                if (k?.GetValue("DriverDesc") is not string name) continue;
                long vram = k.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l,
                    byte[] b when b.Length >= 8 => BitConverter.ToInt64(b),
                    byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b),
                    _ => k.GetValue("HardwareInformation.MemorySize") switch { int i => (uint)i, byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b), _ => 0 },
                };
                if (name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) || name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && vram == 0) continue;
                list.Add(new GpuInfo(name, k.GetValue("DriverVersion") as string ?? "", vram));
            }
            catch { /* some subkeys are ACL-protected */ }
        }
        return list.DistinctBy(g => g.Name).ToList();
    }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buffer, ref uint length);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }

    public static MEMORYSTATUSEX Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        return m;
    }

    public static long InstalledRamBytes() => GetPhysicallyInstalledSystemMemory(out var kb) ? (long)kb * 1024 : (long)Memory().ullTotalPhys;

    /// <summary>BatteryFlag 128 = no system battery.</summary>
    public static bool HasBattery() => GetSystemPowerStatus(out var s) && s.BatteryFlag != 128 && s.BatteryFlag != 255;

    public static int PhysicalCoreCount()
    {
        uint len = 0;
        GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len); // RelationProcessorCore
        var buf = Marshal.AllocHGlobal((int)len);
        try
        {
            if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return Environment.ProcessorCount;
            int count = 0;
            for (uint off = 0; off < len; count++)
                off += (uint)Marshal.ReadInt32(buf, (int)off + 4); // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX.Size
            return count;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}
