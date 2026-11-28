using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Opoka.App.Controls;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Scan;
using Opoka.Core.Tweaks;

namespace Opoka.App.Pages;

public partial class ScanPage : UserControl
{
    public sealed record FindingVm(Finding F)
    {
        string Key => F.Severity switch { Severity.Warning => "Warning", Severity.Suggestion => "AccentBright", Severity.Good => "Success", _ => "Info" };
        public Brush Brush => Res.Brush(Key);
        public Brush SoftBrush => Res.Brush(F.Severity switch { Severity.Warning => "WarningSoft", Severity.Suggestion => "AccentSoft", Severity.Good => "SuccessSoft", _ => "InfoSoft" });
        public string Glyph => F.Severity switch { Severity.Warning => "", Severity.Suggestion => "", Severity.Good => "", _ => "" };
        public Brush RiskBrush => Res.RiskBrush(F.Risk);
        public Brush RiskSoft => Res.RiskSoft(F.Risk);
        public Visibility ApplyVisibility => F.TweakId != null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility OpenVisibility => F.NavigateTo != null && F.TweakId == null ? Visibility.Visible : Visibility.Collapsed;
    }

    public ScanPage() { InitializeComponent(); }

    async void Run_Click(object s, RoutedEventArgs e)
    {
        RunBtn.IsEnabled = false;
        Results.ItemsSource = null;
        Summary.Children.Clear();
        Title.Text = "Scanning…";
        RingText.Text = "";
        Ring.Value = 28;
        if (Motion.Enabled) Spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever });
        try
        {
            var progress = new Progress<string>(p => Status.Text = p + "…");
            var report = await Task.Run(() => PcScanner.RunAsync(progress));
            Results.ItemsSource = report.Findings.OrderBy(f => f.Severity switch { Severity.Warning => 0, Severity.Suggestion => 1, Severity.Info => 2, _ => 3 }).Select(f => new FindingVm(f)).ToList();
            Title.Text = report.Recommendations == 0 ? "Looking good" : $"{report.Recommendations} recommendation(s)";
            Status.Text = $"Scanned {report.Time:HH:mm:ss}. Nothing was changed. Estimated impacts are qualitative — measure real gains on the Benchmark page.";
            void Stat(string v, string l) { var sp = Kit.Stack(Kit.Text(v, "Metric", 22), Kit.Text(l, "Caption")); sp.Margin = new Thickness(4, 0, 32, 0); Summary.Children.Add(sp); }
            Stat(report.Findings.Count(f => f.Severity == Severity.Warning).ToString(), "warnings");
            Stat(report.Findings.Count(f => f.Severity == Severity.Suggestion).ToString(), "suggestions");
            Stat(report.StoreApps.ToString(), "Store apps");
            Stat(report.DesktopApps.ToString(), "desktop programs");
            Stat(report.StartupEnabled.ToString(), "startup items");
            Stat(Format.Bytes(report.CleanableBytes), "cleanable");
        }
        catch (Exception ex) { Title.Text = "Scan failed"; Status.Text = ex.Message; }
        Spin.BeginAnimation(RotateTransform.AngleProperty, null);
        Ring.AnimateTo(100);
        RingText.Text = "";
        RunBtn.Content = "Scan again";
        RunBtn.IsEnabled = true;
    }

    async void Apply_Click(object s, RoutedEventArgs e)
    {
        var vm = (FindingVm)((FrameworkElement)s).DataContext;
        if (TweakCatalog.Find(vm.F.TweakId!) is { } t) await ApplyFlow.ReviewAndApplyAsync([t], t.Name);
    }

    void Open_Click(object s, RoutedEventArgs e) => Ui.Navigate(((FindingVm)((FrameworkElement)s).DataContext).F.NavigateTo!);
}
