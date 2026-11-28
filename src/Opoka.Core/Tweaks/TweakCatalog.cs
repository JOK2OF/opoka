using Microsoft.Win32;
using Opoka.Core.Power;

namespace Opoka.Core.Tweaks;

/// <summary>
/// The built-in tweak library. Every entry is a documented Windows setting, reversible through
/// OPOKA's backup. Nothing here disables Defender, the firewall, Windows Update or UAC — by design.
/// </summary>
public static class TweakCatalog
{
    const string CDM = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    const string ADV = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const string PERSONALIZE = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    static RegSet U(string path, string name, int v) => new(Hive.HKCU, path, name, RegistryValueKind.DWord, v);
    static RegSet Us(string path, string name, string v) => new(Hive.HKCU, path, name, RegistryValueKind.String, v);
    static RegSet M(string path, string name, int v) => new(Hive.HKLM, path, name, RegistryValueKind.DWord, v);

    public static IReadOnlyList<Tweak> All { get; } = Build();
    static readonly Dictionary<string, Tweak> ById = All.ToDictionary(t => t.Id);

    /// <summary>Resolves a tweak id, including dynamic ids like power.plan.&lt;guid&gt; recorded in history.</summary>
    public static Tweak? Find(string id)
    {
        if (ById.TryGetValue(id, out var t)) return t;
        if (id.StartsWith("power.plan.") && Guid.TryParse(id["power.plan.".Length..], out var g))
            return PowerPlanTweak.For(g, PowerPlans.BuiltIn.GetValueOrDefault(g, g.ToString()[..8]));
        return null;
    }

    static RegistryTweak Service(string name, string display, int start, string startText, string why, RiskLevel risk, string consequence) => new()
    {
        Id = $"svc.{name.ToLowerInvariant()}", Name = $"{display} service → {startText}", Category = TweakCategory.Services,
        Description = why, Explanation = $"Sets HKLM\\SYSTEM\\CurrentControlSet\\Services\\{name}\\Start. {consequence} Takes effect after a restart; the original start type is restored on undo.",
        Sets = [M($@"SYSTEM\CurrentControlSet\Services\{name}", "Start", start)], TargetText = startText,
        RequiresKey = (Hive.HKLM, $@"SYSTEM\CurrentControlSet\Services\{name}"),
        Risk = risk, RequiresAdmin = true, Restart = RestartNeed.Reboot, Impact = "Low",
    };

    static List<Tweak> Build() =>
    [
        // ───────────── PERFORMANCE ─────────────
        new RegistryTweak
        {
            Id = "perf.startup-delay", Name = "Remove startup apps delay", Category = TweakCategory.Performance,
            Description = "Explorer waits a few seconds after sign-in before launching startup apps. This removes that artificial delay.",
            Explanation = "Sets StartupDelayInMSec = 0 under HKCU\\…\\Explorer\\Serialize. Startup apps launch immediately after sign-in; the desktop may feel busier for the first seconds.",
            Impact = "Startup apps available sooner", Sets = [U(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0)],
            Restart = RestartNeed.SignOut,
        },
        new RegistryTweak
        {
            Id = "perf.menu-delay", Name = "Faster menu display", Category = TweakCategory.Performance,
            Description = "Reduces the hover delay before cascading menus open from 400 ms to 100 ms.",
            Explanation = "Sets HKCU\\Control Panel\\Desktop\\MenuShowDelay = \"100\" (Windows default \"400\"). Purely a responsiveness feel change.",
            Impact = "UI feels snappier", Sets = [Us(@"Control Panel\Desktop", "MenuShowDelay", "100")], Restart = RestartNeed.SignOut,
        },
        new RegistryTweak
        {
            Id = "perf.background-apps", Name = "Block Store apps running in background", Category = TweakCategory.Performance,
            Description = "Prevents Microsoft Store apps from running background tasks when not open.",
            Explanation = "Sets GlobalUserDisabled = 1 under HKCU\\…\\BackgroundAccessApplications (the 'Let apps run in background' master switch). Store apps such as Mail or Phone Link stop receiving live notifications while closed. Desktop (Win32) programs are not affected.",
            Impact = "Fewer background tasks", Risk = RiskLevel.Medium,
            Sets = [U(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1)],
        },

        // ───────────── GAMING ─────────────
        new RegistryTweak
        {
            Id = "gaming.game-mode", Name = "Game Mode on", Category = TweakCategory.Gaming,
            Description = "Ensures Windows Game Mode is enabled. It prioritises the foreground game and pauses Windows Update driver installs and restart notifications while playing.",
            Explanation = "Sets AutoGameModeEnabled = 1 under HKCU\\Software\\Microsoft\\GameBar (Settings › Gaming › Game Mode).",
            Impact = "Fewer interruptions while gaming", Sets = [U(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1)],
            DocUrl = "https://support.xbox.com/help/games-apps/game-setup-and-play/use-game-mode-gaming-on-pc",
        },
        new RegistryTweak
        {
            Id = "gaming.game-dvr", Name = "Disable background game recording", Category = TweakCategory.Gaming,
            Description = "Turns off Xbox Game Bar background capture ('record what happened'). The Game Bar itself keeps working.",
            Explanation = "Sets GameDVR_Enabled = 0 (HKCU\\System\\GameConfigStore) and AppCaptureEnabled = 0 (HKCU\\…\\GameDVR). Background recording continuously encodes video; turning it off frees GPU encoder and disk activity.",
            Impact = "Removes capture overhead", Sets = [U(@"System\GameConfigStore", "GameDVR_Enabled", 0), U(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0)],
        },
        new RegistryTweak
        {
            Id = "gaming.hags", Name = "Hardware-accelerated GPU scheduling", Category = TweakCategory.Gaming,
            Description = "Lets the GPU manage its own memory scheduling (WDDM 2.7+). Required for DLSS Frame Generation; effect on FPS varies by GPU and driver.",
            Explanation = "Sets HwSchMode = 2 under HKLM\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers (Settings › Display › Graphics › Default graphics settings). Only honoured when the GPU driver supports it. Measure with the Benchmark page before/after.",
            Impact = "Varies — measure it", Sets = [M(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)],
            RequiresAdmin = true, Restart = RestartNeed.Reboot,
        },
        new RegistryTweak
        {
            Id = "gaming.mouse-accel", Name = "Disable mouse acceleration", Category = TweakCategory.Gaming,
            Description = "Turns off 'Enhance pointer precision' so cursor movement maps 1:1 to mouse movement.",
            Explanation = "Sets MouseSpeed, MouseThreshold1 and MouseThreshold2 to \"0\" under HKCU\\Control Panel\\Mouse — identical to unticking 'Enhance pointer precision'. Applies at next sign-in.",
            Impact = "Consistent aim", Sets = [Us(@"Control Panel\Mouse", "MouseSpeed", "0"), Us(@"Control Panel\Mouse", "MouseThreshold1", "0"), Us(@"Control Panel\Mouse", "MouseThreshold2", "0")],
            Restart = RestartNeed.SignOut,
        },
        new StringFlagTweak
        {
            Id = "gaming.sticky-keys", Name = "Disable Sticky Keys shortcut", Category = TweakCategory.Gaming,
            Description = "Stops the Sticky Keys prompt from appearing when Shift is pressed five times mid-game.",
            Explanation = "Clears only the SKF_HOTKEYACTIVE bit (0x4) of HKCU\\Control Panel\\Accessibility\\StickyKeys\\Flags (Windows default \"510\" → \"506\"). Every other accessibility bit stays as you set it; Sticky Keys remains available in Settings.",
            Impact = "No pop-ups in game", Hive = Hive.HKCU, Path = @"Control Panel\Accessibility\StickyKeys", ValueName = "Flags", ClearMask = 0x4, WindowsDefault = 510,
            Restart = RestartNeed.SignOut,
        },

        // ───────────── PRIVACY ─────────────
        new RegistryTweak
        {
            Id = "privacy.advertising-id", Name = "Disable advertising ID", Category = TweakCategory.Privacy,
            Description = "Apps can no longer use your advertising ID to show personalised ads.",
            Explanation = "Sets Enabled = 0 under HKCU\\…\\AdvertisingInfo (Settings › Privacy › General).",
            Impact = "Privacy", Sets = [U(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.tailored", Name = "Disable tailored experiences", Category = TweakCategory.Privacy,
            Description = "Microsoft stops using diagnostic data to personalise tips, ads and recommendations.",
            Explanation = "Sets TailoredExperiencesWithDiagnosticDataEnabled = 0 under HKCU\\…\\Privacy.",
            Impact = "Privacy", Sets = [U(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.start-suggestions", Name = "Disable Start menu suggestions", Category = TweakCategory.Privacy,
            Description = "Removes promoted apps and suggestions from Start.",
            Explanation = "Sets SystemPaneSuggestionsEnabled = 0 and SubscribedContent-338388Enabled = 0 under ContentDeliveryManager.",
            Impact = "Cleaner Start", Sets = [U(CDM, "SystemPaneSuggestionsEnabled", 0), U(CDM, "SubscribedContent-338388Enabled", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.silent-app-installs", Name = "Block automatic suggested app installs", Category = TweakCategory.Privacy,
            Description = "Stops Windows from silently installing promoted apps (games, social apps) for your account.",
            Explanation = "Sets SilentInstalledAppsEnabled = 0 under ContentDeliveryManager. Apps already installed are not removed — use the Remove page for that.",
            Impact = "No surprise apps", Sets = [U(CDM, "SilentInstalledAppsEnabled", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.tips", Name = "Disable tips and 'get even more out of Windows'", Category = TweakCategory.Privacy,
            Description = "Stops tip notifications and the post-update 'finish setting up' screens.",
            Explanation = "Sets SubscribedContent-338389Enabled = 0 and SoftLandingEnabled = 0 under ContentDeliveryManager, and ScoobeSystemSettingEnabled = 0 under UserProfileEngagement.",
            Impact = "Fewer interruptions", Sets = [U(CDM, "SubscribedContent-338389Enabled", 0), U(CDM, "SoftLandingEnabled", 0), U(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.settings-suggestions", Name = "Disable suggested content in Settings", Category = TweakCategory.Privacy,
            Description = "Removes promotional suggestions shown inside the Settings app.",
            Explanation = "Sets SubscribedContent-338393Enabled, -353694Enabled and -353696Enabled = 0 under ContentDeliveryManager.",
            Impact = "Cleaner Settings", Sets = [U(CDM, "SubscribedContent-338393Enabled", 0), U(CDM, "SubscribedContent-353694Enabled", 0), U(CDM, "SubscribedContent-353696Enabled", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.lockscreen-tips", Name = "Disable lock screen tips and facts", Category = TweakCategory.Privacy,
            Description = "Removes 'fun facts, tips and tricks' overlays from the lock screen.",
            Explanation = "Sets RotatingLockScreenOverlayEnabled = 0 and SubscribedContent-338387Enabled = 0 under ContentDeliveryManager.",
            Impact = "Privacy", Sets = [U(CDM, "RotatingLockScreenOverlayEnabled", 0), U(CDM, "SubscribedContent-338387Enabled", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.language-list", Name = "Hide language list from websites", Category = TweakCategory.Privacy,
            Description = "Websites can no longer read your installed language list to localise content.",
            Explanation = "Sets HttpAcceptLanguageOptOut = 1 under HKCU\\Control Panel\\International\\User Profile.",
            Impact = "Privacy", Sets = [U(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1)],
        },
        new RegistryTweak
        {
            Id = "privacy.app-launch-tracking", Name = "Disable app launch tracking", Category = TweakCategory.Privacy,
            Description = "Windows stops tracking which apps you launch. Side effect: the 'Most used' list in Start stays empty.",
            Explanation = "Sets Start_TrackProgs = 0 under HKCU\\…\\Explorer\\Advanced.",
            Impact = "Privacy", Sets = [U(ADV, "Start_TrackProgs", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.web-search-start", Name = "Disable web results in Start search", Category = TweakCategory.Privacy,
            Description = "Start search only searches your PC instead of sending queries to Bing.",
            Explanation = "Sets the documented policy DisableSearchBoxSuggestions = 1 under HKCU\\Software\\Policies\\Microsoft\\Windows\\Explorer. Requires an Explorer restart.",
            Impact = "Privacy, faster search", Sets = [U(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)], Restart = RestartNeed.Explorer,
        },
        new RegistryTweak
        {
            Id = "privacy.feedback-frequency", Name = "Never ask for feedback", Category = TweakCategory.Privacy,
            Description = "Windows stops prompting you for feedback surveys.",
            Explanation = "Sets NumberOfSIUFInPeriod = 0 under HKCU\\Software\\Microsoft\\Siuf\\Rules (Settings › Privacy › Diagnostics › Feedback frequency).",
            Impact = "Fewer interruptions", Sets = [U(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)],
        },
        new RegistryTweak
        {
            Id = "privacy.telemetry-required", Name = "Diagnostic data: required only", Category = TweakCategory.Privacy,
            Description = "Limits diagnostic data sent to Microsoft to the 'Required' level (no optional data).",
            Explanation = "Sets the documented policy AllowTelemetry = 1 under HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection. The 'Security/0' level is only honoured on Enterprise/Education, so OPOKA does not pretend to set it on Home/Pro.",
            Impact = "Privacy", Sets = [M(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1)], RequiresAdmin = true,
            DocUrl = "https://learn.microsoft.com/windows/privacy/configure-windows-diagnostic-data-in-your-organization",
        },
        new RegistryTweak
        {
            Id = "privacy.activity-history", Name = "Disable activity history", Category = TweakCategory.Privacy,
            Description = "Windows stops collecting and uploading your activity history (apps, files, sites).",
            Explanation = "Sets policies PublishUserActivities = 0 and UploadUserActivities = 0 under HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\System.",
            Impact = "Privacy", Sets = [M(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0), M(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0)],
            RequiresAdmin = true,
        },

        // ───────────── VISUAL ─────────────
        new RegistryTweak
        {
            Id = "visual.dark-mode", Name = "Dark mode (apps and system)", Category = TweakCategory.Visual,
            Description = "Switches Windows and apps to the dark theme. Undo returns to your previous mode.",
            Explanation = "Sets AppsUseLightTheme = 0 and SystemUsesLightTheme = 0 under HKCU\\…\\Themes\\Personalize.",
            Impact = "Appearance", Sets = [U(PERSONALIZE, "AppsUseLightTheme", 0), U(PERSONALIZE, "SystemUsesLightTheme", 0)],
        },
        new RegistryTweak
        {
            Id = "visual.transparency-off", Name = "Disable transparency effects", Category = TweakCategory.Visual,
            Description = "Turns off acrylic/mica blur on the taskbar, Start and windows. Slightly lowers GPU work on the desktop.",
            Explanation = "Sets EnableTransparency = 0 under HKCU\\…\\Themes\\Personalize (Settings › Personalisation › Colours).",
            Impact = "Low", Sets = [U(PERSONALIZE, "EnableTransparency", 0)],
        },
        new RegistryTweak
        {
            Id = "visual.minimize-animation", Name = "Disable minimise/maximise animation", Category = TweakCategory.Visual,
            Description = "Windows snap open and closed instantly.",
            Explanation = "Sets MinAnimate = \"0\" under HKCU\\Control Panel\\Desktop\\WindowMetrics.",
            Impact = "Snappier feel", Sets = [Us(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0")], Restart = RestartNeed.SignOut,
        },
        new RegistryTweak
        {
            Id = "visual.taskbar-animations", Name = "Disable taskbar animations", Category = TweakCategory.Visual,
            Description = "Removes taskbar button animations.",
            Explanation = "Sets TaskbarAnimations = 0 under HKCU\\…\\Explorer\\Advanced.",
            Impact = "Snappier feel", Sets = [U(ADV, "TaskbarAnimations", 0)], Restart = RestartNeed.Explorer,
        },
        new RegistryTweak
        {
            Id = "visual.aero-peek", Name = "Disable Peek at desktop", Category = TweakCategory.Visual,
            Description = "Hovering the far right of the taskbar no longer makes windows transparent.",
            Explanation = "Sets EnableAeroPeek = 0 under HKCU\\Software\\Microsoft\\Windows\\DWM.",
            Impact = "Low", Sets = [U(@"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0)], Restart = RestartNeed.Explorer,
        },
        new RegistryTweak
        {
            Id = "visual.taskbar-left", Name = "Align taskbar to the left", Category = TweakCategory.Visual,
            Description = "Moves the Windows 11 taskbar icons to the left, like Windows 10.",
            Explanation = "Sets TaskbarAl = 0 under HKCU\\…\\Explorer\\Advanced.", MinBuild = 22000,
            Impact = "Appearance", Sets = [U(ADV, "TaskbarAl", 0)],
        },
        new RegistryTweak
        {
            Id = "visual.taskview-button", Name = "Hide Task View button", Category = TweakCategory.Visual,
            Description = "Removes the Task View button from the taskbar (Win+Tab still works).",
            Explanation = "Sets ShowTaskViewButton = 0 under HKCU\\…\\Explorer\\Advanced.",
            Impact = "Appearance", Sets = [U(ADV, "ShowTaskViewButton", 0)],
        },
        new RegistryTweak
        {
            Id = "visual.search-icon", Name = "Taskbar search as icon only", Category = TweakCategory.Visual,
            Description = "Replaces the wide search box with a compact search icon.",
            Explanation = "Sets SearchboxTaskbarMode = 1 under HKCU\\…\\Search.",
            Impact = "Appearance", Sets = [U(@"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1)],
        },
        new RegistryTweak
        {
            Id = "visual.widgets", Name = "Hide Widgets button", Category = TweakCategory.Visual,
            Description = "Removes the Widgets (weather/news) button from the taskbar.",
            Explanation = "Sets TaskbarDa = 0 under HKCU\\…\\Explorer\\Advanced. Some recent Windows 11 builds protect this value; if Windows refuses, OPOKA reports the failure and changes nothing.",
            Impact = "Appearance", MinBuild = 22000, Sets = [U(ADV, "TaskbarDa", 0)],
        },
        new RegistryTweak
        {
            Id = "visual.classic-context-menu", Name = "Classic right-click menu", Category = TweakCategory.Visual,
            Description = "Shows the full Windows 10-style context menu directly instead of 'Show more options'.",
            Explanation = "Creates an empty InprocServer32 default value under HKCU\\Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}. Undo deletes exactly the keys OPOKA created. Requires an Explorer restart.",
            Impact = "Appearance", MinBuild = 22000, Restart = RestartNeed.Explorer,
            Sets = [Us(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "")], TargetText = "Classic menu",
        },

        // ───────────── WINDOWS ─────────────
        new RegistryTweak
        {
            Id = "windows.file-extensions", Name = "Show file extensions", Category = TweakCategory.Windows,
            Description = "Explorer shows extensions like .exe or .pdf — also a security plus (spot 'invoice.pdf.exe').",
            Explanation = "Sets HideFileExt = 0 under HKCU\\…\\Explorer\\Advanced.",
            Impact = "Usability & safety", Sets = [U(ADV, "HideFileExt", 0)],
        },
        new RegistryTweak
        {
            Id = "windows.hidden-files", Name = "Show hidden files", Category = TweakCategory.Windows,
            Description = "Explorer shows hidden files and folders (protected system files stay hidden).",
            Explanation = "Sets Hidden = 1 under HKCU\\…\\Explorer\\Advanced.",
            Impact = "Usability", Sets = [U(ADV, "Hidden", 1)],
        },
        new RegistryTweak
        {
            Id = "windows.explorer-thispc", Name = "Open Explorer to 'This PC'", Category = TweakCategory.Windows,
            Description = "File Explorer opens on drives instead of Home/Quick access.",
            Explanation = "Sets LaunchTo = 1 under HKCU\\…\\Explorer\\Advanced.",
            Impact = "Usability", Sets = [U(ADV, "LaunchTo", 1)],
        },
        new RegistryTweak
        {
            Id = "windows.end-task", Name = "'End task' in taskbar right-click", Category = TweakCategory.Windows,
            Description = "Adds End task to taskbar app menus to kill a frozen game or app quickly.",
            Explanation = "Sets TaskbarEndTask = 1 under HKCU\\…\\Explorer\\Advanced\\TaskbarDeveloperSettings (Windows 11 23H2+).",
            Impact = "Usability", MinBuild = 22631, Sets = [U(ADV + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1)],
        },
        new RegistryTweak
        {
            Id = "windows.storage-sense", Name = "Enable Storage Sense", Category = TweakCategory.Windows,
            Description = "Windows automatically frees space (temp files, recycle bin per your Storage Sense settings) when the disk runs low.",
            Explanation = "Sets value \"01\" = 1 under HKCU\\…\\StorageSense\\Parameters\\StoragePolicy (Settings › System › Storage › Storage Sense).",
            Impact = "Keeps disk tidy", Sets = [U(@"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 1)],
        },
        new RegistryTweak
        {
            Id = "windows.long-paths", Name = "Enable long file paths", Category = TweakCategory.Windows,
            Description = "Allows supporting apps to use paths longer than 260 characters.",
            Explanation = "Sets LongPathsEnabled = 1 under HKLM\\SYSTEM\\CurrentControlSet\\Control\\FileSystem.",
            Impact = "Compatibility", Sets = [M(@"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1)], RequiresAdmin = true,
        },

        // ───────────── NETWORK ─────────────
        new RegistryTweak
        {
            Id = "network.delivery-optimization-p2p", Name = "Disable update peer-to-peer upload", Category = TweakCategory.Network,
            Description = "Windows Update stops downloading from / uploading to other PCs. Updates still arrive from Microsoft.",
            Explanation = "Sets the documented policy DODownloadMode = 0 (HTTP only) under HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\DeliveryOptimization. Saves upload bandwidth; it does not lower ping.",
            Impact = "Saves upload bandwidth", Sets = [M(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0)], RequiresAdmin = true,
            DocUrl = "https://learn.microsoft.com/windows/deployment/do/waas-delivery-optimization-reference",
        },

        // ───────────── POWER ─────────────
        new PowerPlanTweak
        {
            Id = "power.high-performance", Name = "High performance power plan", Category = TweakCategory.Power, Target = PowerPlans.HighPerformance,
            Description = "Activates the built-in High performance scheme: the CPU keeps higher minimum clocks. Desktop-oriented.",
            Explanation = "Uses powercfg /setactive. Increases idle power draw and heat. Unavailable on many laptops with Modern Standby, which only expose Balanced.",
            Impact = "Higher clocks, more power", Risk = RiskLevel.Medium,
        },
        new PowerPlanTweak
        {
            Id = "power.balanced", Name = "Balanced power plan", Category = TweakCategory.Power, Target = PowerPlans.Balanced,
            Description = "Activates Balanced: Windows' recommended scheme that boosts when needed and saves power at idle. Best for laptops.",
            Explanation = "Uses powercfg /setactive. The previous plan is restored on undo.",
            Impact = "Battery & temperature",
        },
        new HibernateTweak
        {
            Id = "power.hibernate-off", Name = "Disable hibernation", Category = TweakCategory.Power,
            Description = "Deletes hiberfil.sys (often several GB) and disables Fast Startup. Not recommended on laptops.",
            Explanation = "Runs powercfg /hibernate off. Undo runs powercfg /hibernate on. Fast Startup depends on hibernation and will be off while this is applied.",
            Impact = "Frees disk space", Risk = RiskLevel.Medium, RequiresAdmin = true,
        },

        // ───────────── SERVICES (curated, never security / update / network-critical) ─────────────
        Service("DiagTrack", "Connected User Experiences and Telemetry", 4, "Disabled",
            "Sends optional diagnostic and usage data to Microsoft.", RiskLevel.Low, "Windows keeps working normally; Feedback Hub diagnostics stop."),
        Service("dmwappushservice", "Device Management WAP Push", 4, "Disabled",
            "Routes WAP push messages used for device management telemetry.", RiskLevel.Low, "Only needed on MDM-managed (work) PCs."),
        Service("MapsBroker", "Downloaded Maps Manager", 3, "Manual",
            "Updates offline maps in the background.", RiskLevel.Low, "Maps still work; offline map updates happen when the app is opened."),
        Service("RetailDemo", "Retail Demo", 4, "Disabled",
            "Only used by store demo PCs.", RiskLevel.Low, "No effect on a normal PC."),
        Service("Fax", "Fax", 4, "Disabled",
            "Fax sending/receiving.", RiskLevel.Low, "Fax stops working."),
        Service("WerSvc", "Windows Error Reporting", 4, "Disabled",
            "Collects and sends crash reports.", RiskLevel.Medium, "Crash reports are no longer generated, which makes troubleshooting harder."),
        Service("Spooler", "Print Spooler", 4, "Disabled",
            "Manages printing. Only disable if you never print or use 'Print to PDF'.", RiskLevel.Medium, "All printing, including Microsoft Print to PDF, stops working."),
        Service("SysMain", "SysMain (Superfetch)", 3, "Manual",
            "Preloads frequently used apps into RAM. Helpful on HDDs, debated on SSDs.", RiskLevel.Medium, "App launch prefetching stops; measure before deciding."),
        Service("WSearch", "Windows Search indexer", 3, "Manual",
            "Indexes files for fast search.", RiskLevel.Medium, "Start/Explorer/Outlook search becomes slower."),
    ];
}
