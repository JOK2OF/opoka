using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App.Pages;

public partial class SettingsPage : UserControl
{
    static AppSettings S => AppSettings.Current;
    bool _init;

    public SettingsPage()
    {
        InitializeComponent();
        foreach (var p in new[] { "Dashboard", "Scan", "Optimizer", "Presets", "Tweaks", "Hardware", "Overlay", "Benchmark" }) StartPage.Items.Add(p);
        StartPage.SelectedItem = S.StartPage;
        Notifications.IsChecked = S.Notifications;
        Animations.IsChecked = S.Animations;
        AnimHint.Text = SystemParameters.ClientAreaAnimation ? "Page transitions, toasts and gauges" : "Windows 'Animation effects' is off, so OPOKA keeps animations off too";
        Refresh.SelectedItem = Refresh.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == S.RefreshIntervalMs.ToString()) ?? Refresh.Items[1];
        Hotkey.Text = S.OverlayHotkey;
        PmPath.Text = S.PresentMonPath ?? "";
        DataPath.Text = AppPaths.Root;

        foreach (var (name, (accent, _, _)) in App.Accents)
        {
            var b = new Button
            {
                Padding = new Thickness(10, 6, 12, 6), Margin = new Thickness(0, 0, 8, 8),
                BorderBrush = name == S.Accent ? Res.Brush("AccentBright") : Res.Brush("Stroke2"),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent)) }, Kit.Text("  " + name, "Body") } },
            };
            b.Click += (_, _) => { S.Accent = name; S.Save(); App.ApplyAccent(name); foreach (Button x in Accents.Children) x.BorderBrush = Res.Brush(x == b ? "AccentBright" : "Stroke2"); };
            Accents.Children.Add(b);
        }

        var si = SystemInfo.Current;
        About.Text = $"OPOKA {App.Version} — Windows Performance & Customization Suite\n" +
                     $".NET {Environment.Version} · {si.Os} · {(Elevation.IsAdmin ? "administrator" : "standard user")}\n\n" +
                     "Every change is documented, reversible where Windows allows it, and journaled with its original value. " +
                     "OPOKA never disables Windows Defender, the firewall, UAC or security updates, and installs no kernel driver.";
        _init = true;
    }

    void StartPage_Changed(object s, SelectionChangedEventArgs e) { if (!_init) return; S.StartPage = (string)StartPage.SelectedItem; S.Save(); }

    void Toggle_Click(object s, RoutedEventArgs e)
    {
        S.Notifications = Notifications.IsChecked == true;
        S.Animations = Animations.IsChecked == true;
        S.Save();
    }

    void Refresh_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!_init) return;
        S.RefreshIntervalMs = int.Parse((string)((ComboBoxItem)Refresh.SelectedItem).Tag);
        S.Save();
    }

    void Hotkey_Click(object s, RoutedEventArgs e)
    {
        var text = Hotkey.Text.Trim();
        if (!MainWindow.TryParseHotkey(text, out _, out _)) { Ui.Toast("Invalid hotkey", "Use at least one modifier and one key, e.g. Ctrl+Shift+O.", ToastKind.Warning); return; }
        var old = S.OverlayHotkey;
        S.OverlayHotkey = text;
        if (Ui.Main.RegisterOverlayHotkey()) { S.Save(); Ui.Toast("Hotkey set", text, ToastKind.Success); }
        else { S.OverlayHotkey = old; Ui.Main.RegisterOverlayHotkey(); Ui.Toast("Hotkey unavailable", $"{text} is already used by another application.", ToastKind.Warning); }
    }

    void Browse_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "PresentMon (*.exe)|*.exe", Title = "Select the PresentMon console executable" };
        if (dlg.ShowDialog() != true) return;
        S.PresentMonPath = dlg.FileName;
        S.Save();
        PmPath.Text = dlg.FileName;
        Ui.Toast("PresentMon set", "Start FPS capture from the Gaming Overlay page.", ToastKind.Success);
    }

    void PmLink_Click(object s, RoutedEventArgs e) => Shell.Open("https://github.com/GameTechDev/PresentMon/releases");
    void Data_Click(object s, RoutedEventArgs e) => Shell.Open(AppPaths.Root);
    void Log_Click(object s, RoutedEventArgs e) => Shell.Open(Log.CurrentFile);
}
