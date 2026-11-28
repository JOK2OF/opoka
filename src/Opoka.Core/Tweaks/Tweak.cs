using Opoka.Core.Common;

namespace Opoka.Core.Tweaks;

public enum TweakCategory { Performance, Gaming, Privacy, Visual, Network, Power, Windows, Services }
public enum RiskLevel { Low, Medium, High }
public enum TweakState { Applied, NotApplied, Partial, Unsupported, Unknown }
public enum RestartNeed { None, Explorer, SignOut, Reboot }

/// <summary>
/// Common contract for every system change OPOKA can make. UI never touches the system directly:
/// it asks the <see cref="TweakEngine"/>, which uses these members in a fixed order
/// (compatibility → state → capture backup → apply → validate → log).
/// </summary>
public abstract class Tweak
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required TweakCategory Category { get; init; }
    public required string Description { get; init; }
    /// <summary>Why the change matters and what exactly it touches.</summary>
    public required string Explanation { get; init; }
    /// <summary>Honest, qualitative impact. Never a promised FPS number.</summary>
    public string Impact { get; init; } = "Low";
    public RiskLevel Risk { get; init; } = RiskLevel.Low;
    public bool RequiresAdmin { get; init; }
    public RestartNeed Restart { get; init; } = RestartNeed.None;
    public int MinBuild { get; init; } = 19041;
    public int MaxBuild { get; init; } = int.MaxValue;
    public string? DocUrl { get; init; }
    public virtual bool IsReversible => true;

    public abstract string TargetStateText { get; }
    public abstract string CurrentStateText { get; }

    public virtual string Compatibility =>
        MaxBuild == int.MaxValue ? (MinBuild >= 22000 ? "Windows 11" : "Windows 10 2004+ / 11") : $"Builds {MinBuild}–{MaxBuild}";

    public virtual bool IsCompatible(WinVersion v) => v.Build >= MinBuild && v.Build <= MaxBuild;

    public abstract TweakState GetState();

    /// <summary>Serialised snapshot of everything <see cref="ApplyAsync"/> will change.</summary>
    public abstract Task<string> CaptureAsync();
    public abstract Task ApplyAsync();
    public abstract Task UndoAsync(string backup);

    public virtual bool Validate() => GetState() == TweakState.Applied;

    public override string ToString() => $"{Id} ({Name})";
}
