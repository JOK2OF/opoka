using Opoka.Core.Backup;
using Opoka.Core.Common;

namespace Opoka.Core.Tweaks;

/// <summary>What the engine intends to do with one tweak — shown to the user before anything changes.</summary>
public sealed record PlanItem(Tweak Tweak, TweakState State, string Current, string? BlockReason)
{
    public bool CanApply => BlockReason == null && State != TweakState.Applied;
    public bool AlreadyApplied => State == TweakState.Applied;
}

public sealed record TweakOutcome(Tweak Tweak, HistoryResult Result, string Message);

public sealed record BatchResult(string Label, IReadOnlyList<TweakOutcome> Outcomes)
{
    public int Succeeded => Outcomes.Count(o => o.Result == HistoryResult.Success);
    public int Failed => Outcomes.Count(o => o.Result is HistoryResult.Failed or HistoryResult.RolledBack);
    public int Skipped => Outcomes.Count(o => o.Result == HistoryResult.Skipped);
    public IEnumerable<RestartNeed> Restarts => Outcomes.Where(o => o.Result == HistoryResult.Success).Select(o => o.Tweak.Restart).Where(r => r != RestartNeed.None).Distinct();
}

/// <summary>
/// The single path through which OPOKA modifies Windows:
/// compatibility → current state → plan shown → backup → apply → verify → journal → rollback on failure.
/// One batch at a time: concurrent operations are refused, never interleaved.
/// </summary>
public sealed class TweakEngine(HistoryStore history)
{
    readonly SemaphoreSlim _gate = new(1, 1);
    public static TweakEngine Default { get; } = new(HistoryStore.Default);
    public HistoryStore History => history;
    public bool IsBusy => _gate.CurrentCount == 0;

    public static string? BlockReason(Tweak t)
    {
        if (!t.IsCompatible(WinVersion.Current)) return $"Not compatible with {WinVersion.Current.Friendly} (needs {t.Compatibility})";
        if (t.RequiresAdmin && !Elevation.IsAdmin) return "Requires administrator";
        return null;
    }

    public static PlanItem Plan(Tweak t)
    {
        var compatible = t.IsCompatible(WinVersion.Current);
        var state = compatible ? t.GetState() : TweakState.Unsupported;
        return new PlanItem(t, state, compatible ? t.CurrentStateText : "—", BlockReason(t));
    }

    public static Task<List<PlanItem>> PlanAsync(IEnumerable<Tweak> tweaks) => Task.Run(() => tweaks.Select(Plan).ToList());

    public async Task<BatchResult> ApplyAsync(IEnumerable<Tweak> tweaks, string label, IProgress<(int done, int total, string name)>? progress = null)
    {
        if (!await _gate.WaitAsync(0)) throw new InvalidOperationException("Another OPOKA operation is already running.");
        try
        {
            var list = tweaks.DistinctBy(t => t.Id).ToList();
            var batch = Guid.NewGuid();
            var outcomes = new List<TweakOutcome>();
            Log.Info($"Batch '{label}' started: {list.Count} tweak(s)");
            for (int i = 0; i < list.Count; i++)
            {
                progress?.Report((i, list.Count, list[i].Name));
                outcomes.Add(await Task.Run(() => ApplyOne(list[i], batch, label)));
            }
            progress?.Report((list.Count, list.Count, "Done"));
            var r = new BatchResult(label, outcomes);
            Log.Info($"Batch '{label}' finished: {r.Succeeded} ok, {r.Failed} failed, {r.Skipped} skipped");
            return r;
        }
        finally { _gate.Release(); }
    }

    async Task<TweakOutcome> ApplyOne(Tweak t, Guid batch, string label)
    {
        var entry = new HistoryEntry
        {
            BatchId = batch, BatchLabel = label, Action = HistoryAction.Apply, TweakId = t.Id, TweakName = t.Name,
            Category = t.Category.ToString(), After = t.TargetStateText,
        };
        if (BlockReason(t) is { } reason) return Journal(entry, t, HistoryResult.Skipped, reason);

        entry.Before = t.CurrentStateText;
        if (t.GetState() == TweakState.Applied) return Journal(entry, t, HistoryResult.Skipped, "Already applied — nothing changed");

        string backup;
        try { backup = await t.CaptureAsync(); }
        catch (Exception ex) { return Journal(entry, t, HistoryResult.Failed, $"Backup failed, nothing changed: {ex.Message}"); }

        try
        {
            await t.ApplyAsync();
            if (!t.Validate()) throw new InvalidOperationException("Verification failed: Windows did not keep the new value");
            entry.Backup = backup;
            entry.After = t.CurrentStateText;
            return Journal(entry, t, HistoryResult.Success, "Applied");
        }
        catch (Exception ex)
        {
            // Roll back whatever part of the tweak landed, so a failure never leaves a half-applied state.
            try { await t.UndoAsync(backup); return Journal(entry, t, HistoryResult.RolledBack, $"{Friendly(ex)} — rolled back"); }
            catch (Exception rb) { entry.Backup = backup; return Journal(entry, t, HistoryResult.Failed, $"{Friendly(ex)}; rollback also failed: {rb.Message}"); }
        }
    }

    TweakOutcome Journal(HistoryEntry e, Tweak t, HistoryResult r, string msg)
    {
        e.Result = r;
        if (r != HistoryResult.Success) e.Error = msg;
        history.Add(e);
        if (r is HistoryResult.Failed or HistoryResult.RolledBack) Log.Error($"{t.Id}: {msg}"); else Log.Info($"{t.Id}: {msg}");
        return new TweakOutcome(t, r, msg);
    }

    static string Friendly(Exception ex) => ex switch
    {
        UnauthorizedAccessException or System.Security.SecurityException => "Access denied by Windows",
        _ => ex.Message,
    };

    /// <summary>Restores entries newest-first (so stacked changes unwind in the right order).</summary>
    public async Task<BatchResult> RestoreAsync(IEnumerable<HistoryEntry> entries, string label)
    {
        if (!await _gate.WaitAsync(0)) throw new InvalidOperationException("Another OPOKA operation is already running.");
        try
        {
            var outcomes = new List<TweakOutcome>();
            var batch = Guid.NewGuid();
            foreach (var e in entries.Where(e => e.CanRestore).OrderByDescending(e => e.Timestamp))
            {
                var t = TweakCatalog.Find(e.TweakId);
                var log = new HistoryEntry { BatchId = batch, BatchLabel = label, Action = HistoryAction.Restore, TweakId = e.TweakId, TweakName = e.TweakName, Category = e.Category, Before = t?.CurrentStateText ?? "", After = e.Before };
                if (t == null) { outcomes.Add(Journal(log, new UnknownTweak(e), HistoryResult.Failed, "Tweak no longer exists in this OPOKA version")); continue; }
                if (t.RequiresAdmin && !Elevation.IsAdmin) { outcomes.Add(Journal(log, t, HistoryResult.Skipped, "Requires administrator")); continue; }
                try
                {
                    await Task.Run(() => t.UndoAsync(e.Backup!));
                    e.RestoredAt = DateTime.Now;
                    history.Update(e);
                    log.After = t.CurrentStateText;
                    outcomes.Add(Journal(log, t, HistoryResult.Success, "Restored"));
                }
                catch (Exception ex) { outcomes.Add(Journal(log, t, HistoryResult.Failed, Friendly(ex))); }
            }
            return new BatchResult(label, outcomes);
        }
        finally { _gate.Release(); }
    }

    sealed class UnknownTweak : Tweak
    {
        [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
        public UnknownTweak(HistoryEntry e) { Id = e.TweakId; Name = e.TweakName; Category = TweakCategory.Windows; Description = ""; Explanation = ""; }
        public override string TargetStateText => "";
        public override string CurrentStateText => "";
        public override TweakState GetState() => TweakState.Unknown;
        public override Task<string> CaptureAsync() => throw new NotSupportedException();
        public override Task ApplyAsync() => throw new NotSupportedException();
        public override Task UndoAsync(string backup) => throw new NotSupportedException();
    }
}
