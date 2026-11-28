using System.Text.Json;
using Microsoft.Win32;
using Opoka.Core.Common;

namespace Opoka.Core.Tweaks;

public enum Hive { HKCU, HKLM }

/// <summary>One registry value a tweak sets. <see cref="Value"/> is int (DWORD), long (QWORD), string or byte[].</summary>
public sealed record RegSet(Hive Hive, string Path, string Name, RegistryValueKind Kind, object Value)
{
    public string Display => $@"{Hive}\{Path}\{(Name == "" ? "(Default)" : Name)} = {Reg.Show(Value)}";
}

/// <summary>Exact pre-change snapshot of one value, so undo restores byte-for-byte (or deletes what we created).</summary>
public sealed record RegBackup(Hive Hive, string Path, string Name, bool Existed, RegistryValueKind Kind, string? Data, string? CreatedKey);

public static class Reg
{
    public static RegistryKey Base(Hive h) => RegistryKey.OpenBaseKey(h == Hive.HKCU ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);

    public static object? Read(Hive h, string path, string name)
    {
        using var b = Base(h);
        using var k = b.OpenSubKey(path);
        return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public static bool KeyExists(Hive h, string path) { using var b = Base(h); using var k = b.OpenSubKey(path); return k != null; }

    public static string Show(object? v) => v switch
    {
        null => "(not set)",
        byte[] bytes => BitConverter.ToString(bytes.Take(8).ToArray()) + (bytes.Length > 8 ? "…" : ""),
        string s => $"\"{s}\"",
        string[] arr => string.Join(";", arr),
        _ => v.ToString()!,
    };

    public static bool Matches(object? current, object target) => (current, target) switch
    {
        (null, _) => false,
        (byte[] a, byte[] b) => a.SequenceEqual(b),
        (int a, int b) => a == b,
        (long a, long b) => a == b,
        // REG_SZ "0" vs DWORD 0 style mismatches count as different on purpose: Windows reads the kind.
        _ => Equals(current, target),
    };

    public static string? Serialize(object? v) => v switch
    {
        null => null,
        byte[] b => Convert.ToBase64String(b),
        string[] arr => string.Join("\0", arr),
        _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
    };

    public static object Deserialize(RegistryValueKind kind, string data) => kind switch
    {
        RegistryValueKind.DWord => int.Parse(data, System.Globalization.CultureInfo.InvariantCulture),
        RegistryValueKind.QWord => long.Parse(data),
        RegistryValueKind.Binary => Convert.FromBase64String(data),
        RegistryValueKind.MultiString => data.Split('\0'),
        _ => data,
    };
}

/// <summary>A tweak made of one or more registry values. Applied when every value matches its target.</summary>
public sealed class RegistryTweak : Tweak
{
    public required RegSet[] Sets { get; init; }
    /// <summary>Optional: tweak only offered when this key exists (e.g. a service is installed).</summary>
    public (Hive Hive, string Path)? RequiresKey { get; init; }
    public string? TargetText { get; init; }

    public override string TargetStateText => TargetText ?? string.Join(", ", Sets.Select(s => Reg.Show(s.Value)));

    public override string CurrentStateText
    {
        get
        {
            try { return string.Join(", ", Sets.Select(s => Reg.Show(Reg.Read(s.Hive, s.Path, s.Name)))); }
            catch { return "Unreadable"; }
        }
    }

    public override bool IsCompatible(WinVersion v) =>
        base.IsCompatible(v) && (RequiresKey is not { } k || Reg.KeyExists(k.Hive, k.Path));

    public override TweakState GetState()
    {
        try
        {
            int hits = Sets.Count(s => Reg.Matches(Reg.Read(s.Hive, s.Path, s.Name), s.Value));
            return hits == Sets.Length ? TweakState.Applied : hits == 0 ? TweakState.NotApplied : TweakState.Partial;
        }
        catch { return TweakState.Unknown; }
    }

    public override Task<string> CaptureAsync()
    {
        var list = Sets.Select(s =>
        {
            using var b = Reg.Base(s.Hive);
            using var k = b.OpenSubKey(s.Path);
            var v = k?.GetValue(s.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return new RegBackup(s.Hive, s.Path, s.Name, v != null, v != null ? k!.GetValueKind(s.Name) : s.Kind, Reg.Serialize(v), FirstMissingKey(s.Hive, s.Path));
        }).ToList();
        return Task.FromResult(JsonSerializer.Serialize(list, Json.Options));
    }

    public override Task ApplyAsync()
    {
        foreach (var s in Sets)
        {
            using var b = Reg.Base(s.Hive);
            using var k = b.CreateSubKey(s.Path, writable: true) ?? throw new UnauthorizedAccessException($"Cannot open {s.Hive}\\{s.Path}");
            k.SetValue(s.Name, s.Value, s.Kind);
        }
        return Task.CompletedTask;
    }

    public override Task UndoAsync(string backup)
    {
        var list = JsonSerializer.Deserialize<List<RegBackup>>(backup, Json.Options) ?? throw new InvalidDataException("Empty backup");
        foreach (var r in list)
        {
            using var b = Reg.Base(r.Hive);
            using (var k = b.OpenSubKey(r.Path, writable: true))
            {
                if (r.Existed) (k ?? b.CreateSubKey(r.Path, true)).SetValue(r.Name, Reg.Deserialize(r.Kind, r.Data ?? ""), r.Kind);
                else k?.DeleteValue(r.Name, throwOnMissingValue: false);
            }
            if (r.CreatedKey != null) DeleteEmptyChain(b, r.Path, r.CreatedKey);
        }
        return Task.CompletedTask;
    }

    /// <summary>Topmost key in the path that does not exist yet (the one CreateSubKey would create).</summary>
    static string? FirstMissingKey(Hive h, string path)
    {
        var parts = path.Split('\\');
        using var b = Reg.Base(h);
        for (int i = 1; i <= parts.Length; i++)
        {
            var p = string.Join('\\', parts.Take(i));
            using var k = b.OpenSubKey(p);
            if (k == null) return p;
        }
        return null;
    }

    /// <summary>Deletes keys we created, bottom-up, but only while they are empty — never someone else's data.</summary>
    static void DeleteEmptyChain(RegistryKey b, string path, string stopAt)
    {
        for (var p = path; p.Length >= stopAt.Length; p = p[..Math.Max(0, p.LastIndexOf('\\'))])
        {
            using (var k = b.OpenSubKey(p))
            {
                if (k == null) { if (p == stopAt) break; continue; }
                if (k.ValueCount > 0 || k.SubKeyCount > 0) break;
            }
            b.DeleteSubKey(p, throwOnMissingSubKey: false);
            if (p == stopAt || !p.Contains('\\')) break;
        }
    }
}

/// <summary>
/// Clears specific bits of a numeric value stored as REG_SZ (e.g. accessibility Flags), leaving every other bit as
/// the user set it. Applied when all bits in <see cref="ClearMask"/> are already clear.
/// </summary>
public sealed class StringFlagTweak : Tweak
{
    public required Hive Hive { get; init; }
    public required string Path { get; init; }
    public required string ValueName { get; init; }
    public required int ClearMask { get; init; }
    public required int WindowsDefault { get; init; }

    int Current() => int.TryParse(Reg.Read(Hive, Path, ValueName) as string, out var v) ? v : WindowsDefault;

    public override string TargetStateText => $"bit 0x{ClearMask:X} cleared";
    public override string CurrentStateText => Reg.Read(Hive, Path, ValueName) is string s ? $"\"{s}\"" : "(not set)";
    public override TweakState GetState() => (Current() & ClearMask) == 0 ? TweakState.Applied : TweakState.NotApplied;

    public override Task<string> CaptureAsync() => Task.FromResult(Reg.Read(Hive, Path, ValueName) as string ?? "");

    public override Task ApplyAsync()
    {
        using var b = Reg.Base(Hive);
        using var k = b.CreateSubKey(Path, true);
        k.SetValue(ValueName, (Current() & ~ClearMask).ToString(), Microsoft.Win32.RegistryValueKind.String);
        return Task.CompletedTask;
    }

    public override Task UndoAsync(string backup)
    {
        using var b = Reg.Base(Hive);
        using var k = b.CreateSubKey(Path, true);
        if (backup.Length == 0) k.DeleteValue(ValueName, false);
        else k.SetValue(ValueName, backup, Microsoft.Win32.RegistryValueKind.String);
        return Task.CompletedTask;
    }
}
