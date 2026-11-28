using System.Runtime.InteropServices;
using Opoka.Core.Common;

namespace Opoka.Core.Cleanup;

public sealed class CleanupTarget
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public string[] Paths { get; init; } = [];
    public string Pattern { get; init; } = "*";
    public bool RequiresAdmin { get; init; }
    public bool DefaultSelected { get; init; } = true;
    /// <summary>Only files older than this are removed (protects files apps are still writing).</summary>
    public TimeSpan MinAge { get; init; } = TimeSpan.FromHours(1);
    public bool IsRecycleBin { get; init; }

    public long Bytes { get; set; }
    public int Files { get; set; }
    public bool Scanned { get; set; }
}

public sealed record CleanResult(string Target, long FreedBytes, int Deleted, int Skipped);

/// <summary>
/// Cleans only well-known cache/temp locations. Never touches Downloads, Documents, game folders or backups.
/// Junctions/symlinks are never followed, and files in use are skipped rather than forced.
/// </summary>
public static class CleanupManager
{
    static string L(string rel) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), rel);
    static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static readonly string ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public static List<CleanupTarget> Targets() =>
    [
        new() { Id = "user-temp", Name = "User temporary files", Description = "%TEMP% — files left behind by installers and apps.", Paths = [Path.GetTempPath()] },
        new() { Id = "win-temp", Name = "Windows temporary files", Description = @"C:\Windows\Temp — system-wide temp files.", Paths = [Path.Combine(Win, "Temp")], RequiresAdmin = true },
        new() { Id = "dx-shader", Name = "DirectX shader cache", Description = "Rebuilt automatically; the first launch of each game may stutter briefly while shaders recompile.", Paths = [L("D3DSCache")], DefaultSelected = false },
        new() { Id = "gpu-shader", Name = "GPU driver shader caches", Description = "AMD / NVIDIA shader caches. Rebuilt automatically, first game launch may be slower.", Paths = [L(@"AMD\DxCache"), L(@"AMD\DxcCache"), L(@"AMD\VkCache"), L(@"AMD\GLCache"), L(@"NVIDIA\DXCache"), L(@"NVIDIA\GLCache")], DefaultSelected = false },
        new() { Id = "wer", Name = "Windows error reports", Description = "Archived crash reports that were already processed.", Paths = [L(@"Microsoft\Windows\WER\ReportArchive"), L(@"Microsoft\Windows\WER\ReportQueue"), Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportQueue")] },
        new() { Id = "thumbs", Name = "Thumbnail cache", Description = "Explorer picture thumbnails; rebuilt when folders are opened. Files in use are skipped.", Paths = [L(@"Microsoft\Windows\Explorer")], Pattern = "thumbcache_*.db", MinAge = TimeSpan.Zero, DefaultSelected = false },
        new() { Id = "wu-download", Name = "Windows Update download cache", Description = @"C:\Windows\SoftwareDistribution\Download — already-installed update payloads. Don't run while updates are installing.", Paths = [Path.Combine(Win, @"SoftwareDistribution\Download")], RequiresAdmin = true, DefaultSelected = false, MinAge = TimeSpan.FromDays(1) },
        new() { Id = "recycle", Name = "Recycle Bin", Description = "Permanently empties the Recycle Bin on all drives.", IsRecycleBin = true, DefaultSelected = false },
    ];

    static readonly EnumerationOptions Opts = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        ReturnSpecialDirectories = false,
    };

    static IEnumerable<FileInfo> Files(CleanupTarget t)
    {
        var cutoff = DateTime.Now - t.MinAge;
        foreach (var p in t.Paths.Where(Directory.Exists))
        {
            var root = new DirectoryInfo(p);
            if (root.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            IEnumerable<FileInfo> files;
            try { files = root.EnumerateFiles(t.Pattern, Opts).ToList(); } catch { continue; }
            foreach (var f in files) if (f.LastWriteTime < cutoff) yield return f;
        }
    }

    public static Task ScanAsync(CleanupTarget t) => Task.Run(() =>
    {
        if (t.IsRecycleBin)
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            if (SHQueryRecycleBin(null, ref info) == 0) { t.Bytes = info.i64Size; t.Files = (int)info.i64NumItems; }
        }
        else
        {
            long bytes = 0; int n = 0;
            foreach (var f in Files(t)) { try { bytes += f.Length; n++; } catch { } }
            t.Bytes = bytes; t.Files = n;
        }
        t.Scanned = true;
    });

    public static Task<CleanResult> CleanAsync(CleanupTarget t) => Task.Run(() =>
    {
        if (t.RequiresAdmin && !Elevation.IsAdmin) return new CleanResult(t.Name, 0, 0, t.Files);
        if (t.IsRecycleBin)
        {
            var before = t.Bytes;
            int hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); // no confirmation UI (OPOKA already asked), no progress, no sound
            Log.Info($"Recycle Bin emptied (hr={hr:X})");
            return new CleanResult(t.Name, hr == 0 ? before : 0, hr == 0 ? t.Files : 0, 0);
        }
        long freed = 0; int deleted = 0, skipped = 0;
        foreach (var f in Files(t))
        {
            try { var len = f.Length; f.Attributes = FileAttributes.Normal; f.Delete(); freed += len; deleted++; }
            catch { skipped++; } // in use or protected — never forced
        }
        foreach (var p in t.Paths.Where(Directory.Exists))
            try
            {
                foreach (var d in new DirectoryInfo(p).EnumerateDirectories("*", Opts).OrderByDescending(d => d.FullName.Length))
                    try { if (!d.EnumerateFileSystemInfos().Any()) d.Delete(); } catch { }
            }
            catch { }
        Log.Info($"Cleanup {t.Id}: freed {Format.Bytes(freed)}, {deleted} deleted, {skipped} skipped");
        return new CleanResult(t.Name, freed, deleted, skipped);
    });

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
}
