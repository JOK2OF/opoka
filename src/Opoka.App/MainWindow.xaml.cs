using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Opoka.App.Controls;
using Opoka.App.Infrastructure;
using Opoka.App.Overlay;
using Opoka.App.Pages;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App;

public partial class MainWindow : Window
{
    sealed record PageDef(string Key, string Title, string Glyph, string Group, string Subtitle, Func<UserControl> Create);

    static readonly PageDef[] Pages =
    [
        new("Dashboard", "Dashboard", "", "OVERVIEW", "Live state of your PC", () => new DashboardPage()),
        new("Scan", "PC Scan", "", "OVERVIEW", "Analyse configuration, apps, startup and storage", () => new ScanPage()),
        new("Optimizer", "Optimizer", "", "OPTIMIZE", "Categories, power plans, services and network", () => new OptimizerPage()),
        new("Presets", "Presets", "", "OPTIMIZE", "Prepared configurations you can inspect, edit and apply", () => new PresetsPage()),
        new("Tweaks", "Tweak Library", "", "OPTIMIZE", "Every individual change OPOKA can make", () => new TweaksPage()),
        new("Customization", "Customization", "", "OPTIMIZE", "Appearance, taskbar and File Explorer", () => new TweaksPage(customization: true)),
        new("Remove", "Remove", "", "SYSTEM", "Uninstall optional apps with official Windows methods", () => new RemovePage()),
        new("Startup", "Startup", "", "SYSTEM", "Programs launched at sign-in — disable reversibly", () => new StartupPage()),
        new("Processes", "Processes", "", "SYSTEM", "What is running right now", () => new ProcessesPage()),
        new("Cleanup", "Cleanup", "", "SYSTEM", "Reclaim space from temporary and cache files", () => new CleanupPage()),
        new("Hardware", "Hardware", "", "PERFORMANCE", "Real-time sensors and utilisation", () => new HardwarePage()),
        new("Overlay", "Gaming Overlay", "", "PERFORMANCE", "In-game metrics on top of your games", () => new OverlayPage()),
        new("Benchmark", "Benchmark", "", "PERFORMANCE", "Record sessions and compare before / after", () => new BenchmarkPage()),
        new("Backup", "Backup & Restore", "", "MANAGE", "Every change OPOKA made, and how to undo it", () => new BackupPage()),
        new("Settings", "Settings", "", "MANAGE", "Preferences, overlay hotkey and about", () => new SettingsPage()),
    ];

    readonly Dictionary<string, UserControl> _cache = [];
    readonly Dictionary<string, RadioButton> _nav = [];
    IDisposable? _chipSub;
    readonly TextBlock _cpuChip, _gpuChip, _ramChip;
    readonly string _startPage;

    public MainWindow(string startPage)
    {
        InitializeComponent();
        _startPage = Pages.Any(p => p.Key == startPage) ? startPage : "Dashboard";
        VersionText.Text = $"v{App.Version} · local only, no telemetry";
        BuildNav();
        _cpuChip = AddChip("CPU"); _gpuChip = AddChip("GPU"); _ramChip = AddChip("RAM");
        UpdateAdminState();

        Loaded += (_, _) => { Navigate(_startPage); SubscribeChips(); RegisterOverlayHotkey(); };
        StateChanged += (_, _) =>
        {
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); // WindowChrome overhang when maximised
            MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
            if (WindowState == WindowState.Minimized) { _chipSub?.Dispose(); _chipSub = null; } else SubscribeChips();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && DialogLayer.Visibility == Visibility.Visible && DialogCancel.Visibility == Visibility.Visible) DialogCancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
        Closing += (_, _) => { OverlayController.Close(); HardwareMonitor.Shared.PresentMon.Stop(); };
    }

    void BuildNav()
    {
        string? group = null;
        foreach (var p in Pages)
        {
            if (p.Group != group)
            {
                group = p.Group;
                Nav.Children.Add(new TextBlock { Text = group, Style = (Style)FindResource("Overline"), Margin = new Thickness(14, Nav.Children.Count == 0 ? 2 : 14, 0, 5) });
            }
            var rb = new RadioButton { Content = p.Title, Tag = p.Glyph, Style = (Style)FindResource("NavItem"), GroupName = "nav" };
            rb.Checked += (_, _) => Show(p);
            _nav[p.Key] = rb;
            Nav.Children.Add(rb);
        }
    }

    TextBlock AddChip(string label)
    {
        var value = new TextBlock { Text = "—", FontFamily = (FontFamily)FindResource("Mono"), FontSize = 11.5, Foreground = (Brush)FindResource("Text1"), MinWidth = 32 };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Overline"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        sp.Children.Add(value);
        Chips.Children.Add(new Border
        {
            Child = sp, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(6, 0, 0, 0), CornerRadius = new CornerRadius(14),
            Background = (Brush)FindResource("Surface2"), BorderBrush = (Brush)FindResource("Stroke"), BorderThickness = new Thickness(1),
        });
        return value;
    }

    void SubscribeChips()
    {
        _chipSub ??= HardwareMonitor.Shared.Subscribe(s => Dispatcher.BeginInvoke(() =>
        {
            _cpuChip.Text = $"{s.CpuPercent:0}%";
            _gpuChip.Text = s.GpuPercent is { } g ? $"{g:0}%" : "N/A";
            _ramChip.Text = $"{s.RamPercent:0}%";
        }));
    }

    void UpdateAdminState()
    {
        if (!Elevation.IsAdmin) return;
        AdminDot.Fill = (Brush)FindResource("Success");
        AdminText.Text = "Administrator";
        AdminHint.Text = "All tweaks available.";
        AdminButton.Visibility = Visibility.Collapsed;
    }

    public void Navigate(string key)
    {
        if (_nav.TryGetValue(key, out var rb)) { if (rb.IsChecked == true) Show(Pages.First(p => p.Key == key)); else rb.IsChecked = true; }
    }

    void Show(PageDef p)
    {
        if (!_cache.TryGetValue(p.Key, out var page)) _cache[p.Key] = page = p.Create();
        PageTitle.Text = p.Title;
        PageSubtitle.Text = p.Subtitle;
        Host.Content = page;
        if (!Motion.Enabled) return;
        Host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        HostShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>Dev/docs aid: --screenshot file.png renders this window to PNG after live data arrives, then exits.</summary>
    public async void CaptureAndExit(string file, int delayMs = 7000)
    {
        await Task.Delay(delayMs);
        var dpi = VisualTreeHelper.GetDpi(this);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(ActualWidth * dpi.DpiScaleX), (int)(ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(this);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var fs = System.IO.File.Create(file)) enc.Save(fs);
        Application.Current.Shutdown();
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void RestartAsAdmin()
    {
        if (Elevation.RestartElevated("--elevated-restart --page " + (Pages.FirstOrDefault(p => _nav[p.Key].IsChecked == true)?.Key ?? "Dashboard")))
            Application.Current.Shutdown();
        else ShowToast("Elevation cancelled", "OPOKA keeps running as a standard user.", ToastKind.Warning);
    }

    void RestartAdmin_Click(object s, RoutedEventArgs e) => RestartAsAdmin();
    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();

    // ───────────── Toasts ─────────────
    public void ShowToast(string title, string? message, ToastKind kind)
    {
        var (glyph, brush) = kind switch
        {
            ToastKind.Success => ("", "Success"), ToastKind.Warning => ("", "Warning"), ToastKind.Error => ("", "Danger"), _ => ("", "AccentBright"),
        };
        var icon = Kit.Icon(glyph, (Brush)FindResource(brush), 15);
        icon.Margin = new Thickness(0, 1, 12, 0); icon.VerticalAlignment = VerticalAlignment.Top;
        var text = Kit.Stack(Kit.Text(title, "H3"));
        if (!string.IsNullOrWhiteSpace(message)) text.Children.Add(Kit.Text(message, "Body", 12));
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon); dock.Children.Add(text);
        var card = new Border
        {
            Child = dock, Padding = new Thickness(16, 13, 16, 13), Margin = new Thickness(0, 8, 0, 0), CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("SurfaceSolid"), BorderBrush = (Brush)FindResource("Stroke2"), BorderThickness = new Thickness(1, 1, 1, 1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.5 },
            RenderTransform = new TranslateTransform(Motion.Enabled ? 40 : 0, 0),
        };
        card.MouseLeftButtonUp += (_, _) => Toasts.Children.Remove(card);
        Toasts.Children.Add(card);
        while (Toasts.Children.Count > 4) Toasts.Children.RemoveAt(0);
        if (Motion.Enabled)
        {
            card.RenderTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase() });
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(kind == ToastKind.Error ? 8 : 4.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!Motion.Enabled) { Toasts.Children.Remove(card); return; }
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) => Toasts.Children.Remove(card);
            card.BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }

    // ───────────── Dialogs ─────────────
    readonly SemaphoreSlim _dialogGate = new(1, 1);

    public async Task<bool> ShowDialogAsync(string title, object body, string ok, string? cancel, bool danger)
    {
        await _dialogGate.WaitAsync();
        try
        {
            var tcs = new TaskCompletionSource<bool>();
            DialogTitle.Text = title;
            DialogBody.Content = body;
            DialogOk.Content = ok;
            DialogOk.Style = (Style)FindResource(danger ? "DangerButton" : "PrimaryButton");
            DialogCancel.Content = cancel;
            DialogCancel.Visibility = cancel == null ? Visibility.Collapsed : Visibility.Visible;
            RoutedEventHandler okH = (_, _) => tcs.TrySetResult(true), noH = (_, _) => tcs.TrySetResult(false);
            DialogOk.Click += okH; DialogCancel.Click += noH;
            DialogLayer.Visibility = Visibility.Visible;
            if (Motion.Enabled)
            {
                var ease = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut };
                DialogScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                DialogScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                DialogLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            }
            DialogOk.Focus();
            var result = await tcs.Task;
            DialogOk.Click -= okH; DialogCancel.Click -= noH;
            DialogLayer.Visibility = Visibility.Collapsed;
            DialogBody.Content = null;
            return result;
        }
        finally { _dialogGate.Release(); }
    }

    public BusyHandle ShowBusy(string text)
    {
        BusyTitle.Text = text;
        BusyText.Text = "Please wait…";
        BusyBar.IsIndeterminate = true;
        BusyLayer.Visibility = Visibility.Visible;
        return new BusyHandle((t, p) =>
        {
            BusyText.Text = t;
            if (p is { } v) { BusyBar.IsIndeterminate = false; BusyBar.Maximum = 1; BusyBar.Value = v; }
        }, () => BusyLayer.Visibility = Visibility.Collapsed);
    }

    // ───────────── Global overlay hotkey ─────────────
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    const int HotkeyId = 0x0F0A;
    HwndSource? _hwnd;

    public static bool TryParseHotkey(string text, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= 0x2; break;
                case "alt": mods |= 0x1; break;
                case "shift": mods |= 0x4; break;
                case "win": mods |= 0x8; break;
                default:
                    if (!Enum.TryParse<Key>(part, true, out var key)) return false;
                    vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                    break;
            }
        }
        return vk != 0 && mods != 0;
    }

    public bool RegisterOverlayHotkey()
    {
        _hwnd ??= HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (_hwnd == null) return false;
        _hwnd.RemoveHook(HotkeyHook);
        UnregisterHotKey(_hwnd.Handle, HotkeyId);
        if (!TryParseHotkey(AppSettings.Current.OverlayHotkey, out var mods, out var vk)) return false;
        _hwnd.AddHook(HotkeyHook);
        var ok = RegisterHotKey(_hwnd.Handle, HotkeyId, mods | 0x4000 /* MOD_NOREPEAT */, vk);
        if (!ok) Log.Warn($"Hotkey {AppSettings.Current.OverlayHotkey} is already used by another application");
        return ok;
    }

    IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam.ToInt32() == HotkeyId) { OverlayController.Toggle(); handled = true; }
        return IntPtr.Zero;
    }
}
