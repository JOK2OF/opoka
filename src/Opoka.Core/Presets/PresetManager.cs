using System.Text.Json;
using Opoka.Core.Common;
using Opoka.Core.Tweaks;

namespace Opoka.Core.Presets;

public sealed class Preset
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Tagline { get; set; } = "";
    public List<string> TweakIds { get; set; } = [];
    /// <summary>Optional Remove-page selection list this preset suggests (never removes apps by itself).</summary>
    public string? RemoveList { get; set; }
    public bool BuiltIn { get; set; }

    public IEnumerable<Tweak> Tweaks => TweakIds.Select(TweakCatalog.Find).OfType<Tweak>();
    public RiskLevel MaxRisk => Tweaks.Select(t => t.Risk).DefaultIfEmpty(RiskLevel.Low).Max();
    public Preset Copy(string name) => new() { Name = name, Description = Description, Tagline = Tagline, TweakIds = [.. TweakIds], RemoveList = RemoveList };
}

public sealed class PresetManager
{
    readonly string _dir;
    public PresetManager(string dir) { _dir = dir; }
    public static PresetManager Default { get; } = new(AppPaths.Presets);

    public const int MaxNameLength = 60;
    const long MaxImportBytes = 256 * 1024;

    static readonly string[] BaseClean = ["privacy.advertising-id", "privacy.tailored", "privacy.start-suggestions", "privacy.silent-app-installs", "privacy.tips", "privacy.settings-suggestions", "privacy.feedback-frequency"];
    static readonly string[] Snappy = ["visual.transparency-off", "visual.minimize-animation", "visual.taskbar-animations", "visual.aero-peek", "perf.menu-delay"];
    static readonly string[] GamingCore = ["gaming.game-mode", "gaming.game-dvr", "gaming.hags", "gaming.mouse-accel", "gaming.sticky-keys", "perf.startup-delay", "power.high-performance", "privacy.tips", "privacy.start-suggestions"];

    public static IReadOnlyList<Preset> BuiltIns { get; } =
    [
        P("opoka-default", "OPOKA DEFAULT", "Balanced & safe", "Removes ads, suggestions and nags, keeps Game Mode on and shortens startup. Safe for nearly every PC.",
            [.. BaseClean, "gaming.game-mode", "perf.startup-delay", "windows.file-extensions", "windows.storage-sense"]),
        P("opoka-performance", "OPOKA PERFORMANCE", "Responsive desktop", "Default plus fewer visual effects, no background Store apps and the High performance power plan.",
            [.. BaseClean, "gaming.game-mode", "perf.startup-delay", "windows.file-extensions", "windows.storage-sense", .. Snappy, "perf.background-apps", "power.high-performance"]),
        P("opoka-gaming", "OPOKA GAMING", "Built for play", "Game Mode, no background recording, GPU scheduling, raw mouse input and no Sticky Keys pop-ups. Security stays intact.",
            GamingCore),
        P("opoka-competitive", "OPOKA COMPETITIVE", "Minimal & controlled", "Gaming plus a quiet, minimal environment: no animations, no transparency, no update P2P upload, telemetry service off. No risky latency 'hacks'.",
            [.. GamingCore, .. Snappy, "network.delivery-optimization-p2p", "privacy.lockscreen-tips", "svc.diagtrack", "svc.mapsbroker", "svc.retaildemo", "windows.end-task"]),
        P("opoka-laptop", "OPOKA LAPTOP", "Battery-aware", "Balanced power plan, no background recording or Store background tasks, less transparency. Keeps hibernation and sleep untouched.",
            ["power.balanced", "gaming.game-mode", "gaming.game-dvr", "perf.startup-delay", "perf.background-apps", "privacy.tips", "privacy.start-suggestions", "windows.storage-sense", "visual.transparency-off"]),
        P("opoka-privacy", "OPOKA PRIVACY", "Data stays home", "Every documented privacy switch OPOKA knows, plus the telemetry service and update P2P off. Each change is listed and reversible.",
            [.. TweakCatalog.All.Where(t => t.Category == TweakCategory.Privacy).Select(t => t.Id), "svc.diagtrack", "svc.dmwappushservice", "network.delivery-optimization-p2p"]),
        P("opoka-clean", "OPOKA CLEAN", "Declutter", "Stops Windows reinstalling promoted apps, enables Storage Sense and pre-selects the Recommended list on the Remove page — you still pick every app.",
            ["privacy.silent-app-installs", "privacy.start-suggestions", "privacy.settings-suggestions", "windows.storage-sense"], "Recommended"),
        P("custom", "CUSTOM", "Your selection", "Start empty and pick exactly the tweaks you want.", []),
    ];

    static Preset P(string id, string name, string tag, string desc, string[] ids, string? remove = null) =>
        new() { Id = id, Name = name, Tagline = tag, Description = desc, TweakIds = [.. ids.Distinct()], BuiltIn = true, RemoveList = remove };

    public List<Preset> LoadUser()
    {
        var list = new List<Preset>();
        foreach (var f in Directory.EnumerateFiles(_dir, "*.json"))
        {
            var p = Json.Load<Preset>(f);
            if (p != null && Validate(p) is null) { p.BuiltIn = false; list.Add(p); }
            else Log.Warn($"Ignored invalid preset file {Path.GetFileName(f)}");
        }
        return list.OrderBy(p => p.Name).ToList();
    }

    /// <summary>Returns an error message, or null when the preset is valid.</summary>
    public static string? Validate(Preset p)
    {
        if (p.SchemaVersion != 1) return $"Unsupported preset version {p.SchemaVersion}.";
        if (string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > MaxNameLength) return $"Name must be 1–{MaxNameLength} characters.";
        if (p.Description?.Length > 1000) return "Description is too long.";
        if (p.TweakIds is null || p.TweakIds.Count > 500) return "Invalid tweak list.";
        if (!System.Text.RegularExpressions.Regex.IsMatch(p.Id ?? "", "^[a-zA-Z0-9-]{1,64}$")) return "Invalid preset id.";
        var unknown = p.TweakIds.Where(id => TweakCatalog.Find(id) is null).ToList();
        return unknown.Count > 0 ? $"Unknown tweak id(s): {string.Join(", ", unknown.Take(5))}" : null;
    }

    public void Save(Preset p)
    {
        if (p.BuiltIn) throw new InvalidOperationException("Built-in presets cannot be overwritten — duplicate it first.");
        if (Validate(p) is { } err) throw new InvalidDataException(err);
        Json.Save(PathFor(p), p);
    }

    public void Delete(Preset p) { if (!p.BuiltIn) File.Delete(PathFor(p)); }

    public Preset Duplicate(Preset p, string? name = null)
    {
        var c = p.Copy(Truncate(name ?? p.Name + " (copy)"));
        Save(c);
        return c;
    }

    public void Export(Preset p, string file)
    {
        var c = p.Copy(p.Name);
        c.Id = p.BuiltIn ? Guid.NewGuid().ToString("N") : p.Id;
        File.WriteAllText(file, JsonSerializer.Serialize(c, Json.Options));
    }

    /// <summary>Strictly validated import: size cap, schema, known tweak ids only. Gets a fresh id.</summary>
    public Preset Import(string file)
    {
        if (new FileInfo(file).Length > MaxImportBytes) throw new InvalidDataException("File is too large to be an OPOKA preset.");
        Preset? p;
        try { p = JsonSerializer.Deserialize<Preset>(File.ReadAllText(file), Json.Options); }
        catch (JsonException ex) { throw new InvalidDataException("Not a valid OPOKA preset JSON: " + ex.Message); }
        if (p is null) throw new InvalidDataException("Empty preset file.");
        p.Id = Guid.NewGuid().ToString("N");
        p.BuiltIn = false;
        if (Validate(p) is { } err) throw new InvalidDataException(err);
        Save(p);
        return p;
    }

    static string Truncate(string s) => s.Length <= MaxNameLength ? s : s[..MaxNameLength];
    string PathFor(Preset p) => Path.Combine(_dir, p.Id + ".json");
}
