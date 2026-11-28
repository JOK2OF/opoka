using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Opoka.Core.Backup;
using Opoka.Core.Common;
using Opoka.Core.Tweaks;

namespace Opoka.App.Infrastructure;

public enum ToastKind { Info, Success, Warning, Error }

/// <summary>Small factory for elements built in code (dialog bodies, result lists) so they match the theme.</summary>
public static class Kit
{
    public static TextBlock Text(string text, string style = "Body", double? size = null, Brush? fg = null)
    {
        var t = new TextBlock { Text = text, Style = (Style)Application.Current.FindResource(style) };
        if (size is { } s) t.FontSize = s;
        if (fg != null) t.Foreground = fg;
        return t;
    }

    public static Border Badge(string text, Brush fg, Brush bg) => new()
    {
        Style = (Style)Application.Current.FindResource("Badge"), Background = bg,
        Child = new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("BadgeText"), Foreground = fg },
    };

    public static TextBlock Icon(string glyph, Brush fg, double size = 14) =>
        new() { Text = glyph, Style = (Style)Application.Current.FindResource("Icon"), Foreground = fg, FontSize = size };

    public static StackPanel Stack(params UIElement[] children)
    {
        var s = new StackPanel();
        foreach (var c in children) s.Children.Add(c);
        return s;
    }

    public static ScrollViewer Scroll(UIElement content, double maxHeight = 380) =>
        new() { Content = content, MaxHeight = maxHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 0) };
}

public static class Ui
{
    public static MainWindow Main => (MainWindow)Application.Current.MainWindow;

    public static void Navigate(string page) => Main.Navigate(page);

    public static void Toast(string title, string? message = null, ToastKind kind = ToastKind.Info)
    {
        if (!AppSettings.Current.Notifications && kind is ToastKind.Info or ToastKind.Success) return;
        Application.Current.Dispatcher.Invoke(() => Main.ShowToast(title, message, kind));
    }

    public static Task<bool> ConfirmAsync(string title, object body, string ok = "Confirm", string? cancel = "Cancel", bool danger = false) =>
        Main.ShowDialogAsync(title, body is string s ? Kit.Text(s) : body, ok, cancel, danger);

    public static Task AlertAsync(string title, object body) => ConfirmAsync(title, body, "Close", null);

    public static BusyHandle Busy(string text) => Main.ShowBusy(text);

    public static async Task<bool> RequireAdminAsync(string what)
    {
        if (Elevation.IsAdmin) return true;
        if (await ConfirmAsync("Administrator rights needed", $"{what} requires administrator rights. Restart OPOKA as administrator now? You will see a Windows UAC prompt.", "Restart as admin"))
            Main.RestartAsAdmin();
        return false;
    }
}

public sealed class BusyHandle(Action<string, double?> update, Action close) : IDisposable
{
    public void Report(string text, double? progress = null) => Application.Current.Dispatcher.Invoke(() => update(text, progress));
    public void Dispose() => Application.Current.Dispatcher.Invoke(close);
}

/// <summary>
/// The one way the UI applies tweaks: show exactly what will change → user unticks what they don't want →
/// confirm → engine applies with backups → detailed result. Never opaque, never silent.
/// </summary>
public static class ApplyFlow
{
    public static async Task<BatchResult?> ReviewAndApplyAsync(IEnumerable<Tweak> tweaks, string label)
    {
        var plan = await TweakEngine.PlanAsync(tweaks);
        if (plan.Count == 0) { Ui.Toast("Nothing selected"); return null; }

        var checks = new List<(CheckBox box, PlanItem item)>();
        var list = new StackPanel();
        foreach (var p in plan.OrderBy(p => p.AlreadyApplied).ThenBy(p => p.BlockReason != null))
        {
            var cb = new CheckBox { IsChecked = p.CanApply, IsEnabled = p.CanApply, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
            checks.Add((cb, p));
            var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = Kit.Stack(Kit.Text(p.Tweak.Name, "H3"),
                Kit.Text(p.AlreadyApplied ? "Already applied — will be skipped" : p.BlockReason ?? $"{p.Current}  →  {p.Tweak.TargetStateText}", "MonoText",
                    fg: p.BlockReason != null && !p.AlreadyApplied ? Res.Brush("Warning") : null));
            if (p.Tweak.Restart != RestartNeed.None) info.Children.Add(Kit.Text("Needs " + Res.RestartText(p.Tweak.Restart).ToLower(), "Caption"));
            Grid.SetColumn(info, 1);
            var badge = Kit.Badge(p.Tweak.Risk.ToString().ToUpper(), Res.RiskBrush(p.Tweak.Risk), Res.RiskSoft(p.Tweak.Risk));
            Grid.SetColumn(badge, 2);
            badge.VerticalAlignment = VerticalAlignment.Top;
            g.Children.Add(cb); g.Children.Add(info); g.Children.Add(badge);
            list.Children.Add(g);
        }

        int applicable = plan.Count(p => p.CanApply);
        if (applicable == 0)
        {
            await Ui.AlertAsync(label, Kit.Stack(Kit.Text("Nothing to apply: every selected tweak is already applied, incompatible, or needs administrator rights.", "Body"), Kit.Scroll(list)));
            return null;
        }

        var restorePoint = new CheckBox { Content = "Create a Windows restore point first (optional, admin)", IsEnabled = Elevation.IsAdmin, Margin = new Thickness(0, 10, 0, 0), Foreground = Res.Brush("Text2") };
        var summary = Kit.Text($"{applicable} change(s) ready · {plan.Count(p => p.AlreadyApplied)} already applied · {plan.Count(p => p.BlockReason != null)} unavailable. " +
                               "OPOKA records the original value of everything it changes so you can restore it from Backup & Restore.", "Body");
        var body = Kit.Stack(summary, new Border { Height = 12 }, Kit.Scroll(list), restorePoint);

        if (!await Ui.ConfirmAsync($"Review: {label}", body, "Apply selected")) return null;
        var chosen = checks.Where(c => c.box.IsChecked == true).Select(c => c.item.Tweak).ToList();
        if (chosen.Count == 0) { Ui.Toast("Nothing applied", "All changes were unticked."); return null; }

        BatchResult result;
        using (var busy = Ui.Busy($"Applying {chosen.Count} change(s)…"))
        {
            if (restorePoint.IsChecked == true)
            {
                busy.Report("Creating restore point… (can take a minute)");
                var (ok, msg) = await RestorePoint.CreateAsync();
                Ui.Toast(ok ? "Restore point created" : "Restore point not created", msg, ok ? ToastKind.Success : ToastKind.Warning);
            }
            var progress = new Progress<(int done, int total, string name)>(p => busy.Report($"{p.name}", (double)p.done / Math.Max(1, p.total)));
            try { result = await TweakEngine.Default.ApplyAsync(chosen, label, progress); }
            catch (InvalidOperationException ex) { Ui.Toast("Busy", ex.Message, ToastKind.Warning); return null; }
        }
        await ShowResultAsync(result);
        return result;
    }

    public static async Task ShowResultAsync(BatchResult r)
    {
        var list = new StackPanel();
        foreach (var o in r.Outcomes)
        {
            var (glyph, brush) = o.Result switch
            {
                HistoryResult.Success => ("", Res.Brush("Success")),
                HistoryResult.Skipped => ("", Res.Brush("Text3")),
                _ => ("", Res.Brush("Danger")),
            };
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var ic = Kit.Icon(glyph, brush, 13);
            ic.Margin = new Thickness(0, 2, 10, 0); ic.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(ic, Dock.Left);
            row.Children.Add(ic);
            row.Children.Add(Kit.Stack(Kit.Text(o.Tweak.Name, "H3"), Kit.Text(o.Message, "Caption")));
            list.Children.Add(row);
        }
        var restarts = r.Restarts.ToList();
        var head = Kit.Text($"{r.Succeeded} applied · {r.Failed} failed · {r.Skipped} skipped", "H2");
        var body = Kit.Stack(head, new Border { Height = 10 }, Kit.Scroll(list, 320));
        if (restarts.Count > 0)
            body.Children.Add(Kit.Text("Some changes take effect after: " + string.Join(", ", restarts.Select(Res.RestartText)) + ".", "Body", fg: Res.Brush("Warning")));

        bool explorer = restarts.Contains(RestartNeed.Explorer);
        if (await Ui.ConfirmAsync(r.Failed > 0 ? "Finished with errors" : "Done", body, explorer ? "Restart Explorer now" : "Close", explorer ? "Later" : null) && explorer)
            await Shell.RestartExplorerAsync();
        Ui.Toast(r.Failed > 0 ? "Finished with errors" : "Changes applied", $"{r.Succeeded} applied, {r.Failed} failed", r.Failed > 0 ? ToastKind.Warning : ToastKind.Success);
    }

    public static async Task<bool> UndoAsync(Tweak t)
    {
        var entry = TweakEngine.Default.History.LatestRestorable(t.Id);
        if (entry == null) { await Ui.AlertAsync("Nothing to undo", "OPOKA has no recorded change for this tweak. If it was changed outside OPOKA, use Windows Settings to change it back."); return false; }
        if (!await Ui.ConfirmAsync("Restore original value?", $"{t.Name}\n\nWill restore: {entry.Before}")) return false;
        try
        {
            var r = await TweakEngine.Default.RestoreAsync([entry], $"Undo: {t.Name}");
            var ok = r.Succeeded == 1;
            Ui.Toast(ok ? "Restored" : "Restore failed", ok ? t.Name : r.Outcomes.FirstOrDefault()?.Message, ok ? ToastKind.Success : ToastKind.Error);
            return ok;
        }
        catch (InvalidOperationException ex) { Ui.Toast("Busy", ex.Message, ToastKind.Warning); return false; }
    }
}
