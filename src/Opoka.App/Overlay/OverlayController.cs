using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Opoka.App.Infrastructure;
using Opoka.Core.Benchmark;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App.Overlay;

/// <summary>
/// Separate, click-through, always-on-top window. It draws over borderless/windowed games; like every
/// non-injecting overlay it cannot draw over exclusive-fullscreen games. Nothing is injected into game processes.
/// </summary>
public sealed class OverlayWindow : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x80000;

    public OverlayView View { get; } = new();
    readonly DispatcherTimer _topmost = new() { Interval = TimeSpan.FromSeconds(2) };
    IntPtr _hwnd;
    bool _edit;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "OPOKA Overlay";
        Content = View;
        Left = AppSettings.Current.Overlay.X;
        Top = AppSettings.Current.Overlay.Y;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetClickThrough(true);
        };
        _topmost.Tick += (_, _) => SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // HWND_TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
        _topmost.Start();
        MouseLeftButtonDown += (_, e) => { if (_edit && e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        LocationChanged += (_, _) => { if (!_edit) return; AppSettings.Current.Overlay.X = Left; AppSettings.Current.Overlay.Y = Top; };
        Closed += (_, _) => _topmost.Stop();
    }

    void SetClickThrough(bool on)
    {
        var ex = GetWindowLong(_hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED;
        SetWindowLong(_hwnd, GWL_EXSTYLE, on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT);
    }

    /// <summary>Edit mode: the overlay becomes draggable (and stops being click-through).</summary>
    public void SetEditMode(bool on)
    {
        _edit = on;
        SetClickThrough(!on);
        View.BorderBrush = on ? (Brush)Application.Current.FindResource("AccentBright") : View.BorderBrush;
        View.BorderThickness = new Thickness(on ? 2 : 1);
        Cursor = on ? Cursors.SizeAll : null;
        if (!on) { AppSettings.Current.Save(); View.Apply(AppSettings.Current.Overlay); }
    }
}

public static class OverlayController
{
    static OverlayWindow? _win;
    static IDisposable? _sub;
    public static bool IsVisible => _win != null;
    public static bool IsEditing { get; private set; }
    public static event Action? StateChanged;

    static bool WantsFps => AppSettings.Current.Overlay.Metrics.Any(m => m is "FPS" or "Frametime") || AppSettings.Current.Overlay.Mode == OverlayMode.Benchmark;

    public static void Show()
    {
        if (_win != null) return;
        _win = new OverlayWindow();
        _win.Show();
        _sub = HardwareMonitor.Shared.Subscribe(s => _win?.Dispatcher.BeginInvoke(() => _win?.View.Update(s)));
        if (WantsFps) HardwareMonitor.Shared.PresentMon.Start();
        Log.Info("Overlay shown");
        StateChanged?.Invoke();
    }

    public static void Hide()
    {
        if (_win == null) return;
        if (IsEditing) SetEditMode(false);
        _sub?.Dispose(); _sub = null;
        _win.Close(); _win = null;
        if (!BenchmarkRecorder.Shared.IsRecording) HardwareMonitor.Shared.PresentMon.Stop();
        StateChanged?.Invoke();
    }

    public static void Toggle() { if (IsVisible) Hide(); else Show(); }

    public static void Close() => Hide();

    public static void ApplyLayout()
    {
        _win?.View.Apply(AppSettings.Current.Overlay);
        if (_win != null) { _win.Left = AppSettings.Current.Overlay.X; _win.Top = AppSettings.Current.Overlay.Y; }
        if (_win != null && WantsFps) HardwareMonitor.Shared.PresentMon.Start();
    }

    public static void SetEditMode(bool on)
    {
        if (_win == null) return;
        IsEditing = on;
        _win.SetEditMode(on);
        if (on) Ui.Toast("Move the overlay", "Drag it anywhere, then click 'Done moving'.");
        StateChanged?.Invoke();
    }
}
