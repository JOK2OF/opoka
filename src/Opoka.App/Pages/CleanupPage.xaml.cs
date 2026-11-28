using System.Windows;
using System.Windows.Controls;
using Opoka.App.Infrastructure;
using Opoka.Core.Cleanup;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;

namespace Opoka.App.Pages;

public partial class CleanupPage : UserControl
{
    public sealed class TargetVm(CleanupTarget t) : Observable
    {
        public CleanupTarget T { get; } = t;
        public string Name => T.Name;
        public string Description => T.Description;
        public string Paths => T.IsRecycleBin ? "All drives" : string.Join("  ·  ", T.Paths) + (T.Pattern != "*" ? $"  ({T.Pattern})" : "");
        public bool Available => !T.RequiresAdmin || Elevation.IsAdmin;
        public Visibility AdminVisibility => T.RequiresAdmin ? Visibility.Visible : Visibility.Collapsed;
        bool _sel = t.DefaultSelected && (!t.RequiresAdmin || Elevation.IsAdmin);
        public bool Selected { get => _sel; set => Set(ref _sel, value); }
        public string SizeText => T.Scanned ? Format.Bytes(T.Bytes) : Available ? "—" : "admin only";
        public string FilesText => T.Scanned ? $"{T.Files:N0} items" : "";
        public void Changed() { Raise(nameof(SizeText)); Raise(nameof(FilesText)); }
    }

    readonly List<TargetVm> _targets = CleanupManager.Targets().Select(t => new TargetVm(t)).ToList();

    public CleanupPage()
    {
        InitializeComponent();
        List.ItemsSource = _targets;
        Loaded += (_, _) => BindDrives();
    }

    void BindDrives() => Drives.ItemsSource = SystemInfo.Drives().Select(d => new { Title = $"{d.Name} {d.Label}".Trim(), Percent = d.UsedPercent, Text = $"{Format.Bytes(d.Free)} free of {Format.Bytes(d.Total)}" }).ToList();

    void UpdateTotal()
    {
        var sel = _targets.Where(t => t.Selected && t.T.Scanned).ToList();
        Total.Text = Format.Bytes(sel.Sum(t => t.T.Bytes));
        TotalSub.Text = $"{sel.Sum(t => t.T.Files):N0} items in {sel.Count} location(s) · estimate, in-use files will be skipped";
        CleanBtn.IsEnabled = sel.Count > 0 && sel.Sum(t => t.T.Bytes) > 0;
    }

    void SelectAll_Click(object s, RoutedEventArgs e) { foreach (var t in _targets.Where(t => t.Available)) t.Selected = true; if (_targets.Any(t => t.T.Scanned)) UpdateTotal(); }
    void Sel_Changed(object s, RoutedEventArgs e) { if (_targets.Any(t => t.T.Scanned)) UpdateTotal(); }

    async void Scan_Click(object s, RoutedEventArgs e)
    {
        ScanBtn.IsEnabled = false; Bar.Visibility = Visibility.Visible;
        foreach (var t in _targets.Where(t => t.Available)) { await CleanupManager.ScanAsync(t.T); t.Changed(); }
        Bar.Visibility = Visibility.Hidden; ScanBtn.IsEnabled = true; ScanBtn.Content = "Rescan";
        UpdateTotal();
    }

    async void Clean_Click(object s, RoutedEventArgs e)
    {
        var sel = _targets.Where(t => t.Selected && t.T.Scanned && t.T.Bytes > 0).ToList();
        var list = Kit.Stack(sel.Select(t => (UIElement)Kit.Text($"• {t.Name} — {Format.Bytes(t.T.Bytes)} ({t.T.Files:N0} items)", "Body")).ToArray());
        var warn = sel.Any(t => t.T.IsRecycleBin) ? "The Recycle Bin is emptied permanently. " : "";
        if (!await Ui.ConfirmAsync("Delete these files?", Kit.Stack(list, Kit.Text($"\n{warn}Deleted files do not go to the Recycle Bin.", "Caption")), $"Delete {Format.Bytes(sel.Sum(t => t.T.Bytes))}", danger: true)) return;

        var results = new List<CleanResult>();
        using (var busy = Ui.Busy("Cleaning…"))
            for (int i = 0; i < sel.Count; i++) { busy.Report(sel[i].Name, (double)i / sel.Count); results.Add(await CleanupManager.CleanAsync(sel[i].T)); }

        var freed = results.Sum(r => r.FreedBytes);
        await Ui.AlertAsync($"Freed {Format.Bytes(freed)}", Kit.Stack(results.Select(r => (UIElement)Kit.Text($"{r.Target}: {Format.Bytes(r.FreedBytes)} freed, {r.Deleted} deleted, {r.Skipped} skipped (in use or protected)", "Body")).ToArray()));
        foreach (var t in _targets.Where(t => t.Available)) { await CleanupManager.ScanAsync(t.T); t.Changed(); }
        UpdateTotal();
        BindDrives();
    }
}
