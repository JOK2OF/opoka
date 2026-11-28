using System.Windows;
using System.Windows.Media;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;

namespace Opoka.App;

public partial class App : Application
{
    const string MutexName = @"Global\OPOKA_SingleInstance";
    const string ShowEventName = "OPOKA_ShowWindow";
    Mutex? _mutex;
    EventWaitHandle? _showEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        // One OPOKA at a time: two instances could apply conflicting changes. A second launch just focuses the first.
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first && e.Args.Contains("--elevated-restart")) first = _mutex.WaitOne(TimeSpan.FromSeconds(10));
        if (!first)
        {
            // An instance without a window (frozen, or elevated and stuck) would swallow every launch silently: say so.
            var others = System.Diagnostics.Process.GetProcessesByName("OPOKA").Where(p => p.Id != Environment.ProcessId).ToList();
            if (others.Count > 0 && others.All(p => p.MainWindowHandle == IntPtr.Zero))
                MessageBox.Show("OPOKA is already running in the background but has no window (it may be frozen).\n\n" +
                                "Open Task Manager (Ctrl+Shift+Esc), select OPOKA and click End task, then start OPOKA again.",
                                "OPOKA", MessageBoxButton.OK, MessageBoxImage.Warning);
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() => { while (_showEvent.WaitOne()) Dispatcher.Invoke(() => (MainWindow as MainWindow)?.BringToFront()); }) { IsBackground = true }.Start();

        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("Unhandled UI exception", ex.Exception);
            Ui.Toast("Unexpected error", ex.Exception.Message, ToastKind.Error);
            ex.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log.Error("Unobserved task exception", ex.Exception); ex.SetObserved(); };

        Log.Info($"OPOKA {Version} starting on {WinVersion.Current}, admin={Elevation.IsAdmin}");
        ApplyAccent(AppSettings.Current.Accent);
        base.OnStartup(e);
        var page = e.Args.SkipWhile(a => a != "--page").Skip(1).FirstOrDefault();
        var window = new MainWindow(page ?? AppSettings.Current.StartPage);
        window.Show();
        var shot = e.Args.SkipWhile(a => a != "--screenshot").Skip(1).FirstOrDefault();
        if (shot != null) window.CaptureAndExit(shot);
        // Dev aid for screenshots: opens the review dialog only. Nothing is applied because nobody confirms it.
        if (shot != null && e.Args.Contains("--demo-review"))
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => _ = ApplyFlow.ReviewAndApplyAsync(Opoka.Core.Presets.PresetManager.BuiltIns[2].Tweaks, "OPOKA GAMING"));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }

    public static string Version => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public static readonly Dictionary<string, (string accent, string bright, string deep)> Accents = new()
    {
        ["Violet"] = ("#8B5CF6", "#A78BFA", "#4C1D95"),
        ["Ultraviolet"] = ("#7C3AED", "#9F7AEA", "#3B0764"),
        ["Orchid"] = ("#C026D3", "#E879F9", "#701A75"),
        ["Indigo"] = ("#6366F1", "#818CF8", "#312E81"),
    };

    public static void ApplyAccent(string name)
    {
        var (a, b, d) = Accents.GetValueOrDefault(name, Accents["Violet"]);
        var res = Current.Resources;
        Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        res["Accent"] = new SolidColorBrush(C(a));
        res["AccentBright"] = new SolidColorBrush(C(b));
        res["AccentDeep"] = new SolidColorBrush(C(d));
        res["AccentSoft"] = new SolidColorBrush(C(a)) { Opacity = 0.15 };
        res["AccentFaint"] = new SolidColorBrush(C(a)) { Opacity = 0.07 };
        res["AccentGradient"] = new LinearGradientBrush(C(b), C(d), 45);
    }
}
