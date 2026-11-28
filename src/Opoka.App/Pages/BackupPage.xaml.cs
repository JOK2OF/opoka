using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Opoka.App.Infrastructure;
using Opoka.Core.Backup;
using Opoka.Core.Common;
using Opoka.Core.Tweaks;

namespace Opoka.App.Pages;

public partial class BackupPage : UserControl
{
    public sealed record EntryVm(HistoryEntry E)
    {
        public string Time => E.Timestamp.ToString("dd/MM HH:mm:ss");
        public string ActionText => E.Action == HistoryAction.Apply ? "APPLY" : "RESTORE";
        public string Sub => $"{E.Category} · {E.BatchLabel} · {E.WindowsVersion}";
        string Key => E.RestoredAt != null ? "Text3" : E.Result switch { HistoryResult.Success => "Success", HistoryResult.Skipped => "Text2", _ => "Danger" };
        public string ResultText => E.RestoredAt != null ? "RESTORED" : E.Result.ToString().ToUpperInvariant();
        public Brush ResultBrush => Res.Brush(Key);
        public Brush ResultSoft => Res.Brush(Key switch { "Success" => "SuccessSoft", "Danger" => "DangerSoft", _ => "Surface3" });
        public Visibility ErrorVisibility => string.IsNullOrEmpty(E.Error) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility RestoreVisibility => E.CanRestore ? Visibility.Visible : Visibility.Collapsed;
    }

    readonly HistoryStore _history = TweakEngine.Default.History;
    string _filter = "all";

    public BackupPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { _history.Changed += OnChanged; Bind(); };
        Unloaded += (_, _) => _history.Changed -= OnChanged;
    }

    void OnChanged() => Dispatcher.BeginInvoke(Bind);

    void Bind()
    {
        var all = _history.All;
        var q = Search.Text.Trim();
        var list = all.Where(e => _filter switch
        {
            "active" => e.CanRestore,
            "restored" => e.RestoredAt != null,
            "errors" => e.Result is HistoryResult.Failed or HistoryResult.RolledBack,
            _ => true,
        } && (q.Length == 0 || e.TweakName.Contains(q, StringComparison.OrdinalIgnoreCase) || e.BatchLabel.Contains(q, StringComparison.OrdinalIgnoreCase))).Select(e => new EntryVm(e)).ToList();
        List.ItemsSource = list;
        Empty.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        Stats.Children.Clear();
        void Stat(int v, string l, string b) { var sp = Kit.Stack(Kit.Text(v.ToString(), "Metric", 24, Res.Brush(b)), Kit.Text(l, "Caption")); sp.Margin = new Thickness(0, 0, 28, 0); Stats.Children.Add(sp); }
        Stat(all.Count(e => e.CanRestore), "active changes", "AccentBright");
        Stat(all.Count(e => e.RestoredAt != null), "restored", "Text1");
        Stat(all.Count(e => e.Result is HistoryResult.Failed or HistoryResult.RolledBack), "errors", "Warning");
    }

    void Filter_Changed(object s, TextChangedEventArgs e) => Bind();
    void Chip_Checked(object s, RoutedEventArgs e) { _filter = (string)((FrameworkElement)s).Tag; if (IsLoaded) Bind(); }

    async Task Restore(IEnumerable<HistoryEntry> entries, string label)
    {
        var list = entries.Where(e => e.CanRestore).ToList();
        if (list.Count == 0) return;
        var body = Kit.Stack(list.Select(e => (UIElement)Kit.Text($"• {e.TweakName}:  back to {e.Before}", "Body")).ToArray());
        if (!await Ui.ConfirmAsync($"Restore {list.Count} change(s)?", Kit.Scroll(body), "Restore")) return;
        try { await ApplyFlow.ShowResultAsync(await TweakEngine.Default.RestoreAsync(list, label)); }
        catch (InvalidOperationException ex) { Ui.Toast("Busy", ex.Message, ToastKind.Warning); }
    }

    async void Restore_Click(object s, RoutedEventArgs e) { var vm = (EntryVm)((FrameworkElement)s).DataContext; await Restore([vm.E], $"Restore: {vm.E.TweakName}"); }

    async void RestoreBatch_Click(object s, RoutedEventArgs e)
    {
        var vm = (EntryVm)((FrameworkElement)s).DataContext;
        await Restore(_history.All.Where(x => x.BatchId == vm.E.BatchId), $"Restore batch: {vm.E.BatchLabel}");
    }

    async void RestoreAll_Click(object s, RoutedEventArgs e) => await Restore(_history.All, "Restore all OPOKA changes");

    async void RestorePoint_Click(object s, RoutedEventArgs e)
    {
        if (!await Ui.RequireAdminAsync("Creating a Windows restore point")) return;
        (bool ok, string msg) r;
        using (Ui.Busy("Creating restore point…")) r = await RestorePoint.CreateAsync();
        Ui.Toast(r.ok ? "Restore point created" : "Restore point not created", r.msg, r.ok ? ToastKind.Success : ToastKind.Warning);
    }

    void Export_Click(object s, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"opoka-history-{DateTime.Now:yyyyMMdd}.csv" };
        if (dlg.ShowDialog() != true) return;
        System.IO.File.WriteAllText(dlg.FileName, _history.ExportCsv());
        Ui.Toast("History exported", dlg.FileName, ToastKind.Success);
    }

    void Logs_Click(object s, RoutedEventArgs e) => Shell.Open(AppPaths.Logs);
}
