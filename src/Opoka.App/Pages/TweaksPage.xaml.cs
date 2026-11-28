using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Tweaks;

namespace Opoka.App.Pages;

public partial class TweaksPage : UserControl
{
    /// <summary>Set by other pages (Optimizer) before navigating, to open the library on one category.</summary>
    public static string? PendingCategory { get; set; }

    readonly List<TweakRow> _rows;
    readonly ICollectionView _view;
    readonly bool _customization;
    string _category = "All";

    public TweaksPage() : this(false) { }

    public TweaksPage(bool customization)
    {
        InitializeComponent();
        _customization = customization;
        var cats = customization ? [TweakCategory.Visual, TweakCategory.Windows] : Enum.GetValues<TweakCategory>();
        _rows = TweakCatalog.All.Where(t => cats.Contains(t.Category)).Select(t => new TweakRow(t)).ToList();
        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = o => Matches((TweakRow)o);
        List.ItemsSource = _view;
        ExplorerButton.Visibility = customization ? Visibility.Visible : Visibility.Collapsed;

        foreach (var c in new[] { "All" }.Concat(cats.Select(c => c.ToString())))
        {
            var rb = new RadioButton { Content = c, Style = (Style)FindResource("Chip"), GroupName = "cat" + GetHashCode(), IsChecked = c == "All", Tag = c };
            rb.Checked += (_, _) => { _category = c; _view.Refresh(); UpdateSummary(); };
            Chips.Children.Add(rb);
        }
        Loaded += async (_, _) =>
        {
            if (!_customization && PendingCategory is { } pc)
            {
                PendingCategory = null;
                foreach (RadioButton rb in Chips.Children) if ((string)rb.Tag == pc) rb.IsChecked = true;
            }
            await RefreshAsync();
        };
    }

    bool Matches(TweakRow r)
    {
        if (_category != "All" && r.Category != _category) return false;
        var q = Search.Text.Trim();
        return q.Length == 0 || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Description.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Tweak.Id.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    async Task RefreshAsync()
    {
        await TweakRow.RefreshAllAsync(_rows);
        UpdateSummary();
    }

    void UpdateSummary()
    {
        var visible = _view.Cast<TweakRow>().ToList();
        Summary.Text = $"{visible.Count(r => r.IsApplied)} / {visible.Count} applied";
        var sel = _rows.Count(r => r.IsSelected);
        SubSummary.Text = sel > 0 ? $"{sel} selected" : "Select tweaks to apply them together";
        ApplySelected.IsEnabled = sel > 0;
    }

    void Filter_Changed(object s, TextChangedEventArgs e) { _view.Refresh(); UpdateSummary(); }
    void Selection_Changed(object s, RoutedEventArgs e) => UpdateSummary();

    void SelectAll_Click(object s, RoutedEventArgs e)
    {
        foreach (var r in _view.Cast<TweakRow>()) r.IsSelected = !r.IsBlocked && r.State != TweakState.Unsupported;
        UpdateSummary();
    }

    void SelectPending_Click(object s, RoutedEventArgs e)
    {
        foreach (var r in _view.Cast<TweakRow>()) r.IsSelected = !r.IsApplied && !r.IsBlocked && r.State != TweakState.Unsupported;
        UpdateSummary();
    }

    void Clear_Click(object s, RoutedEventArgs e) { foreach (var r in _rows) r.IsSelected = false; UpdateSummary(); }

    async void ApplySelected_Click(object s, RoutedEventArgs e)
    {
        var sel = _rows.Where(r => r.IsSelected).Select(r => r.Tweak).ToList();
        if (await ApplyFlow.ReviewAndApplyAsync(sel, _customization ? "Customization" : "Tweak library selection") != null)
        {
            foreach (var r in _rows) r.IsSelected = false;
            await RefreshAsync();
        }
    }

    async void Apply_Click(object s, RoutedEventArgs e)
    {
        var row = (TweakRow)((FrameworkElement)s).DataContext;
        if (await ApplyFlow.ReviewAndApplyAsync([row.Tweak], row.Name) != null) await RefreshAsync();
    }

    async void Undo_Click(object s, RoutedEventArgs e)
    {
        var row = (TweakRow)((FrameworkElement)s).DataContext;
        if (await ApplyFlow.UndoAsync(row.Tweak)) await RefreshAsync();
    }

    void Doc_Click(object s, RoutedEventArgs e) { if (((FrameworkElement)s).Tag is string url) Shell.Open(url); }

    async void Explorer_Click(object s, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync("Restart Explorer?", "The taskbar and open File Explorer windows will close and reopen. Unsaved work in other apps is not affected.", "Restart Explorer")) return;
        await Shell.RestartExplorerAsync();
        Ui.Toast("Explorer restarted", null, ToastKind.Success);
    }
}
