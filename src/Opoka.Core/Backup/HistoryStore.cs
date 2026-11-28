using System.Text;
using Opoka.Core.Common;

namespace Opoka.Core.Backup;

public enum HistoryResult { Success, Failed, Skipped, RolledBack }
public enum HistoryAction { Apply, Restore }

public sealed class HistoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BatchId { get; set; }
    public string BatchLabel { get; set; } = "";
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public HistoryAction Action { get; set; }
    public string TweakId { get; set; } = "";
    public string TweakName { get; set; } = "";
    public string Category { get; set; } = "";
    public string Before { get; set; } = "";
    public string After { get; set; } = "";
    /// <summary>Serialised original state, used to restore. Null when nothing was changed.</summary>
    public string? Backup { get; set; }
    public HistoryResult Result { get; set; }
    public string? Error { get; set; }
    public string WindowsVersion { get; set; } = WinVersion.Current.ToString();
    /// <summary>Set when this apply entry has been undone.</summary>
    public DateTime? RestoredAt { get; set; }

    public bool CanRestore => Action == HistoryAction.Apply && Result == HistoryResult.Success && Backup != null && RestoredAt == null;
}

/// <summary>Persistent, append-mostly change journal in %AppData%\OPOKA\history.json.</summary>
public sealed class HistoryStore
{
    readonly string _path;
    readonly object _gate = new();
    List<HistoryEntry> _entries;

    public event Action? Changed;

    public HistoryStore(string path)
    {
        _path = path;
        _entries = Json.Load<List<HistoryEntry>>(path) ?? [];
    }

    public static HistoryStore Default { get; } = new(AppPaths.History);

    public IReadOnlyList<HistoryEntry> All { get { lock (_gate) return _entries.OrderByDescending(e => e.Timestamp).ToList(); } }

    public void Add(HistoryEntry e) { lock (_gate) { _entries.Add(e); Persist(); } Changed?.Invoke(); }

    public void Update(HistoryEntry e) { lock (_gate) Persist(); Changed?.Invoke(); }

    /// <summary>Latest still-restorable apply of a tweak (what its Undo button reverts).</summary>
    public HistoryEntry? LatestRestorable(string tweakId)
    {
        lock (_gate) return _entries.Where(e => e.TweakId == tweakId && e.CanRestore).MaxBy(e => e.Timestamp);
    }

    void Persist() => Json.Save(_path, _entries);

    public string ExportCsv()
    {
        var sb = new StringBuilder("Timestamp,Action,Batch,TweakId,Tweak,Category,Before,After,Result,Error,Restored,Windows\r\n");
        static string Q(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
        foreach (var e in All)
            sb.AppendLine(string.Join(',', Q(e.Timestamp.ToString("s")), e.Action, Q(e.BatchLabel), Q(e.TweakId), Q(e.TweakName), e.Category,
                Q(e.Before), Q(e.After), e.Result, Q(e.Error), Q(e.RestoredAt?.ToString("s")), Q(e.WindowsVersion)));
        return sb.ToString();
    }
}
