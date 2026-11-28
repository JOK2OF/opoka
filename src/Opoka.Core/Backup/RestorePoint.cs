using Opoka.Core.Common;

namespace Opoka.Core.Backup;

/// <summary>
/// Windows System Restore checkpoint. A complement to OPOKA's own journal, not a guarantee:
/// System Protection may be off, and Windows creates at most one point per 24 h by default.
/// </summary>
public static class RestorePoint
{
    public static async Task<(bool ok, string message)> CreateAsync(string description = "OPOKA")
    {
        if (!Elevation.IsAdmin) return (false, "Creating a restore point requires administrator rights.");
        var r = await ProcessRunner.PowerShellAsync(
            "try { Checkpoint-Computer -Description 'OPOKA checkpoint' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningVariable w 3>$null; " +
            "if ($w) { 'WARN:' + $w[0] } else { 'OK' } } catch { 'ERR:' + $_.Exception.Message }", 180_000);
        var o = r.StdOut.Trim();
        Log.Info($"Restore point: {o}");
        return o switch
        {
            "OK" => (true, "System restore point created."),
            _ when o.StartsWith("WARN:") => (false, "Windows skipped it: " + o[5..] + " (only one restore point per 24 h is allowed by default)."),
            _ => (false, "Windows refused: " + (o.StartsWith("ERR:") ? o[4..] : o + r.StdErr) + " — System Protection may be disabled for drive C:."),
        };
    }
}
