using System.Windows;
using System.Windows.Controls;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Debloat;

namespace Opoka.App.Pages;

public partial class RemovePage : UserControl
{
    /// <summary>Set by the CLEAN preset to pre-select a list on arrival.</summary>
    public static string? PendingList { get; set; }

    public sealed class AppVm(InstalledApp app) : Observable
    {
        public InstalledApp App { get; } = app;
        public string Name => App.DisplayName;
        public string Category => App.Category;
        public bool Selectable => !App.Protected;
        bool _sel;
        public bool IsSelected { get => _sel; set => Set(ref _sel, value && Selectable); }
        public string Meta => string.Join("  ·  ", new[] { App.Publisher, App.Version.Length > 0 ? "v" + App.Version : null, App.Source == AppSource.Store ? App.Name : null }.Where(x => !string.IsNullOrEmpty(x)));
        public string Size => App.SizeBytes is { } b ? Format.Bytes(b) : "size N/A";
        public string Why => App.Knowledge is { } k ? $"{k.Description} Suggested because: {k.Why}" : "";
        public string Consequence => App.Knowledge is { } k ? "If removed: " + k.Consequence : "";
        public Visibility KnowVisibility => App.Knowledge != null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ProtectedVisibility => App.Protected ? Visibility.Visible : Visibility.Collapsed;
        public Visibility CheckVisibility => App.Source == AppSource.Store ? Visibility.Visible : Visibility.Hidden;
        public Visibility UninstallVisibility => App.Source == AppSource.Desktop && !App.Protected ? Visibility.Visible : Visibility.Collapsed;
    }

    static readonly (string name, RemoveList list, string hint)[] Presets =
    [
        ("Recommended", RemoveList.Recommended, "Ads, promos and rarely used Microsoft apps. Safe for most people."),
        ("Gaming", RemoveList.Gaming, "Promotional games and background-heavy extras. Xbox app, Game Bar and Store are kept."),
        ("Minimal", RemoveList.Minimal, "Everything optional, including small utilities like Clock or Sticky Notes. Review carefully."),
        ("Privacy", RemoveList.Privacy, "Apps that sync data or run cloud features in the background."),
        ("Custom", RemoveList.None, "Clears the pre-selection so you choose everything yourself."),
    ];

    List<AppVm> _store = [], _desktop = [];
    bool _loaded;

    public RemovePage()
    {
        InitializeComponent();
        foreach (var p in Presets)
        {
            var rb = new RadioButton { Content = p.name, Style = (Style)FindResource("Chip"), GroupName = "lists", Tag = p.name };
            rb.Checked += (_, _) => Preselect(p.list, p.hint);
            Lists.Children.Add(rb);
        }
        Loaded += async (_, _) =>
        {
            if (!_loaded) await LoadAsync();
            if (PendingList is { } pl)
            {
                PendingList = null;
                TabStore.IsChecked = true;
                foreach (var rb in Lists.Children.OfType<RadioButton>()) if ((string)rb.Tag == pl) { rb.IsChecked = false; rb.IsChecked = true; }
            }
        };
    }

    async Task LoadAsync()
    {
        Loading.Visibility = Visibility.Visible;
        List.ItemsSource = null;
        try
        {
            var store = await Task.Run(AppManager.ListStoreAppsAsync);
            var desktop = await Task.Run(AppManager.ListDesktopApps);
            // Known apps first, then the rest alphabetically: what OPOKA can explain comes first.
            _store = store.OrderBy(a => a.Protected).ThenBy(a => a.Knowledge == null).ThenBy(a => a.DisplayName).Select(a => new AppVm(a)).ToList();
            _desktop = desktop.Select(a => new AppVm(a)).ToList();
            _loaded = true;
        }
        catch (Exception ex) { Ui.Toast("Could not list apps", ex.Message, ToastKind.Error); }
        Loading.Visibility = Visibility.Collapsed;
        Bind();
    }

    bool IsStore => TabStore.IsChecked == true;

    void Bind()
    {
        var q = Search.Text.Trim();
        var src = IsStore ? _store : _desktop;
        List.ItemsSource = q.Length == 0 ? src : src.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.App.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) || a.App.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Lists.Visibility = ActionBar.Visibility = IsStore ? Visibility.Visible : Visibility.Collapsed;
        ListHint.Visibility = IsStore ? Visibility.Visible : Visibility.Collapsed;
        if (!IsStore) ListHint.Text = "";
        UpdateSel();
    }

    void Preselect(RemoveList list, string hint)
    {
        foreach (var a in _store) a.IsSelected = list != RemoveList.None && a.App.InList(list);
        ListHint.Text = hint + " Nothing is removed until you confirm.";
        UpdateSel();
    }

    void UpdateSel()
    {
        var sel = _store.Where(a => a.IsSelected).ToList();
        SelText.Text = sel.Count == 0 ? "No app selected" : $"{sel.Count} app(s) selected · {Format.Bytes(sel.Sum(a => a.App.SizeBytes ?? 0))} known size";
        RemoveBtn.IsEnabled = sel.Count > 0;
    }

    void Source_Changed(object s, RoutedEventArgs e) { if (IsLoaded) Bind(); }
    void Search_Changed(object s, TextChangedEventArgs e) => Bind();
    void Sel_Changed(object s, RoutedEventArgs e) => UpdateSel();
    // Selects every visible (search-filtered) app that is not protected.
    void SelectAll_Click(object s, RoutedEventArgs e) { foreach (var a in List.Items.OfType<AppVm>()) a.IsSelected = true; UpdateSel(); }
    void ClearSel_Click(object s, RoutedEventArgs e) { foreach (var a in _store) a.IsSelected = false; UpdateSel(); }
    async void Refresh_Click(object s, RoutedEventArgs e) => await LoadAsync();

    async void Remove_Click(object s, RoutedEventArgs e)
    {
        var sel = _store.Where(a => a.IsSelected).ToList();
        if (sel.Count == 0) return;
        var list = new StackPanel();
        foreach (var a in sel)
            list.Children.Add(Kit.Stack(Kit.Text(a.Name, "H3"), Kit.Text(a.App.Knowledge?.Consequence ?? "No known side effects documented by OPOKA for this app.", "Caption")));
        foreach (FrameworkElement c in list.Children) c.Margin = new Thickness(0, 0, 0, 8);
        var body = Kit.Stack(Kit.Text($"These {sel.Count} app(s) will be uninstalled for your account. They can be reinstalled from the Microsoft Store. Removal cannot be undone automatically by OPOKA.", "Body"),
            new Border { Height = 12 }, Kit.Scroll(list, 320));
        if (!await Ui.ConfirmAsync($"Remove {sel.Count} app(s)?", body, "Remove", danger: true)) return;

        var results = new List<RemoveOutcome>();
        using (var busy = Ui.Busy("Removing apps…"))
        {
            for (int i = 0; i < sel.Count; i++)
            {
                busy.Report(sel[i].Name, (double)i / sel.Count);
                results.Add(await Task.Run(() => AppManager.RemoveStoreAppAsync(sel[i].App)));
            }
        }
        var res = new StackPanel();
        foreach (var r in results)
            res.Children.Add(new DockPanel
            {
                Margin = new Thickness(0, 0, 0, 6),
                Children = { Kit.Icon(r.Ok ? "" : "", Res.Brush(r.Ok ? "Success" : "Danger"), 12), Kit.Text("  " + r.App.DisplayName + (r.Ok ? "" : " — " + r.Message), "Body") },
            });
        await Ui.AlertAsync($"{results.Count(r => r.Ok)} removed · {results.Count(r => !r.Ok)} failed", Kit.Scroll(res));
        await LoadAsync();
    }

    async void UninstallDesktop_Click(object s, RoutedEventArgs e)
    {
        var a = (AppVm)((FrameworkElement)s).DataContext;
        if (!await Ui.ConfirmAsync($"Uninstall {a.Name}?", $"OPOKA will launch the program's own uninstaller ({a.App.Publisher}). Follow its instructions; it may ask for administrator rights.\n\n{a.App.UninstallString}", "Launch uninstaller", danger: true)) return;
        RemoveOutcome r;
        using (Ui.Busy($"Waiting for {a.Name} uninstaller…")) r = await AppManager.UninstallDesktopAppAsync(a.App);
        Ui.Toast(r.Ok ? "Uninstalled" : "Not uninstalled", r.Ok ? a.Name : r.Message, r.Ok ? ToastKind.Success : ToastKind.Warning);
        if (r.Ok) await LoadAsync();
    }
}
