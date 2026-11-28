using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Opoka.App.Infrastructure;
using Opoka.Core.Presets;
using Opoka.Core.Tweaks;

namespace Opoka.App.Pages;

public partial class PresetsPage : UserControl
{
    sealed record Item(Preset Preset)
    {
        public string Name => Preset.Name;
        public string Tagline => Preset.BuiltIn ? Preset.Tagline : "My preset · " + (Preset.Description.Length > 0 ? Preset.Description : "custom");
        public string Count => Preset.TweakIds.Count.ToString();
    }

    readonly List<TweakRow> _all = TweakCatalog.All.Select(t => new TweakRow(t)).ToList();
    Preset? _current;
    readonly PresetManager _pm = PresetManager.Default;

    public PresetsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (PresetList.Items.Count == 0) Reload();
            await TweakRow.RefreshAllAsync(_all);
            UpdateStats();
        };
    }

    void Reload(string? selectId = null)
    {
        var items = PresetManager.BuiltIns.Concat(_pm.LoadUser()).Select(p => new Item(p)).ToList();
        PresetList.ItemsSource = items;
        PresetList.SelectedItem = items.FirstOrDefault(i => i.Preset.Id == (selectId ?? _current?.Id)) ?? items[0];
    }

    void Preset_Selected(object s, SelectionChangedEventArgs e)
    {
        if (PresetList.SelectedItem is not Item it) return;
        _current = it.Preset;
        foreach (var r in _all) r.IsSelected = _current.TweakIds.Contains(r.Tweak.Id);
        DName.Text = _current.Name;
        DKindText.Text = _current.BuiltIn ? "BUILT-IN" : "MY PRESET";
        DDesc.Text = _current.Description.Length > 0 ? _current.Description : "No description.";
        SaveBtn.Content = _current.BuiltIn ? "Save as my preset" : "Save changes";
        RenameBtn.Visibility = DeleteBtn.Visibility = _current.BuiltIn ? Visibility.Collapsed : Visibility.Visible;
        ShowAll.IsChecked = _current.TweakIds.Count == 0;
        Bind();
    }

    void Bind()
    {
        Tweaks.ItemsSource = ShowAll.IsChecked == true ? _all.OrderByDescending(r => r.IsSelected).ThenBy(r => r.Tweak.Category).ToList() : _all.Where(r => r.IsSelected).ToList();
        UpdateStats();
    }

    void UpdateStats()
    {
        if (_current == null) return;
        var inc = _all.Where(r => r.IsSelected).ToList();
        DStats.Children.Clear();
        void Stat(string value, string label, string brush = "Text1")
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 28, 0) };
            sp.Children.Add(Kit.Text(value, "Metric", 22, Res.Brush(brush)));
            sp.Children.Add(Kit.Text(label, "Caption"));
            DStats.Children.Add(sp);
        }
        var risk = inc.Select(r => r.Tweak.Risk).DefaultIfEmpty(RiskLevel.Low).Max();
        int toChange = inc.Count(r => !r.IsApplied && !r.IsBlocked && r.State != TweakState.Unsupported);
        Stat(inc.Count.ToString(), "tweaks included");
        Stat(toChange.ToString(), "would change", toChange > 0 ? "AccentBright" : "Success");
        Stat(inc.Count(r => r.IsApplied).ToString(), "already applied");
        Stat(inc.Count(r => r.RequiresAdmin).ToString(), "need admin", "Warning");
        Stat(risk.ToString(), "highest risk", risk == RiskLevel.Low ? "Success" : "Warning");
        if (_current.RemoveList != null) Stat("Remove", $"suggests '{_current.RemoveList}' list");
        ApplyText.Text = $"Review & apply ({inc.Count})";
        ApplyBtn.IsEnabled = inc.Count > 0;
    }

    void SelectAll_Click(object s, RoutedEventArgs e) { foreach (var r in Tweaks.Items.OfType<TweakRow>()) r.IsSelected = true; UpdateStats(); }
    void Included_Changed(object s, RoutedEventArgs e) => UpdateStats();
    void ShowAll_Changed(object s, RoutedEventArgs e) => Bind();

    async void Apply_Click(object s, RoutedEventArgs e)
    {
        if (_current == null) return;
        var r = await ApplyFlow.ReviewAndApplyAsync(_all.Where(x => x.IsSelected).Select(x => x.Tweak), _current.Name);
        if (r == null) return;
        await TweakRow.RefreshAllAsync(_all);
        UpdateStats();
        if (_current.RemoveList is { } list && await Ui.ConfirmAsync("Continue on the Remove page?",
                $"{_current.Name} suggests reviewing optional apps. The Remove page will pre-select the '{list}' list — nothing is uninstalled until you confirm there.", "Open Remove", "Not now"))
        {
            RemovePage.PendingList = list;
            Ui.Navigate("Remove");
        }
    }

    List<string> Included() => _all.Where(r => r.IsSelected).Select(r => r.Tweak.Id).ToList();

    async void Save_Click(object s, RoutedEventArgs e)
    {
        if (_current == null) return;
        try
        {
            if (_current.BuiltIn)
            {
                var name = await AskName("Save as my preset", _current.Name + " (custom)");
                if (name == null) return;
                var p = _current.Copy(name);
                p.TweakIds = Included();
                _pm.Save(p);
                Reload(p.Id);
            }
            else
            {
                _current.TweakIds = Included();
                _pm.Save(_current);
                Reload(_current.Id);
            }
            Ui.Toast("Preset saved", null, ToastKind.Success);
        }
        catch (Exception ex) { Ui.Toast("Could not save", ex.Message, ToastKind.Error); }
    }

    async void New_Click(object s, RoutedEventArgs e)
    {
        var name = await AskName("New preset", "My preset");
        if (name == null) return;
        var p = new Preset { Name = name, Description = "Custom selection" };
        try { _pm.Save(p); Reload(p.Id); ShowAll.IsChecked = true; }
        catch (Exception ex) { Ui.Toast("Could not create", ex.Message, ToastKind.Error); }
    }

    async void Duplicate_Click(object s, RoutedEventArgs e)
    {
        if (_current == null) return;
        var name = await AskName("Duplicate preset", _current.Name + " (copy)");
        if (name == null) return;
        try { var p = _current.Copy(name); p.TweakIds = Included(); _pm.Save(p); Reload(p.Id); }
        catch (Exception ex) { Ui.Toast("Could not duplicate", ex.Message, ToastKind.Error); }
    }

    async void Rename_Click(object s, RoutedEventArgs e)
    {
        if (_current is not { BuiltIn: false }) return;
        var name = await AskName("Rename preset", _current.Name);
        if (name == null) return;
        _current.Name = name;
        try { _pm.Save(_current); Reload(_current.Id); } catch (Exception ex) { Ui.Toast("Could not rename", ex.Message, ToastKind.Error); }
    }

    async void Delete_Click(object s, RoutedEventArgs e)
    {
        if (_current is not { BuiltIn: false }) return;
        if (!await Ui.ConfirmAsync("Delete preset?", $"\"{_current.Name}\" will be deleted. Changes it already applied stay in Backup & Restore.", "Delete", danger: true)) return;
        _pm.Delete(_current);
        _current = null;
        Reload();
    }

    void Export_Click(object s, RoutedEventArgs e)
    {
        if (_current == null) return;
        var dlg = new SaveFileDialog { Filter = "OPOKA preset (*.opoka.json)|*.opoka.json", FileName = string.Concat(_current.Name.Split(System.IO.Path.GetInvalidFileNameChars())) + ".opoka.json" };
        if (dlg.ShowDialog() != true) return;
        var p = _current.Copy(_current.Name); p.TweakIds = Included();
        _pm.Export(p, dlg.FileName);
        Ui.Toast("Preset exported", dlg.FileName, ToastKind.Success);
    }

    void Import_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "OPOKA preset (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try { var p = _pm.Import(dlg.FileName); Reload(p.Id); Ui.Toast("Preset imported", $"{p.Name} · {p.TweakIds.Count} tweaks validated", ToastKind.Success); }
        catch (Exception ex) { Ui.Toast("Import refused", ex.Message, ToastKind.Error); }
    }

    static async Task<string?> AskName(string title, string initial)
    {
        var box = new TextBox { Text = initial, MaxLength = PresetManager.MaxNameLength, MinWidth = 380 };
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        if (!await Ui.ConfirmAsync(title, Kit.Stack(Kit.Text("Name", "Caption"), box), "Save")) return null;
        var name = box.Text.Trim();
        return name.Length == 0 ? null : name;
    }
}
