namespace Opoka.Core.Debloat;

[Flags]
public enum RemoveList { None = 0, Recommended = 1, Gaming = 2, Minimal = 4, Privacy = 8 }

public sealed record AppKnowledge(string Display, string Category, string Description, string Why, string Consequence, RemoveList Lists);

/// <summary>
/// What OPOKA knows about common preinstalled Store apps. Lists only pre-select; the user confirms every removal.
/// Protected packages are never offered: removing them breaks the Store, Xbox sign-in, updates or the shell.
/// </summary>
public static class AppCatalog
{
    const RemoveList All4 = RemoveList.Recommended | RemoveList.Gaming | RemoveList.Minimal | RemoveList.Privacy;

    public static readonly Dictionary<string, AppKnowledge> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.BingNews"] = new("Microsoft News", "Microsoft apps", "News feed app.", "Rarely used; pulls content in the background.", "None. Reinstallable from the Microsoft Store.", All4),
        ["Microsoft.BingWeather"] = new("Weather", "Microsoft apps", "MSN Weather app.", "Duplicate of the Widgets/web weather.", "None. Reinstallable from the Store.", RemoveList.Recommended | RemoveList.Minimal),
        ["Microsoft.BingSearch"] = new("Bing Search", "Microsoft apps", "Bing search integration app.", "Web search add-on most users do not need.", "None for local search.", All4),
        ["Microsoft.GetHelp"] = new("Get Help", "Microsoft apps", "Microsoft support assistant.", "Rarely used.", "Some Settings troubleshooter links open the web instead.", RemoveList.Recommended | RemoveList.Minimal),
        ["Microsoft.Getstarted"] = new("Tips", "Microsoft apps", "Windows tips app.", "Promotional content.", "None.", All4),
        ["Microsoft.MicrosoftSolitaireCollection"] = new("Solitaire Collection", "Games", "Card games with ads.", "Ad-supported preinstalled game.", "None. Reinstallable from the Store.", RemoveList.Recommended | RemoveList.Gaming | RemoveList.Minimal),
        ["Microsoft.People"] = new("People", "Microsoft apps", "Contacts app (legacy).", "Deprecated app.", "None.", RemoveList.Recommended | RemoveList.Minimal),
        ["Microsoft.WindowsFeedbackHub"] = new("Feedback Hub", "Microsoft apps", "Send feedback to Microsoft.", "Only needed for Insider/feedback.", "You can no longer file feedback.", All4),
        ["Microsoft.MicrosoftOfficeHub"] = new("Microsoft 365 (Office hub)", "Microsoft apps", "Launcher promoting Microsoft 365.", "A promotional launcher, not Office itself.", "None. Installed Office apps keep working.", RemoveList.Recommended | RemoveList.Minimal),
        ["Microsoft.Todos"] = new("Microsoft To Do", "Microsoft apps", "Task list app.", "Unused by many.", "Your tasks stay in your Microsoft account.", RemoveList.Minimal),
        ["Microsoft.WindowsMaps"] = new("Maps", "Microsoft apps", "Offline maps app.", "Rarely used on desktops.", "None.", RemoveList.Recommended | RemoveList.Minimal),
        ["Microsoft.549981C3F5F10"] = new("Cortana", "Microsoft apps", "Legacy Cortana app.", "Discontinued assistant.", "None.", All4),
        ["Microsoft.PowerAutomateDesktop"] = new("Power Automate", "Microsoft apps", "Desktop automation tool.", "Niche tool.", "Your flows stop running.", RemoveList.Recommended | RemoveList.Minimal),
        ["Microsoft.MixedReality.Portal"] = new("Mixed Reality Portal", "Microsoft apps", "WMR headset setup.", "Only needed with a Windows Mixed Reality headset.", "WMR headsets need it.", RemoveList.Recommended | RemoveList.Gaming | RemoveList.Minimal),
        ["Microsoft.SkypeApp"] = new("Skype", "Communication", "Skype (retired service).", "Skype has been retired by Microsoft.", "None.", All4),
        ["Microsoft.ZuneVideo"] = new("Films & TV", "Media", "Legacy video player.", "Replaced by Media Player.", "Use Media Player or VLC instead.", RemoveList.Minimal),
        ["Microsoft.Office.OneNote"] = new("OneNote for Windows 10", "Microsoft apps", "Legacy OneNote app.", "Superseded by OneNote (Microsoft 365).", "Unsynced local notebooks may be lost — sync first.", RemoveList.Minimal),
        ["Microsoft.OutlookForWindows"] = new("Outlook (new)", "Communication", "New Outlook mail app.", "Unused if you use another mail client.", "Mail stays in your account.", RemoveList.Minimal | RemoveList.Privacy),
        ["Microsoft.Windows.DevHome"] = new("Dev Home", "Microsoft apps", "Developer dashboard (retired).", "Discontinued by Microsoft.", "None.", RemoveList.Recommended | RemoveList.Minimal),
        ["Clipchamp.Clipchamp"] = new("Clipchamp", "Media", "Web-based video editor.", "Large preinstalled app.", "None. Reinstallable from the Store.", RemoveList.Recommended | RemoveList.Minimal),
        ["MicrosoftTeams"] = new("Teams (personal)", "Communication", "Teams personal chat.", "Autostarts on sign-in.", "Teams personal chat stops.", RemoveList.Recommended | RemoveList.Minimal | RemoveList.Privacy),
        ["MSTeams"] = new("Microsoft Teams", "Communication", "Microsoft Teams.", "Autostarts on sign-in.", "Needed if you use Teams for work/school.", RemoveList.Minimal),
        ["Microsoft.YourPhone"] = new("Phone Link", "Communication", "Connects an Android/iPhone.", "Runs in background if unused.", "Phone notifications/messages on PC stop.", RemoveList.Minimal | RemoveList.Privacy),
        ["Microsoft.Copilot"] = new("Copilot", "Microsoft apps", "Microsoft Copilot app.", "Optional AI assistant.", "Copilot key opens nothing until reinstalled.", RemoveList.Minimal | RemoveList.Privacy),
        ["Microsoft.Windows.Ai.Copilot.Provider"] = new("Copilot provider", "Microsoft apps", "Copilot integration.", "Optional AI integration.", "Copilot integration removed.", RemoveList.Minimal | RemoveList.Privacy),
        ["Microsoft.MicrosoftStickyNotes"] = new("Sticky Notes", "Microsoft apps", "Desktop sticky notes.", "Optional.", "Notes stay in your Microsoft account if synced.", RemoveList.Minimal),
        ["Microsoft.WindowsSoundRecorder"] = new("Sound Recorder", "Media", "Audio recorder.", "Optional.", "None.", RemoveList.Minimal),
        ["Microsoft.WindowsAlarms"] = new("Clock", "Microsoft apps", "Alarms, timers, focus sessions.", "Optional.", "Alarms and focus sessions stop.", RemoveList.Minimal),
        ["Microsoft.ZuneMusic"] = new("Media Player", "Media", "Windows Media Player (new).", "Optional if you use another player.", "Default music/video player removed.", RemoveList.None),
        ["Microsoft.GamingApp"] = new("Xbox app", "Gaming", "Xbox PC app / Game Pass.", "Only if you never use Game Pass.", "Game Pass PC games cannot be installed or launched.", RemoveList.None),
        ["Microsoft.XboxGamingOverlay"] = new("Xbox Game Bar", "Gaming", "Win+G overlay.", "Only if you never use it.", "Game Bar widgets and captures stop.", RemoveList.None),
        ["SpotifyAB.SpotifyMusic"] = new("Spotify", "Third-party", "Music streaming (preinstalled promo).", "Preinstalled promotion.", "None.", RemoveList.Recommended | RemoveList.Minimal),
        ["Disney.37853FC22B2CE"] = new("Disney+", "Third-party", "Preinstalled promo app.", "Preinstalled promotion.", "None.", All4),
        ["Facebook.Facebook"] = new("Facebook", "Third-party", "Preinstalled promo app.", "Preinstalled promotion.", "None.", All4),
        ["Facebook.InstagramBeta"] = new("Instagram", "Third-party", "Preinstalled promo app.", "Preinstalled promotion.", "None.", All4),
        ["BytedancePte.Ltd.TikTok"] = new("TikTok", "Third-party", "Preinstalled promo app.", "Preinstalled promotion.", "None.", All4),
        ["king.com.CandyCrushSaga"] = new("Candy Crush Saga", "Games", "Preinstalled promo game.", "Preinstalled promotion.", "None.", All4),
        ["king.com.CandyCrushSodaSaga"] = new("Candy Crush Soda Saga", "Games", "Preinstalled promo game.", "Preinstalled promotion.", "None.", All4),
        ["AmazonVideo.PrimeVideo"] = new("Prime Video", "Third-party", "Preinstalled promo app.", "Preinstalled promotion.", "None.", RemoveList.Recommended | RemoveList.Minimal),
    };

    /// <summary>Never offered for removal: Store, app installer, frameworks, Xbox identity, shell and security.</summary>
    public static readonly string[] ProtectedPrefixes =
    [
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.VCLibs", "Microsoft.UI.Xaml",
        "Microsoft.NET.", "Microsoft.WindowsAppRuntime", "Microsoft.Services.Store", "Microsoft.XboxIdentityProvider", "Microsoft.Xbox.TCUI",
        "Microsoft.XboxGameCallableUI", "Microsoft.SecHealthUI", "Microsoft.Windows.", "MicrosoftWindows.", "Microsoft.AAD.", "Microsoft.AccountsControl",
        "Microsoft.LockApp", "Microsoft.Win32WebViewHost", "Microsoft.WebExperience", "Microsoft.HEIFImageExtension", "Microsoft.VP9VideoExtensions",
        "Microsoft.WebpImageExtension", "Microsoft.WebMediaExtensions", "Microsoft.HEVCVideoExtension", "Microsoft.RawImageExtension",
        "Microsoft.AV1VideoExtension", "Microsoft.MPEG2VideoExtension", "Microsoft.ApplicationCompatibilityEnhancements", "Microsoft.WindowsTerminal",
        "Microsoft.MicrosoftEdge", "Microsoft.Paint", "Microsoft.WindowsNotepad", "Microsoft.WindowsCalculator", "Microsoft.ScreenSketch",
        "Microsoft.Windows.Photos", "Microsoft.SecureAssessmentBrowser", "windows.immersivecontrolpanel", "NVIDIACorp.", "AdvancedMicroDevicesInc",
        "AppUp.Intel", "RealtekSemiconductorCorp", "DolbyLaboratories", "WavesAudio", "Microsoft.CorporationII.QuickAssist",
    ];

    // Some protected prefixes ("Microsoft.Windows.") would also catch known removable entries; explicit knowledge wins.
    public static bool IsProtected(string name) => !Known.ContainsKey(name) && ProtectedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
}
