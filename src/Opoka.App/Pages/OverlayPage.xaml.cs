using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Opoka.App.Infrastructure;
using Opoka.App.Overlay;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App.Pages;

public partial class OverlayPage : UserControl
{
    static readonly string[] AccentColors = ["#A78BFA", "#8B5CF6", "#E879F9", "#60A5FA", "#34D399", "#FBBF24"];
    static readonly string[] TextColors = ["#FFFFFF", "#E4E4EC", "#C4B5FD", "#A7F3D0"];

    readonly OverlayView _preview = new();
    IDisposable? _sub;
    bool _init;
    OverlayLayout L => AppSettings.Current.Overlay;

    public OverlayPage()
    {
        InitializeComponent();
        PreviewHost.Content = _preview;
        foreach (var mode in Enum.GetValues<OverlayMode>())
        {
            var rb = new RadioButton { Content = mode.ToString(), Style = (Style)FindResource("Chip"), GroupName = "omode", IsChecked = L.Mode == mode };
            rb.Checked += (_, _) => { L.Mode = mode; Changed(); };
            Modes.Children.Add(rb);
        }
        foreach (var m in OverlayView.Metrics)
        {
            var cb = new CheckBox { Content = m.Key, IsChecked = L.Metrics.Contains(m.Key), Margin = new Thickness(0, 0, 16, 8), Foreground = Res.Brush("Text2") };
            cb.Click += (_, _) =>
            {
                L.Metrics.Remove(m.Key);
                if (cb.IsChecked == true) L.Metrics = OverlayView.Metrics.Select(x => x.Key).Where(k => k == m.Key || L.Metrics.Contains(k)).ToList();
                Changed();
            };
            MetricChecks.Children.Add(cb);
        }
        Swatches(AccentSwatches, AccentColors, c => L.AccentColor = c);
        Swatches(TextSwatches, TextColors, c => L.TextColor = c);
        ScaleS.Value = L.Scale; OpacityS.Value = L.Opacity; BgS.Value = L.BackgroundOpacity;
        _init = true;
        SliderLabels();

        Loaded += (_, _) =>
        {
            _sub = HardwareMonitor.Shared.Subscribe(s => Dispatcher.BeginInvoke(() => _preview.Update(s)));
            OverlayController.StateChanged += SyncState;
            HardwareMonitor.Shared.PresentMon.StatusChanged += SyncFps;
            SyncState(); SyncFps();
            Layouts.ItemsSource = AppSettings.Current.SavedLayouts.ToList();
        };
        Unloaded += (_, _) =>
        {
            _sub?.Dispose(); _sub = null;
            OverlayController.StateChanged -= SyncState;
            HardwareMonitor.Shared.PresentMon.StatusChanged -= SyncFps;
        };
    }

    void SyncControls()
    {
        _init = false;
        foreach (RadioButton rb in Modes.Children) rb.IsChecked = (string)rb.Content == L.Mode.ToString();
        foreach (CheckBox cb in MetricChecks.Children) cb.IsChecked = L.Metrics.Contains((string)cb.Content);
        ScaleS.Value = L.Scale; OpacityS.Value = L.Opacity; BgS.Value = L.BackgroundOpacity;
        SliderLabels();
        _init = true;
    }

    void Swatches(Panel host, string[] colors, Action<string> set)
    {
        foreach (var c in colors)
        {
            var b = new Button
            {
                Width = 26, Height = 26, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(0), ToolTip = c,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)), BorderBrush = Res.Brush("Stroke2"),
            };
            b.Click += (_, _) => { set(c); Changed(); };
            host.Children.Add(b);
        }
    }

    void Changed()
    {
        if (!_init) return;
        AppSettings.Current.Save();
        _preview.Apply(L);
        OverlayController.ApplyLayout();
    }

    void SliderLabels() { ScaleT.Text = $"{ScaleS.Value:0.0}×"; OpacityT.Text = $"{OpacityS.Value * 100:0}%"; BgT.Text = $"{BgS.Value * 100:0}%"; }

    void Slider_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_init) return;
        L.Scale = ScaleS.Value; L.Opacity = OpacityS.Value; L.BackgroundOpacity = BgS.Value;
        SliderLabels();
        Changed();
    }

    void SyncState()
    {
        Enabled.IsChecked = OverlayController.IsVisible;
        MoveBtn.IsEnabled = OverlayController.IsVisible;
        MoveBtn.Content = OverlayController.IsEditing ? "Done moving" : "Move overlay";
        HotkeyText.Text = $"Hotkey {AppSettings.Current.OverlayHotkey}";
    }

    void SyncFps() => Dispatcher.BeginInvoke(() =>
    {
        var pm = HardwareMonitor.Shared.PresentMon;
        FpsStatus.Text = pm.StatusText;
        FpsDot.Fill = Res.Brush(pm.Status switch { FpsSourceStatus.Running => "Success", FpsSourceStatus.Starting => "AccentBright", FpsSourceStatus.Stopped => "Text3", _ => "Warning" });
    });

    void Enabled_Click(object s, RoutedEventArgs e) { if (Enabled.IsChecked == true) OverlayController.Show(); else OverlayController.Hide(); }
    void Move_Click(object s, RoutedEventArgs e) => OverlayController.SetEditMode(!OverlayController.IsEditing);

    async void StartFps_Click(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AppSettings.Current.PresentMonPath)) { Ui.Navigate("Settings"); Ui.Toast("Set the PresentMon path", "Settings › Overlay & FPS"); return; }
        if (!await Ui.RequireAdminAsync("Capturing FPS with PresentMon")) return;
        HardwareMonitor.Shared.PresentMon.Start();
    }

    void StopFps_Click(object s, RoutedEventArgs e) => HardwareMonitor.Shared.PresentMon.Stop();
    void Settings_Click(object s, RoutedEventArgs e) => Ui.Navigate("Settings");

    void LoadLayout_Click(object s, RoutedEventArgs e)
    {
        if (Layouts.SelectedItem is not OverlayLayout l) return;
        var keep = (L.X, L.Y);
        AppSettings.Current.Overlay = l.Clone();
        (L.X, L.Y) = keep;
        Changed();
        SyncControls();
        Ui.Toast("Layout loaded", l.Name, ToastKind.Success);
    }

    async void SaveLayout_Click(object s, RoutedEventArgs e)
    {
        var box = new TextBox { Text = $"Layout {AppSettings.Current.SavedLayouts.Count + 1}", MaxLength = 40, MinWidth = 320 };
        if (!await Ui.ConfirmAsync("Save overlay layout", Kit.Stack(Kit.Text("Name", "Caption"), box), "Save") || box.Text.Trim().Length == 0) return;
        AppSettings.Current.SavedLayouts.RemoveAll(x => x.Name == box.Text.Trim());
        AppSettings.Current.SavedLayouts.Add(L.Clone(box.Text.Trim()));
        AppSettings.Current.Save();
        Layouts.ItemsSource = AppSettings.Current.SavedLayouts.ToList();
    }

    void DeleteLayout_Click(object s, RoutedEventArgs e)
    {
        if (Layouts.SelectedItem is not OverlayLayout l) return;
        AppSettings.Current.SavedLayouts.Remove(l);
        AppSettings.Current.Save();
        Layouts.ItemsSource = AppSettings.Current.SavedLayouts.ToList();
    }
}
