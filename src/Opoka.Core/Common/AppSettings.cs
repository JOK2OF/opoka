namespace Opoka.Core.Common;

public enum OverlayMode { Compact, Detailed, Benchmark }

public sealed class OverlayLayout
{
    public string Name { get; set; } = "Default";
    public OverlayMode Mode { get; set; } = OverlayMode.Detailed;
    public List<string> Metrics { get; set; } = ["FPS", "Frametime", "CPU", "GPU", "GPUTemp", "RAM", "VRAM"];
    public double X { get; set; } = 24;
    public double Y { get; set; } = 24;
    public double Scale { get; set; } = 1.0;
    public double Opacity { get; set; } = 0.85;
    public double BackgroundOpacity { get; set; } = 0.55;
    public string AccentColor { get; set; } = "#A78BFA";
    public string TextColor { get; set; } = "#FFFFFF";

    public OverlayLayout Clone(string? name = null)
    {
        var c = (OverlayLayout)MemberwiseClone();
        c.Metrics = [.. Metrics];
        if (name != null) c.Name = name;
        return c;
    }
}

public sealed class AppSettings
{
    public int RefreshIntervalMs { get; set; } = 1000;
    public string Accent { get; set; } = "Violet";
    public bool Animations { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public string StartPage { get; set; } = "Dashboard";
    public string? PresentMonPath { get; set; }
    /// <summary>Hotkey as "Ctrl+Shift+O" style text.</summary>
    public string OverlayHotkey { get; set; } = "Ctrl+Shift+O";
    public OverlayLayout Overlay { get; set; } = new();
    public List<OverlayLayout> SavedLayouts { get; set; } = [];

    public static AppSettings Current { get; private set; } = Json.Load<AppSettings>(AppPaths.Settings) ?? new AppSettings();

    public static event Action? Changed;

    public void Save()
    {
        RefreshIntervalMs = Math.Clamp(RefreshIntervalMs, 250, 5000);
        Json.Save(AppPaths.Settings, this);
        Changed?.Invoke();
    }
}
