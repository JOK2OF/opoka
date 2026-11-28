using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Opoka.Core.Common;

namespace Opoka.Core.Debloat;

public enum AppSource { Store, Desktop }

public sealed class InstalledApp
{
    public required string Key { get; init; }            // PackageFullName or uninstall registry key path
    public required string Name { get; init; }           // package family name or display name
    public required string DisplayName { get; init; }
    public required AppSource Source { get; init; }
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public long? SizeBytes { get; init; }
    public string? UninstallString { get; init; }
    public bool Protected { get; init; }
    public AppKnowledge? Knowledge { get; init; }
    public string Category => Knowledge?.Category ?? (Source == AppSource.Desktop ? "Desktop programs" : "Other Store apps");
    public bool InList(RemoveList l) => Knowledge is { } k && (k.Lists & l) != 0;
}

public sealed record RemoveOutcome(InstalledApp App, bool Ok, string Message);

/// <summary>Lists and removes apps using only official mechanisms: Remove-AppxPackage and the vendor's own uninstaller.</summary>
public static partial class AppManager
{
    [GeneratedRegex(@"^[A-Za-z0-9._~\-]+$")] private static partial Regex SafePackageName();

    sealed record AppxRow(string Name, string PackageFullName, string? Publisher, string? Version, bool NonRemovable, bool IsFramework, string? SignatureKind, string? InstallLocation);

    public static async Task<List<InstalledApp>> ListStoreAppsAsync()
    {
        var r = await ProcessRunner.PowerShellAsync(
            "Get-AppxPackage | Select-Object Name,PackageFullName,Publisher,@{n='Version';e={$_.Version.ToString()}},NonRemovable,IsFramework,@{n='SignatureKind';e={$_.SignatureKind.ToString()}},InstallLocation | ConvertTo-Json -Compress -Depth 2");
        if (!r.Ok || string.IsNullOrWhiteSpace(r.StdOut)) throw new InvalidOperationException("Get-AppxPackage failed: " + r.StdErr.Trim());
        var json = r.StdOut.Trim();
        if (json.StartsWith('{')) json = $"[{json}]";
        var rows = JsonSerializer.Deserialize<List<AppxRow>>(json, Json.Options) ?? [];

        return rows.Where(x => !x.IsFramework && x.SignatureKind != "System" && !x.Name.EndsWith("Resources", StringComparison.Ordinal))
            .DistinctBy(x => x.Name)
            .Select(x =>
            {
                AppCatalog.Known.TryGetValue(x.Name, out var k);
                return new InstalledApp
                {
                    Key = x.PackageFullName, Name = x.Name, DisplayName = k?.Display ?? Prettify(x.Name), Source = AppSource.Store,
                    Publisher = PublisherName(x.Publisher), Version = x.Version ?? "", Knowledge = k,
                    Protected = x.NonRemovable || AppCatalog.IsProtected(x.Name), SizeBytes = DirSize(x.InstallLocation),
                };
            })
            .OrderBy(a => a.DisplayName).ToList();
    }

    public static List<InstalledApp> ListDesktopApps()
    {
        var list = new List<InstalledApp>();
        void Scan(RegistryKey root, string path)
        {
            using var k = root.OpenSubKey(path);
            if (k == null) return;
            foreach (var sub in k.GetSubKeyNames())
            {
                using var a = k.OpenSubKey(sub);
                if (a?.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                if (a.GetValue("SystemComponent") is int sc && sc == 1) continue;
                if (a.GetValue("ParentKeyName") != null) continue; // updates/patches belong to their parent
                var un = a.GetValue("QuietUninstallString") as string ?? a.GetValue("UninstallString") as string;
                list.Add(new InstalledApp
                {
                    Key = $@"{root.Name}\{path}\{sub}", Name = name, DisplayName = name, Source = AppSource.Desktop,
                    Publisher = a.GetValue("Publisher") as string ?? "", Version = a.GetValue("DisplayVersion") as string ?? "",
                    SizeBytes = a.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : null,
                    UninstallString = a.GetValue("UninstallString") as string ?? un,
                    Protected = string.IsNullOrWhiteSpace(un),
                });
            }
        }
        using (var lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        {
            Scan(lm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            Scan(lm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");
        }
        using (var cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            Scan(cu, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        return list.DistinctBy(a => (a.DisplayName, a.Version)).OrderBy(a => a.DisplayName).ToList();
    }

    /// <summary>Removes a Store app for the current user with Remove-AppxPackage. Reinstallable from the Microsoft Store.</summary>
    public static async Task<RemoveOutcome> RemoveStoreAppAsync(InstalledApp app)
    {
        if (app.Source != AppSource.Store || app.Protected) return new(app, false, "Protected — OPOKA will not remove it.");
        if (!SafePackageName().IsMatch(app.Key)) return new(app, false, "Unexpected package name; refused.");
        var r = await ProcessRunner.PowerShellAsync($"try {{ Remove-AppxPackage -Package '{app.Key}' -ErrorAction Stop; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}", 300_000);
        var o = r.StdOut.Trim();
        var ok = o.EndsWith("OK", StringComparison.Ordinal);
        Log.Info($"Remove-AppxPackage {app.Name}: {(ok ? "OK" : o)}");
        return new(app, ok, ok ? "Removed" : o.Replace("ERR:", "").Trim());
    }

    /// <summary>Launches the program's own uninstaller (it may show its own UI or UAC prompt) and waits for it.</summary>
    public static async Task<RemoveOutcome> UninstallDesktopAppAsync(InstalledApp app)
    {
        if (string.IsNullOrWhiteSpace(app.UninstallString)) return new(app, false, "No uninstaller registered.");
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/s /c \"{app.UninstallString}\"") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            using var p = Process.Start(psi)!;
            await p.WaitForExitAsync();
            // Many uninstallers hand off to a child process; re-check the registry instead of trusting the exit code.
            var still = ListDesktopApps().Any(a => a.Key == app.Key);
            Log.Info($"Uninstall {app.DisplayName}: exit {p.ExitCode}, still present: {still}");
            return new(app, !still, still ? $"Uninstaller finished (exit {p.ExitCode}) but the program is still registered — it may need you to finish its wizard." : "Uninstalled");
        }
        catch (Exception ex) { return new(app, false, ex.Message); }
    }

    static string PublisherName(string? dn) =>
        dn is null ? "" : Regex.Match(dn, "CN=([^,]+)") is { Success: true } m ? m.Groups[1].Value.Trim('"') : dn;

    static string Prettify(string pkg)
    {
        var last = pkg.Split('.').Last();
        return Regex.Replace(last, "(?<=[a-z])(?=[A-Z])", " ");
    }

    static long? DirSize(string? dir)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return new DirectoryInfo(dir).EnumerateFiles("*", opts).Sum(f => f.Length);
        }
        catch { return null; } // WindowsApps is often unreadable for standard users → shown as N/A
    }
}
