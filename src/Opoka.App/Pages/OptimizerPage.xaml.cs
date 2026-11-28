using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Opoka.App.Infrastructure;
using Opoka.Core.Monitoring;
using Opoka.Core.Power;
using Opoka.Core.Services;
using Opoka.Core.Tweaks;

namespace Opoka.App.Pages;

public partial class OptimizerPage : UserControl
{
    public sealed record PlanVm(PowerPlan Plan)
    {
        public string Name => Plan.Name;
        public string Note => Plan.Id == PowerPlans.HighPerformance ? "Higher minimum clocks, more power and heat. Desktop-oriented."
            : Plan.Id == PowerPlans.Balanced ? "Windows' recommended plan. Boosts on demand, saves power at idle."
            : Plan.Id == PowerPlans.PowerSaver ? "Limits performance to save energy."
            : Plan.IsBuiltIn ? "" : "Custom or added plan.";
        public Visibility ActiveVisibility => Plan.Active ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ActivateVisibility => Plan.Active ? Visibility.Collapsed : Visibility.Visible;
        public Visibility DeleteVisibility => !Plan.Active && !Plan.IsBuiltIn ? Visibility.Visible : Visibility.Collapsed;
        public Brush Border => Res.Brush(Plan.Active ? "Accent" : "Stroke");
    }

    public sealed record ServiceVm(ServiceRow Row)
    {
        public string Name => Row.Name;
        public string DisplayName => Row.DisplayName;
        public string Description => Row.Description.Length > 0 ? Row.Description : "No description provided by Windows.";
        public string Status => Row.Status;
        public string StartType => Row.StartType;
        public Visibility ConfigVisibility => Row.Configurable ? Visibility.Visible : Visibility.Collapsed;
        public Visibility LockVisibility => Row.Configurable ? Visibility.Collapsed : Visibility.Visible;
    }

    static readonly (TweakCategory cat, string glyph, string text)[] Cats =
    [
        (TweakCategory.Performance, "", "Responsiveness and background work"),
        (TweakCategory.Gaming, "", "Game Mode, capture, GPU scheduling, input"),
        (TweakCategory.Privacy, "", "Ads, suggestions, diagnostic data"),
        (TweakCategory.Visual, "", "Animations, transparency, taskbar"),
        (TweakCategory.Network, "", "Documented network settings"),
        (TweakCategory.Power, "", "Power plans and hibernation"),
        (TweakCategory.Windows, "", "Explorer and system behaviour"),
        (TweakCategory.Services, "", "Curated, reversible service changes"),
    ];

    List<ServiceVm> _services = [];

    public OptimizerPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            await BuildCategoriesAsync();
            await LoadPlansAsync();
            Adapters.ItemsSource = await Task.Run(NetworkTools.Adapters);
            if (_services.Count == 0) { _services = (await Task.Run(ServiceQueries.List)).Select(r => new ServiceVm(r)).ToList(); BindServices(); }
        };
    }

    async Task BuildCategoriesAsync()
    {
        var states = await Task.Run(() => TweakCatalog.All.Select(t => (t.Category, Applied: t.IsCompatible(Opoka.Core.Common.WinVersion.Current) && t.GetState() == TweakState.Applied)).ToList());
        Categories.Children.Clear();
        foreach (var (cat, glyph, text) in Cats)
        {
            int total = states.Count(s => s.Category == cat), applied = states.Count(s => s.Category == cat && s.Applied);
            var head = new DockPanel();
            var count = Kit.Text($"{applied}/{total}", "MonoText"); DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            head.Children.Add(Kit.Icon(glyph, Res.Brush("AccentBright"), 16));
            var bar = new ProgressBar { Maximum = Math.Max(1, total), Value = applied, Margin = new Thickness(0, 12, 0, 0) };
            var body = Kit.Stack(head, Kit.Text(cat.ToString(), "H3"), Kit.Text(text, "Caption"), bar);
            ((FrameworkElement)body.Children[1]).Margin = new Thickness(0, 12, 0, 2);
            var btn = new Button { Content = body, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 12, 12) };
            btn.Click += (_, _) => { TweaksPage.PendingCategory = cat.ToString(); Ui.Navigate("Tweaks"); };
            Categories.Children.Add(btn);
        }
    }

    async Task LoadPlansAsync()
    {
        try
        {
            var plans = await PowerPlans.ListAsync();
            Plans.ItemsSource = plans.Select(p => new PlanVm(p)).ToList();
            PowerHint.Text = SystemInfo.Current.IsLaptop
                ? "Laptop detected: Balanced is recommended for battery life and temperatures."
                : "Changes go through the tweak engine: the previous plan is recorded and can be restored.";
            if (!plans.Any(p => p.Id == PowerPlans.HighPerformance))
                PowerHint.Text += " High performance is hidden on this PC (common with Modern Standby).";
        }
        catch (Exception ex) { PowerHint.Text = "Could not read power plans: " + ex.Message; }
    }

    async void Activate_Click(object s, RoutedEventArgs e)
    {
        var vm = (PlanVm)((FrameworkElement)s).DataContext;
        if (await ApplyFlow.ReviewAndApplyAsync([PowerPlanTweak.For(vm.Plan.Id, vm.Name)], $"Power plan: {vm.Name}") != null) await LoadPlansAsync();
    }

    async void AddUltimate_Click(object s, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync("Add Ultimate Performance?", "Windows will create a copy of the hidden Ultimate Performance scheme. It is not activated automatically, and you can delete it from this list later. It mainly benefits workstations; on most gaming PCs it behaves like High performance with higher idle power.", "Add plan")) return;
        try { await PowerPlans.AddUltimateAsync(); Ui.Toast("Plan added", "Ultimate Performance is now in the list.", ToastKind.Success); }
        catch (Exception ex) { Ui.Toast("Could not add plan", ex.Message, ToastKind.Error); }
        await LoadPlansAsync();
    }

    async void DeletePlan_Click(object s, RoutedEventArgs e)
    {
        var vm = (PlanVm)((FrameworkElement)s).DataContext;
        if (!await Ui.ConfirmAsync("Delete power plan?", $"\"{vm.Name}\" will be deleted with powercfg /delete. Built-in plans can never be deleted by OPOKA.", "Delete", danger: true)) return;
        try { await PowerPlans.DeleteAsync(vm.Plan.Id); } catch (Exception ex) { Ui.Toast("Could not delete", ex.Message, ToastKind.Error); }
        await LoadPlansAsync();
    }

    async void Ping_Click(object s, RoutedEventArgs e)
    {
        PingResult.Text = "Measuring (10 pings each)…";
        var targets = new[] { NetworkTools.DefaultGateway(), "1.1.1.1", "8.8.8.8" }.Where(t => t != null).Cast<string>();
        var lines = new List<string>();
        foreach (var t in targets)
        {
            var r = await NetworkTools.PingAsync(t);
            lines.Add(r.AvgMs is { } avg ? $"{t,-16} avg {avg,5:0.0} ms  min {r.MinMs:0}  max {r.MaxMs:0}  jitter {r.JitterMs:0.0}  loss {r.LossPercent:0}%" : $"{t,-16} no reply ({r.LossPercent:0}% loss)");
            PingResult.Text = string.Join("\n", lines);
        }
    }

    async void Flush_Click(object s, RoutedEventArgs e) => Ui.Toast("DNS", await NetworkTools.FlushDnsAsync(), ToastKind.Success);

    async void ResetNet_Click(object s, RoutedEventArgs e)
    {
        var entries = TweakEngine.Default.History.All.Where(x => x.CanRestore && x.Category == nameof(TweakCategory.Network)).ToList();
        if (entries.Count == 0) { Ui.Toast("Nothing to reset", "OPOKA has no active network changes."); return; }
        if (!await Ui.ConfirmAsync("Reset network changes?", $"{entries.Count} OPOKA network change(s) will be restored to their original values.", "Restore")) return;
        var r = await TweakEngine.Default.RestoreAsync(entries, "Reset OPOKA network changes");
        await ApplyFlow.ShowResultAsync(r);
    }

    void SvcFilter_Changed(object s, RoutedEventArgs e) => BindServices();

    void BindServices()
    {
        var q = SvcSearch.Text.Trim();
        var list = _services.Where(v => (SvcCurated.IsChecked != true || v.Row.Configurable) &&
            (q.Length == 0 || v.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) || v.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        Services.ItemsSource = list;
        SvcCount.Text = $"{list.Count} of {_services.Count} · {_services.Count(v => v.Row.Configurable)} configurable";
    }

    async void Svc_Click(object s, RoutedEventArgs e)
    {
        var vm = (ServiceVm)((FrameworkElement)s).DataContext;
        if (vm.Row.Tweak is not { } t) return;
        var plan = TweakEngine.Plan(t);
        if (plan.AlreadyApplied && TweakEngine.Default.History.LatestRestorable(t.Id) != null) { if (await ApplyFlow.UndoAsync(t)) await ReloadServices(); return; }
        if (await ApplyFlow.ReviewAndApplyAsync([t], t.Name) != null) await ReloadServices();
    }

    async Task ReloadServices() { _services = (await Task.Run(ServiceQueries.List)).Select(r => new ServiceVm(r)).ToList(); BindServices(); }
}
