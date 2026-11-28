using System.Windows;
using System.Windows.Controls;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Startup;

namespace Opoka.App.Pages;

public partial class StartupPage : UserControl
{
    public sealed class ItemVm(StartupItem item)
    {
        public StartupItem Item { get; } = item;
        public string Name => Item.Name;
        public string Type => Item.Type;
        public string Publisher => Item.Publisher.Length > 0 ? Item.Publisher : "Unknown publisher";
        public string Location => Item.Location;
        public string Command => Item.Command;
        public bool Enabled => Item.Enabled;
        public Visibility AdminVisibility => Item.NeedsAdmin ? Visibility.Visible : Visibility.Collapsed;
    }

    List<ItemVm> _items = [];
    string _filter = "all";

    public StartupPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    async Task LoadAsync()
    {
        _items = (await Task.Run(StartupManager.List)).Select(i => new ItemVm(i)).ToList();
        Bind();
    }

    void Bind()
    {
        var q = Search.Text.Trim();
        List.ItemsSource = _items.Where(i => (_filter == "all" || (_filter == "on") == i.Enabled) &&
            (q.Length == 0 || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        EnabledCount.Text = _items.Count(i => i.Enabled).ToString();
        DisabledCount.Text = _items.Count(i => !i.Enabled).ToString();
    }

    void Filter_Changed(object s, TextChangedEventArgs e) => Bind();
    void Chip_Checked(object s, RoutedEventArgs e) { _filter = (string)((FrameworkElement)s).Tag; if (IsLoaded) Bind(); }
    async void Refresh_Click(object s, RoutedEventArgs e) => await LoadAsync();

    async void Toggle_Click(object s, RoutedEventArgs e)
    {
        var cb = (CheckBox)s;
        var vm = (ItemVm)cb.DataContext;
        var enable = !vm.Item.Enabled;
        cb.IsChecked = vm.Item.Enabled; // reflect real state until the change succeeds
        if (vm.Item.NeedsAdmin && !await Ui.RequireAdminAsync("Changing an all-users startup entry")) return;
        try
        {
            StartupManager.SetEnabled(vm.Item, enable);
            Ui.Toast(enable ? "Enabled at startup" : "Disabled at startup", vm.Name, ToastKind.Success);
        }
        catch (Exception ex) { Ui.Toast("Could not change", ex.Message, ToastKind.Error); }
        await LoadAsync();
    }

    void Open_Click(object s, RoutedEventArgs e)
    {
        var vm = (ItemVm)((FrameworkElement)s).DataContext;
        if (vm.Item.ExecutablePath is { } p && System.IO.File.Exists(p)) Shell.Reveal(p);
        else Ui.Toast("File not found", vm.Item.ExecutablePath ?? vm.Command, ToastKind.Warning);
    }
}
