using System.Text.RegularExpressions;
using Microsoft.Win32;
using Opoka.Core.Common;
using Opoka.Core.Tweaks;

namespace Opoka.Core.Power;

public sealed record PowerPlan(Guid Id, string Name, bool Active)
{
    public bool IsBuiltIn => PowerPlans.BuiltIn.ContainsKey(Id);
}

/// <summary>Wraps powercfg.exe — the supported way to manage power schemes.</summary>
public static partial class PowerPlans
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid UltimateTemplate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    public static readonly Dictionary<Guid, string> BuiltIn = new()
    {
        [Balanced] = "Balanced", [HighPerformance] = "High performance", [PowerSaver] = "Power saver", [UltimateTemplate] = "Ultimate Performance",
    };

    [GeneratedRegex(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\((.*)\)\s*(\*)?")]
    private static partial Regex PlanLine();

    public static async Task<List<PowerPlan>> ListAsync()
    {
        var r = await ProcessRunner.RunAsync("powercfg.exe", "/list", 15_000, encoding: ProcessRunner.Oem);
        return r.StdOut.Split('\n').Select(l => PlanLine().Match(l)).Where(m => m.Success)
            .Select(m => new PowerPlan(Guid.Parse(m.Groups[1].Value), m.Groups[2].Value.Trim(), m.Groups[3].Success)).ToList();
    }

    /// <summary>Synchronous read of the active scheme from the registry (cheap, used for tweak state).</summary>
    public static Guid? ActiveFromRegistry()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
        return Guid.TryParse(k?.GetValue("ActivePowerScheme") as string, out var g) ? g : null;
    }

    public static bool Exists(Guid id)
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\{id}");
        return k != null;
    }

    public static async Task SetActiveAsync(Guid id)
    {
        var r = await ProcessRunner.RunAsync("powercfg.exe", $"/setactive {id}", 15_000, encoding: ProcessRunner.Oem);
        if (!r.Ok) throw new InvalidOperationException($"powercfg /setactive failed: {r.StdOut}{r.StdErr}".Trim());
    }

    /// <summary>Adds the hidden Ultimate Performance scheme (supported by Microsoft on Windows 10 1803+). Returns the new GUID.</summary>
    public static async Task<Guid> AddUltimateAsync()
    {
        var r = await ProcessRunner.RunAsync("powercfg.exe", $"-duplicatescheme {UltimateTemplate}", 15_000, encoding: ProcessRunner.Oem);
        var m = Regex.Match(r.StdOut, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        if (!r.Ok || !m.Success) throw new InvalidOperationException($"Could not add the Ultimate Performance plan: {r.StdErr}{r.StdOut}".Trim());
        Log.Info($"Added Ultimate Performance plan {m.Value}");
        return Guid.Parse(m.Value);
    }

    public static async Task DeleteAsync(Guid id)
    {
        if (BuiltIn.ContainsKey(id)) throw new InvalidOperationException("Built-in Windows plans are never deleted by OPOKA.");
        var r = await ProcessRunner.RunAsync("powercfg.exe", $"/delete {id}", 15_000, encoding: ProcessRunner.Oem);
        if (!r.Ok) throw new InvalidOperationException($"powercfg /delete failed: {r.StdOut}{r.StdErr}".Trim());
    }
}

/// <summary>Makes a power scheme active; undo re-activates the previous one. Id form: power.plan.&lt;guid&gt;.</summary>
public sealed class PowerPlanTweak : Tweak
{
    public required Guid Target { get; init; }
    public override string TargetStateText => PowerPlans.BuiltIn.GetValueOrDefault(Target, Target.ToString());
    public override string CurrentStateText => PowerPlans.ActiveFromRegistry() is { } g ? PowerPlans.BuiltIn.GetValueOrDefault(g, g.ToString()[..8]) : "Unknown";
    public override bool IsCompatible(WinVersion v) => base.IsCompatible(v) && PowerPlans.Exists(Target);
    public override TweakState GetState() => PowerPlans.ActiveFromRegistry() == Target ? TweakState.Applied : TweakState.NotApplied;
    public override Task<string> CaptureAsync() => Task.FromResult(PowerPlans.ActiveFromRegistry()?.ToString() ?? PowerPlans.Balanced.ToString());
    public override Task ApplyAsync() => PowerPlans.SetActiveAsync(Target);
    public override Task UndoAsync(string backup) => PowerPlans.SetActiveAsync(Guid.Parse(backup));

    public static PowerPlanTweak For(Guid id, string name) => new()
    {
        Id = $"power.plan.{id}", Name = $"Activate power plan: {name}", Category = TweakCategory.Power, Target = id,
        Description = $"Switches the active Windows power scheme to \"{name}\".",
        Explanation = "Uses powercfg /setactive. The previous scheme is recorded and re-activated on restore.",
        Impact = "Depends on hardware",
    };
}

/// <summary>Turns hibernation (and the hiberfil.sys file) off with powercfg. Disables Fast Startup too.</summary>
public sealed class HibernateTweak : Tweak
{
    static bool? Enabled()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
        return k?.GetValue("HibernateEnabled") is int i ? i != 0 : null;
    }

    public override string TargetStateText => "Hibernation off";
    public override string CurrentStateText => Enabled() switch { true => "Hibernation on", false => "Hibernation off", _ => "Unknown" };
    public override TweakState GetState() => Enabled() == false ? TweakState.Applied : TweakState.NotApplied;
    public override Task<string> CaptureAsync() => Task.FromResult(Enabled() == false ? "off" : "on");
    public override Task ApplyAsync() => Run("off");
    public override Task UndoAsync(string backup) => Run(backup == "off" ? "off" : "on");

    static async Task Run(string state)
    {
        var r = await ProcessRunner.RunAsync("powercfg.exe", $"/hibernate {state}", 30_000, encoding: ProcessRunner.Oem);
        if (!r.Ok) throw new InvalidOperationException($"powercfg /hibernate {state} failed: {r.StdOut}{r.StdErr}".Trim());
    }
}
