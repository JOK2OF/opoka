using System.Diagnostics;
using Microsoft.Win32;
using Opoka.Core.Common;
using Opoka.Core.Tweaks;

namespace Opoka.Core.Startup;

public sealed class StartupItem
{
    public required string Name { get; init; }
    public required string Command { get; init; }
    public required string Location { get; init; }   // human readable
    public required string Type { get; init; }       // Registry / Startup folder
    public required bool AllUsers { get; init; }
    public string Publisher { get; init; } = "";
    public string? ExecutablePath { get; init; }
    public bool Enabled { get; set; }
    internal Hive ApprovedHive { get; init; }
    internal string ApprovedKey { get; init; } = "";
    internal string ApprovedValue { get; init; } = "";
    public bool NeedsAdmin => AllUsers;
}


/// <summary>
/// Startup programs from the Run keys and Startup folders. Disabling uses the same StartupApproved flags as
/// Task Manager, so it is fully reversible and nothing is deleted.
/// </summary>
public static class StartupManager
{
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupItem> List()
    {
        var list = new List<StartupItem>();
        void RunKey(RegistryKey root, Hive hive, string path, string approved, string loc)
        {
            using var k = root.OpenSubKey(path);
            if (k == null) return;
            foreach (var name in k.GetValueNames().Where(n => n != ""))
            {
                var cmd = k.GetValue(name) as string ?? "";
                list.Add(Make(name, cmd, loc, "Registry", hive == Hive.HKLM, hive, Approved + approved, name));
            }
        }
        void Folder(string dir, Hive hive, string loc)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                list.Add(Make(Path.GetFileNameWithoutExtension(f), f, loc, "Startup folder", hive == Hive.HKLM, hive, Approved + "StartupFolder", Path.GetFileName(f)));
        }

        using (var cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            RunKey(cu, Hive.HKCU, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", @"HKCU\…\Run");
        using (var lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        {
            RunKey(lm, Hive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run", @"HKLM\…\Run");
            RunKey(lm, Hive.HKLM, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", @"HKLM\…\WOW6432Node\Run");
        }
        Folder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Hive.HKCU, "User Startup folder");
        Folder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Hive.HKLM, "All users Startup folder");
        return list.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static StartupItem Make(string name, string cmd, string loc, string type, bool all, Hive hive, string approvedKey, string approvedValue)
    {
        var exe = ExtractExe(cmd);
        string publisher = "";
        try { if (exe != null && File.Exists(exe)) publisher = FileVersionInfo.GetVersionInfo(exe).CompanyName ?? ""; } catch { }
        return new StartupItem
        {
            Name = name, Command = cmd, Location = loc, Type = type, AllUsers = all, Publisher = publisher, ExecutablePath = exe,
            ApprovedHive = hive, ApprovedKey = approvedKey, ApprovedValue = approvedValue, Enabled = IsEnabled(hive, approvedKey, approvedValue),
        };
    }

    internal static string? ExtractExe(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.StartsWith('"')) { int e = cmd.IndexOf('"', 1); return e > 1 ? cmd[1..e] : null; }
        int exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? cmd[..(exe + 4)] : cmd.Split(' ')[0];
    }

    static RegistryKey Base(Hive h) => RegistryKey.OpenBaseKey(h == Hive.HKCU ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);

    /// <summary>No StartupApproved entry means enabled. Odd first byte (03/07…) means disabled.</summary>
    static bool IsEnabled(Hive h, string key, string value)
    {
        using var b = Base(h);
        using var k = b.OpenSubKey(key);
        return k?.GetValue(value) is not byte[] { Length: > 0 } bytes || (bytes[0] & 1) == 0;
    }

    public static void SetEnabled(StartupItem item, bool enabled)
    {
        if (item.NeedsAdmin && !Elevation.IsAdmin) throw new UnauthorizedAccessException("This entry applies to all users and requires administrator rights.");
        var data = new byte[12];
        data[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
        using var b = Base(item.ApprovedHive);
        using var k = b.CreateSubKey(item.ApprovedKey, true);
        k.SetValue(item.ApprovedValue, data, RegistryValueKind.Binary);
        item.Enabled = enabled;
        Log.Info($"Startup '{item.Name}' {(enabled ? "enabled" : "disabled")}");
    }
}
