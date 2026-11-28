using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Opoka.Core.Tweaks;

namespace Opoka.App.Infrastructure;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

public static class Res
{
    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    public static Brush RiskBrush(RiskLevel r) => Brush(r switch { RiskLevel.Low => "Success", RiskLevel.Medium => "Warning", _ => "Danger" });
    public static Brush RiskSoft(RiskLevel r) => Brush(r switch { RiskLevel.Low => "SuccessSoft", RiskLevel.Medium => "WarningSoft", _ => "DangerSoft" });

    public static string RestartText(RestartNeed r) => r switch
    {
        RestartNeed.Explorer => "Explorer restart", RestartNeed.SignOut => "Sign-out", RestartNeed.Reboot => "Reboot", _ => "",
    };

    public static string Na(double? v, string fmt, string unit = "") => v is { } x ? x.ToString(fmt) + unit : "N/A";
}

/// <summary>Bindable view of one tweak, used by the Tweaks, Customization, Optimizer and Presets pages.</summary>
public sealed class TweakRow(Tweak t) : Observable
{
    public Tweak Tweak { get; } = t;
    public string Name => Tweak.Name;
    public string Description => Tweak.Description;
    public string Explanation => Tweak.Explanation;
    public string Category => Tweak.Category.ToString();
    public string Impact => Tweak.Impact;
    public string Risk => Tweak.Risk.ToString();
    public Brush RiskBrush => Res.RiskBrush(Tweak.Risk);
    public Brush RiskSoft => Res.RiskSoft(Tweak.Risk);
    public string Compatibility => Tweak.Compatibility;
    public bool RequiresAdmin => Tweak.RequiresAdmin;
    public string RestartText => Res.RestartText(Tweak.Restart);
    public bool HasRestart => Tweak.Restart != RestartNeed.None;
    public string Target => Tweak.TargetStateText;
    public string? DocUrl => Tweak.DocUrl;
    public bool HasDoc => DocUrl != null;

    TweakState _state = TweakState.Unknown;
    public TweakState State { get => _state; private set { if (Set(ref _state, value)) { Raise(nameof(StateText)); Raise(nameof(IsApplied)); Raise(nameof(StateBrush)); RaiseVisibility(); } } }
    public bool IsApplied => State == TweakState.Applied;
    public string StateText => State switch
    {
        TweakState.Applied => "Applied", TweakState.Partial => "Partly applied", TweakState.NotApplied => "Not applied",
        TweakState.Unsupported => "Unsupported", _ => "Unknown",
    };
    public Brush StateBrush => Res.Brush(State switch { TweakState.Applied => "Success", TweakState.Partial => "Warning", TweakState.Unsupported => "Text3", _ => "Text2" });

    string _current = "…";
    public string Current { get => _current; private set => Set(ref _current, value); }

    string? _block;
    public string? BlockReason { get => _block; private set { Set(ref _block, value); Raise(nameof(IsBlocked)); RaiseVisibility(); } }
    public bool IsBlocked => BlockReason != null;

    bool _canUndo;
    public bool CanUndo { get => _canUndo; private set { Set(ref _canUndo, value); RaiseVisibility(); } }

    bool _selected;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

    static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AdminVisibility => V(RequiresAdmin);
    public Visibility RestartVisibility => V(HasRestart);
    public Visibility DocVisibility => V(HasDoc);
    public Visibility ApplyVisibility => V(!IsApplied && !IsBlocked && State != TweakState.Unsupported);
    public Visibility UndoVisibility => V(CanUndo);
    public Visibility BlockVisibility => V(IsBlocked && !IsApplied);

    void RaiseVisibility() { Raise(nameof(ApplyVisibility)); Raise(nameof(UndoVisibility)); Raise(nameof(BlockVisibility)); }

    public void Refresh()
    {
        var plan = TweakEngine.Plan(Tweak);
        var undo = TweakEngine.Default.History.LatestRestorable(Tweak.Id) != null;
        Application.Current.Dispatcher.Invoke(() => { State = plan.State; Current = plan.Current; BlockReason = plan.BlockReason; CanUndo = undo; });
    }

    public static Task RefreshAllAsync(IEnumerable<TweakRow> rows) => Task.Run(() => { foreach (var r in rows) r.Refresh(); });
}
