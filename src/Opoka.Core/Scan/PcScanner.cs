using Opoka.Core.Backup;
using Opoka.Core.Cleanup;
using Opoka.Core.Common;
using Opoka.Core.Debloat;
using Opoka.Core.Monitoring;
using Opoka.Core.Power;
using Opoka.Core.Presets;
using Opoka.Core.Startup;
using Opoka.Core.Tweaks;

namespace Opoka.Core.Scan;

public enum Severity { Info, Suggestion, Warning, Good }

public sealed record Finding(string Name, string Description, string Category, string Current, string Recommended,
    string Impact, RiskLevel Risk, string Explanation, Severity Severity, string? NavigateTo = null, string? TweakId = null);

public sealed record ScanReport(DateTime Time, List<Finding> Findings, int StoreApps, int DesktopApps, int StartupEnabled, long CleanableBytes)
{
    public int Recommendations => Findings.Count(f => f.Severity is Severity.Suggestion or Severity.Warning);
}

public static class PcScanner
{
    public static async Task<ScanReport> RunAsync(IProgress<string>? progress = null)
    {
        var f = new List<Finding>();
        var v = WinVersion.Current;

        progress?.Report("Checking Windows version");
        f.Add(v.Build < 19041
            ? new("Windows version", "This Windows build is older than OPOKA's minimum.", "System", v.ToString(), "Windows 10 2004 or newer", "High", RiskLevel.Low, "Many tweaks will be marked unsupported.", Severity.Warning)
            : new("Windows version", "Supported Windows build.", "System", v.ToString(), "—", "—", RiskLevel.Low, "All compatible tweaks are available.", Severity.Good));
        if (!Elevation.IsAdmin)
            f.Add(new("Administrator rights", "OPOKA runs as a standard user. Tweaks marked ADMIN, Windows temp cleanup and FPS capture need elevation.", "System", "Standard user", "Run as administrator when needed", "—", RiskLevel.Low, "Use 'Restart as administrator' in the sidebar.", Severity.Info));

        progress?.Report("Evaluating tweak states");
        var def = PresetManager.BuiltIns.First(p => p.Id == "opoka-default");
        foreach (var item in await TweakEngine.PlanAsync(def.Tweaks))
            if (item.State is TweakState.NotApplied or TweakState.Partial && item.Tweak.IsCompatible(v))
                f.Add(new(item.Tweak.Name, item.Tweak.Description, item.Tweak.Category.ToString(), item.Current, item.Tweak.TargetStateText,
                    item.Tweak.Impact, item.Tweak.Risk, item.Tweak.Explanation, Severity.Suggestion, "Tweaks", item.Tweak.Id));

        var hags = TweakCatalog.Find("gaming.hags")!;
        if (hags.GetState() != TweakState.Applied)
            f.Add(new(hags.Name, hags.Description, "Gaming", hags.CurrentStateText, hags.TargetStateText, hags.Impact, hags.Risk, hags.Explanation, Severity.Info, "Tweaks", hags.Id));
        var dvr = TweakCatalog.Find("gaming.game-dvr")!;
        if (dvr.GetState() != TweakState.Applied)
            f.Add(new(dvr.Name, dvr.Description, "Gaming", dvr.CurrentStateText, dvr.TargetStateText, dvr.Impact, dvr.Risk, dvr.Explanation, Severity.Suggestion, "Tweaks", dvr.Id));

        progress?.Report("Checking power configuration");
        var active = PowerPlans.ActiveFromRegistry();
        var activeName = active is { } g ? PowerPlans.BuiltIn.GetValueOrDefault(g, "Custom plan") : "Unknown";
        if (active == PowerPlans.PowerSaver)
            f.Add(new("Power saver plan active", "The CPU is held at low clocks.", "Power", activeName, SystemInfo.Current.IsLaptop ? "Balanced" : "Balanced or High performance", "High", RiskLevel.Low, "Power saver limits performance noticeably.", Severity.Warning, "Optimizer"));
        else
            f.Add(new("Power plan", "Active power scheme.", "Power", activeName, "—", "—", RiskLevel.Low, SystemInfo.Current.IsLaptop ? "Balanced is ideal on laptops." : "High performance trades power for clocks; Balanced is fine for most desktops.", Severity.Good, "Optimizer"));

        progress?.Report("Listing installed apps");
        int store = 0, desktop = 0, bloat = 0;
        try
        {
            var apps = await AppManager.ListStoreAppsAsync();
            store = apps.Count;
            bloat = apps.Count(a => a.InList(RemoveList.Recommended) && !a.Protected);
        }
        catch (Exception ex) { Log.Warn("Scan: store apps unavailable: " + ex.Message); }
        try { desktop = AppManager.ListDesktopApps().Count; } catch { }
        if (bloat > 0)
            f.Add(new("Optional preinstalled apps", $"{bloat} app(s) from OPOKA's Recommended Remove list are installed.", "Apps", $"{bloat} installed", "Review in Remove", "Low–Medium", RiskLevel.Low, "These apps are optional and reinstallable from the Microsoft Store. Nothing is removed without your selection.", Severity.Suggestion, "Remove"));

        progress?.Report("Reading startup programs");
        var startup = StartupManager.List();
        int enabled = startup.Count(s => s.Enabled);
        f.Add(new("Startup programs", "Programs launched automatically at sign-in.", "Startup", $"{enabled} enabled", enabled > 8 ? "Review — fewer is faster" : "OK", enabled > 8 ? "Medium" : "—", RiskLevel.Low,
            "Each startup program delays sign-in and uses RAM in the background. Disabling is reversible.", enabled > 8 ? Severity.Suggestion : Severity.Good, "Startup"));

        progress?.Report("Measuring disk space");
        foreach (var d in SystemInfo.Drives())
        {
            var freePct = 100 - d.UsedPercent;
            if (freePct < 15)
                f.Add(new($"Low space on {d.Name}", $"{Format.Bytes(d.Free)} free of {Format.Bytes(d.Total)}.", "Storage", $"{freePct:0}% free", "> 15% free", "Medium", RiskLevel.Low, "Low free space slows updates, shader caching and the page file.", Severity.Warning, "Cleanup"));
        }
        long cleanable = 0;
        foreach (var t in CleanupManager.Targets().Where(t => t.DefaultSelected && !t.IsRecycleBin && (!t.RequiresAdmin || Elevation.IsAdmin)))
        {
            await CleanupManager.ScanAsync(t);
            cleanable += t.Bytes;
        }
        if (cleanable > 300L * 1024 * 1024)
            f.Add(new("Temporary files", "Safe-to-delete temporary files found.", "Storage", Format.Bytes(cleanable), "Clean up", "Disk space", RiskLevel.Low, "Only temp/cache locations are scanned; files in use are skipped.", Severity.Suggestion, "Cleanup"));

        progress?.Report("Checking memory");
        var mem = Native.Memory();
        if (mem.dwMemoryLoad > 85)
            f.Add(new("High memory usage", "RAM is nearly full right now.", "Memory", $"{mem.dwMemoryLoad}%", "< 85%", "High", RiskLevel.Low, "Close heavy apps or review startup programs. See Processes.", Severity.Warning, "Processes"));

        var applied = HistoryStore.Default.All.Count(e => e.CanRestore);
        f.Add(new("OPOKA changes", "Changes applied by OPOKA that can be restored.", "OPOKA", $"{applied} active", "—", "—", RiskLevel.Low, "Review or undo them in Backup & Restore.", Severity.Info, "Backup"));

        return new ScanReport(DateTime.Now, f, store, desktop, enabled, cleanable);
    }
}
