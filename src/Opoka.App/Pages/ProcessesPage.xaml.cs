using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Opoka.App.Infrastructure;
using Opoka.Core.Common;
using Opoka.Core.Monitoring;
using Opoka.Core.Services;

namespace Opoka.App.Pages;

public partial class ProcessesPage : UserControl
{
    public sealed class ProcVm(ProcessRow r) : Observable
    {
        public ProcessRow Row { get; private set; } = r;
        public int Pid => Row.Pid;
        public string Name => Row.Name;
        public string Description => Row.Description is { } d && !d.Equals(Row.Name, StringComparison.OrdinalIgnoreCase) ? d : Row.Path ?? "";
        public double Cpu => Row.CpuPercent;
        public long Memory => Row.MemoryBytes;
        public double Gpu => Row.GpuPercent ?? -1;
        public string CpuText => $"{Row.CpuPercent:0.0}%";
        public string MemText => Format.Bytes(Row.MemoryBytes);
        public string GpuText => Row.GpuPercent is { } g ? $"{g:0.0}%" : "—";
        public Brush CpuBrush => Res.Brush(Row.CpuPercent > 25 ? "Warning" : Row.CpuPercent > 5 ? "Text1" : "Text2");
        public bool CanKill => !Row.Critical;
        public Visibility CriticalVisibility => Row.Critical ? Visibility.Visible : Visibility.Collapsed;

        public void Update(ProcessRow r)
        {
            Row = r;
            foreach (var p in new[] { nameof(Cpu), nameof(Memory), nameof(Gpu), nameof(CpuText), nameof(MemText), nameof(GpuText), nameof(CpuBrush), nameof(Description) }) Raise(p);
        }
    }

    readonly ObservableCollection<ProcVm> _rows = [];
    readonly ListCollectionView _view;
    readonly ProcessSampler _sampler = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _sampling;

    public ProcessesPage()
    {
        InitializeComponent();
        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = o => Matches((ProcVm)o);
        _view.IsLiveSorting = true;
        _view.LiveSortingProperties.Add(nameof(ProcVm.Cpu));
        _view.LiveSortingProperties.Add(nameof(ProcVm.Memory));
        _view.LiveSortingProperties.Add(nameof(ProcVm.Gpu));
        SetSort("Cpu");
        List.ItemsSource = _view;
        _timer.Tick += async (_, _) => await SampleAsync();
        Loaded += async (_, _) => { await SampleAsync(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    bool Matches(ProcVm p)
    {
        if (HideSystem.IsChecked == true && p.Row.Critical) return false;
        var q = Search.Text.Trim();
        return q.Length == 0 || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Pid.ToString() == q || p.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    async Task SampleAsync()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var rows = await Task.Run(() => _sampler.Sample(HardwareMonitor.Shared.GpuByPid));
            var byPid = rows.ToDictionary(r => r.Pid);
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                if (byPid.Remove(_rows[i].Pid, out var r)) _rows[i].Update(r);
                else _rows.RemoveAt(i);
            }
            foreach (var r in byPid.Values) _rows.Add(new ProcVm(r));
            Totals.Text = $"{rows.Count} processes · {Format.Bytes(rows.Sum(r => r.MemoryBytes))}";
        }
        finally { _sampling = false; }
    }

    void SetSort(string prop)
    {
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(prop, prop == "Name" ? ListSortDirection.Ascending : ListSortDirection.Descending));
    }

    void Sort_Checked(object s, RoutedEventArgs e) { if (_view != null) SetSort((string)((FrameworkElement)s).Tag); }
    void Search_Changed(object s, RoutedEventArgs e) => _view?.Refresh();

    void Open_Click(object s, RoutedEventArgs e)
    {
        var vm = (ProcVm)((FrameworkElement)s).DataContext;
        if (vm.Row.Path is { } p) Shell.Reveal(p); else Ui.Toast("Location unavailable", "Windows does not expose the path of this process to a standard user.", ToastKind.Warning);
    }

    async void Kill_Click(object s, RoutedEventArgs e)
    {
        var vm = (ProcVm)((FrameworkElement)s).DataContext;
        if (!await Ui.ConfirmAsync($"End {vm.Name}?", $"PID {vm.Pid}. Unsaved data in this program will be lost.", "End task", danger: true)) return;
        try { ProcessSampler.Kill(vm.Row); Ui.Toast("Process ended", vm.Name, ToastKind.Success); await SampleAsync(); }
        catch (Exception ex) { Ui.Toast("Could not end process", ex.Message, ToastKind.Error); }
    }
}
