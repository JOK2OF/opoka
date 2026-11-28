using Microsoft.Win32;
using Opoka.Core.Backup;
using Opoka.Core.Benchmark;
using Opoka.Core.Monitoring;
using Opoka.Core.Presets;
using Opoka.Core.Startup;
using Opoka.Core.Tweaks;
using Xunit.Abstractions;

namespace Opoka.Tests;

public class CoreTests(ITestOutputHelper output)
{
    const string TestKey = @"Software\OPOKA_UnitTest";

    static RegistryTweak TestTweak(string sub) => new()
    {
        Id = "test." + sub, Name = "Test", Category = TweakCategory.Windows, Description = "", Explanation = "",
        Sets =
        [
            new(Hive.HKCU, $@"{TestKey}\{sub}\Deep", "Dword", RegistryValueKind.DWord, 1),
            new(Hive.HKCU, $@"{TestKey}\{sub}", "Text", RegistryValueKind.String, "new"),
        ],
    };

    [Fact]
    public async Task RegistryTweak_RoundTrip_RestoresValuesAndRemovesCreatedKeys()
    {
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
        using (var k = Registry.CurrentUser.CreateSubKey($@"{TestKey}\rt")) k.SetValue("Text", "original");
        var t = TestTweak("rt");

        Assert.Equal(TweakState.NotApplied, t.GetState());
        var backup = await t.CaptureAsync();
        await t.ApplyAsync();
        Assert.Equal(TweakState.Applied, t.GetState());

        await t.UndoAsync(backup);
        Assert.Equal("original", Registry.CurrentUser.OpenSubKey($@"{TestKey}\rt")!.GetValue("Text"));
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{TestKey}\rt\Deep")); // created by the tweak → removed
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
    }

    [Fact]
    public async Task Engine_AppliesJournalsAndRestores()
    {
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
        var history = new HistoryStore(Path.Combine(Path.GetTempPath(), $"opoka-hist-{Guid.NewGuid():N}.json"));
        var engine = new TweakEngine(history);
        var t = TestTweak("eng");

        var r = await engine.ApplyAsync([t], "unit");
        Assert.Equal(1, r.Succeeded);
        var again = await engine.ApplyAsync([t], "unit");
        Assert.Equal(1, again.Skipped); // already applied → nothing changed

        var entry = Assert.Single(history.All, e => e.CanRestore);
        // RestoreAsync resolves tweaks through the catalog; test tweaks are not in it, so undo directly via the entry backup.
        await t.UndoAsync(entry.Backup!);
        Assert.Equal(TweakState.NotApplied, t.GetState());
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{TestKey}\eng"));
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
    }

    [Fact]
    public void Catalog_IdsUnique_AndPresetsReferenceKnownTweaks()
    {
        Assert.Equal(TweakCatalog.All.Count, TweakCatalog.All.Select(t => t.Id).Distinct().Count());
        foreach (var p in PresetManager.BuiltIns)
            Assert.Null(PresetManager.Validate(p));
        Assert.All(TweakCatalog.All, t => Assert.False(string.IsNullOrWhiteSpace(t.Explanation)));
    }

    [Fact]
    public void PresetImport_RejectsUnknownTweaks_AcceptsValid()
    {
        var dir = Directory.CreateTempSubdirectory("opoka-presets").FullName;
        var pm = new PresetManager(dir);
        var bad = Path.Combine(dir, "bad.txt");
        File.WriteAllText(bad, """{"SchemaVersion":1,"Id":"x","Name":"Evil","TweakIds":["rm.rf"]}""");
        Assert.Throws<InvalidDataException>(() => pm.Import(bad));
        File.WriteAllText(bad, "not json");
        Assert.Throws<InvalidDataException>(() => pm.Import(bad));

        var file = Path.Combine(dir, "export.txt");
        pm.Export(PresetManager.BuiltIns[2], file);
        var imported = pm.Import(file);
        Assert.Equal(PresetManager.BuiltIns[2].TweakIds, imported.TweakIds);
        Assert.Single(pm.LoadUser());
    }

    [Fact]
    public void FrameStats_ComputedFromFrametimes()
    {
        var ft = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(50.0, 10)).ToList();
        var s = FrameStats.Compute(ft)!;
        Assert.Equal(1000.0 / ft.Average(), s.AvgFps, 3);
        Assert.Equal(20.0, s.OnePercentLow, 3);     // slowest 1% = ten 50 ms frames
        Assert.Null(s.PointOnePercentLow);          // not enough frames to be reliable
        Assert.Null(FrameStats.Compute([16.6, 16.7]));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --min", "C:\\Program Files\\App\\app.exe")]
    [InlineData("C:\\Tools\\tool.exe /background", "C:\\Tools\\tool.exe")]
    public void Startup_ExtractsExecutable(string cmd, string exe) => Assert.Equal(exe, StartupManager.ExtractExe(cmd));

    [Fact]
    public async Task HardwareMonitor_ProducesPlausibleSnapshot()
    {
        var tcs = new TaskCompletionSource<HardwareSnapshot>();
        int n = 0;
        using (HardwareMonitor.Shared.Subscribe(s => { if (++n == 3) tcs.TrySetResult(s); }))
        {
            var s = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(20));
            output.WriteLine($"CPU {s.CpuPercent:0.0}% @ {s.CpuMhz:0} MHz, cores {s.CorePercents.Length}, RAM {s.RamPercent:0}%");
            output.WriteLine($"GPU {s.GpuPercent}% src={HardwareMonitor.Shared.GpuSensorSource} temp={s.Gpu.TempC} hotspot={s.Gpu.HotspotC} mem={s.Gpu.MemTempC} core={s.Gpu.CoreMhz} memclk={s.Gpu.MemMhz} power={s.Gpu.PowerW} fan={s.Gpu.FanRpm}rpm/{s.Gpu.FanPercent}% VRAM {s.VramUsed}/{s.VramTotal}");
            output.WriteLine("Disks: " + string.Join("; ", s.Disks.Select(d => $"{d.Name} {d.ActivePercent:0}%")));
            Assert.InRange(s.CpuPercent, 0, 100);
            Assert.True(s.RamTotal > 0);
            Assert.Equal(Environment.ProcessorCount, s.CorePercents.Length);
            if (s.Gpu.TempC is { } t) Assert.InRange(t, 5, 115);
            if (s.Gpu.CoreMhz is { } c) Assert.InRange(c, 0, 4000);
        }
    }
}

public class AdlDump(ITestOutputHelper output)
{
    [Fact]
    public void DumpAdlSensors()
    {
        var s = AdlSensors.TryCreate(SystemInfo.Current.PrimaryGpu?.Name) as AdlSensors;
        if (s == null) { output.WriteLine("no ADL"); return; }
        output.WriteLine(string.Join(" ", s.DumpSupported().Select(kv => $"[{kv.Key}]={kv.Value}")));
        s.Dispose();
    }
}

public class FlagTweakTests
{
    [Fact]
    public async Task StringFlagTweak_ClearsOnlyItsBit_AndRestores()
    {
        const string key = @"Software\OPOKA_UnitTest\Flags";
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\OPOKA_UnitTest", false);
        using (var k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue("Flags", "510");
        var t = new StringFlagTweak { Id = "t", Name = "t", Category = TweakCategory.Gaming, Description = "", Explanation = "", Hive = Hive.HKCU, Path = key, ValueName = "Flags", ClearMask = 4, WindowsDefault = 510 };
        Assert.Equal(TweakState.NotApplied, t.GetState());
        var b = await t.CaptureAsync();
        await t.ApplyAsync();
        Assert.Equal("506", Registry.CurrentUser.OpenSubKey(key)!.GetValue("Flags"));
        await t.UndoAsync(b);
        Assert.Equal("510", Registry.CurrentUser.OpenSubKey(key)!.GetValue("Flags"));
        using (var k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue("Flags", "498"); // user already cleared 0x4 and 0x8
        Assert.Equal(TweakState.Applied, t.GetState());
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\OPOKA_UnitTest", false);
    }
}
