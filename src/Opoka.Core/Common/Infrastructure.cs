using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Opoka.Core.Common;

/// <summary>All OPOKA data lives under %AppData%\OPOKA. Nothing is ever sent off the machine.</summary>
public static class AppPaths
{
    public static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OPOKA");

    public static string Settings => Path.Combine(Root, "settings.json");
    public static string History => Path.Combine(Root, "history.json");
    public static string Presets => Ensure(Path.Combine(Root, "presets"));
    public static string Benchmarks => Ensure(Path.Combine(Root, "benchmarks"));
    public static string Logs => Ensure(Path.Combine(Root, "logs"));

    public static string Ensure(string dir) { Directory.CreateDirectory(dir); return dir; }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static T? Load<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null; }
        catch (Exception ex) { Log.Error($"Failed to read {path}", ex); return null; }
    }

    /// <summary>Atomic write: temp file then replace, so a crash never leaves a half-written file.</summary>
    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, overwrite: true);
    }
}

public enum LogLevel { Info, Warning, Error }
public sealed record LogEntry(DateTime Time, LogLevel Level, string Message);

public static class Log
{
    static readonly object Gate = new();
    static readonly LinkedList<LogEntry> Recent = new();
    public static event Action<LogEntry>? Written;

    public static void Info(string msg) => Write(LogLevel.Info, msg);
    public static void Warn(string msg) => Write(LogLevel.Warning, msg);
    public static void Error(string msg, Exception? ex = null) => Write(LogLevel.Error, ex is null ? msg : $"{msg}: {ex.GetType().Name}: {ex.Message}");

    public static IReadOnlyList<LogEntry> Snapshot() { lock (Gate) return Recent.ToList(); }
    public static string CurrentFile => Path.Combine(AppPaths.Logs, $"opoka-{DateTime.Now:yyyy-MM-dd}.log");

    static void Write(LogLevel level, string msg)
    {
        var e = new LogEntry(DateTime.Now, level, msg);
        lock (Gate)
        {
            Recent.AddLast(e);
            if (Recent.Count > 500) Recent.RemoveFirst();
            try { File.AppendAllText(CurrentFile, $"{e.Time:HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}"); } catch { /* logging must never crash the app */ }
        }
        Written?.Invoke(e);
    }
}

public static class Elevation
{
    public static bool IsAdmin { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>Relaunches the current exe elevated (UAC prompt). Returns false if the user declined.</summary>
    public static bool RestartElevated(string args = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // user cancelled UAC
    }
}

public sealed record ProcResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Ok => ExitCode == 0;
}

public static class ProcessRunner
{
    /// <summary>Console tools like powercfg/ipconfig print in the OEM code page (e.g. 850 on fr-FR).</summary>
    public static Encoding Oem { get; } = GetOem();

    static Encoding GetOem()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { return Encoding.UTF8; }
    }

    public static async Task<ProcResult> RunAsync(string file, string args, int timeoutMs = 60_000, CancellationToken ct = default, Encoding? encoding = null)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = encoding ?? Encoding.UTF8, StandardErrorEncoding = encoding ?? Encoding.UTF8,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {file}");
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException($"{file} timed out"); }
        return new ProcResult(p.ExitCode, await outTask, await errTask);
    }

    /// <summary>Runs a fixed PowerShell script. Callers must never interpolate unvalidated input into <paramref name="script"/>.</summary>
    public static Task<ProcResult> PowerShellAsync(string script, int timeoutMs = 120_000, CancellationToken ct = default)
    {
        var prelude = "[Console]::OutputEncoding=[Text.Encoding]::UTF8;$ProgressPreference='SilentlyContinue';";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(prelude + script));
        return RunAsync("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", timeoutMs, ct);
    }
}

public sealed record WinVersion(string ProductName, string DisplayVersion, int Build, int Ubr)
{
    public bool IsWindows11 => Build >= 22000;
    public string Friendly => $"{ProductName} {DisplayVersion}";
    public string BuildText => $"{Build}.{Ubr}";
    public override string ToString() => $"{Friendly} (build {BuildText})";

    public static WinVersion Current { get; } = Read();

    static WinVersion Read()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        int build = int.TryParse(k?.GetValue("CurrentBuildNumber") as string, out var b) ? b : Environment.OSVersion.Version.Build;
        var name = k?.GetValue("ProductName") as string ?? "Windows";
        // ProductName still says "Windows 10" on Windows 11 — documented Microsoft quirk.
        if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
        return new WinVersion(name, k?.GetValue("DisplayVersion") as string ?? "", build, k?.GetValue("UBR") is int u ? u : 0);
    }
}

public static class Format
{
    public static string Bytes(double b)
    {
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        int i = 0;
        while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
        return i == 0 ? $"{b:0} {u[i]}" : $"{b:0.0} {u[i]}";
    }

    public static string Rate(double bytesPerSec) => Bytes(bytesPerSec) + "/s";

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h {t.Minutes}m" : t.TotalHours >= 1 ? $"{t.Hours}h {t.Minutes}m" : $"{t.Minutes}m {t.Seconds}s";
}

public static class Shell
{
    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error($"Could not open {target}", ex); }
    }

    public static void Reveal(string file)
    {
        try { Process.Start("explorer.exe", $"/select,\"{file}\""); } catch (Exception ex) { Log.Error("Reveal failed", ex); }
    }

    /// <summary>Restarts Explorer so shell tweaks take effect. Windows restarts the shell itself; we start it only if it did not.</summary>
    public static async Task RestartExplorerAsync()
    {
        foreach (var p in Process.GetProcessesByName("explorer")) { try { p.Kill(); } catch { } p.Dispose(); }
        await Task.Delay(2000);
        if (Process.GetProcessesByName("explorer").Length == 0) Process.Start("explorer.exe");
        Log.Info("Explorer restarted");
    }
}
