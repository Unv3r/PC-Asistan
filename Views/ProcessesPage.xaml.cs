using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public class ProcRow : Observable
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    private string _title = ""; public string Title { get => _title; set => Set(ref _title, value); }
    public string? Path { get; set; }
    public List<int> Pids { get; set; } = new();
    private int _count; public int Count { get => _count; set => Set(ref _count, value); }
    private double _cpu; public double Cpu { get => _cpu; set { Set(ref _cpu, value); Raise(nameof(CpuText)); } }
    private long _mem; public long Mem { get => _mem; set { Set(ref _mem, value); Raise(nameof(MemText)); } }
    private double _memPct; public double MemPercent { get => _memPct; set => Set(ref _memPct, value); }
    public string CpuText => Trf("%{0:0.0}", Cpu);
    public string MemText => Fmt.Bytes(Mem);
}

public partial class ProcessesPage : UserControl
{
    private readonly ObservableCollection<ProcRow> _rows = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<int, TimeSpan> _prevCpu = new();
    private readonly Dictionary<string, (string title, string? path)> _meta = new();
    private DateTime _prevTime;
    private readonly ListCollectionView _view;
    private bool _busy;

    public ProcessesPage()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { IsLiveSorting = true };
        _view.LiveSortingProperties.Add(nameof(ProcRow.Mem));
        _view.LiveSortingProperties.Add(nameof(ProcRow.Cpu));
        Grid.ItemsSource = _view;
        ApplySort();
        _timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => { _timer.Start(); await RefreshAsync(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private record Sample(int Pid, string Name, long Mem, TimeSpan? Cpu);

    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var now = DateTime.UtcNow;
            var samples = await Task.Run(() =>
            {
                var list = new List<Sample>();
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id == 0) continue;
                        TimeSpan? cpu = null;
                        try { cpu = p.TotalProcessorTime; } catch { }
                        list.Add(new Sample(p.Id, p.ProcessName, p.WorkingSet64, cpu));
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                return list;
            });

            double secs = _prevTime == default ? 0 : (now - _prevTime).TotalSeconds;
            int cores = Environment.ProcessorCount;
            long totalMem = SystemInfo.Memory().total;
            bool group = GroupBox.IsChecked == true;

            var agg = new Dictionary<string, (string name, long mem, double cpu, List<int> pids)>();
            var newPrev = new Dictionary<int, TimeSpan>();
            foreach (var s in samples)
            {
                double cpu = 0;
                if (s.Cpu is TimeSpan c)
                {
                    newPrev[s.Pid] = c;
                    if (secs > 0 && _prevCpu.TryGetValue(s.Pid, out var pc))
                        cpu = Math.Max(0, (c - pc).TotalSeconds / secs / cores * 100);
                }
                var key = group ? s.Name.ToLowerInvariant() : s.Pid.ToString();
                agg.TryGetValue(key, out var a);
                a.name = s.Name; a.mem += s.Mem; a.cpu += cpu; (a.pids ??= new()).Add(s.Pid);
                agg[key] = a;
            }
            _prevCpu.Clear();
            foreach (var kv in newPrev) _prevCpu[kv.Key] = kv.Value;
            _prevTime = now;

            // Satırları yerinde güncelle
            var existing = _rows.ToDictionary(r => r.Key);
            foreach (var (key, a) in agg)
            {
                if (!existing.TryGetValue(key, out var row))
                {
                    row = new ProcRow { Key = key, Name = a.name };
                    var (title, path) = Meta(a.name, a.pids[0]);
                    row.Title = title; row.Path = path;
                    _rows.Add(row);
                }
                row.Pids = a.pids; row.Count = a.pids.Count;
                row.Mem = a.mem; row.Cpu = Math.Min(100, a.cpu);
                row.MemPercent = totalMem == 0 ? 0 : a.mem * 100.0 / totalMem;
            }
            foreach (var r in existing.Values.Where(r => !agg.ContainsKey(r.Key)).ToList()) _rows.Remove(r);

            Summary.Text = Trf("{0} işlem · toplam işlemci %{1:0}", samples.Count, Math.Min(100, _rows.Sum(r => r.Cpu)));
        }
        finally { _busy = false; }
    }

    private (string title, string? path) Meta(string name, int pid)
    {
        if (_meta.TryGetValue(name, out var m)) return m;
        string title = name; string? path = null;
        try
        {
            using var p = Process.GetProcessById(pid);
            path = p.MainModule?.FileName;
            if (path != null)
            {
                var desc = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc)) title = desc.Trim();
            }
        }
        catch { }
        return _meta[name] = (title, path);
    }

    private void ApplySort()
    {
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(SortBox.SelectedIndex switch
        {
            1 => new SortDescription(nameof(ProcRow.Cpu), ListSortDirection.Descending),
            2 => new SortDescription(nameof(ProcRow.Title), ListSortDirection.Ascending),
            _ => new SortDescription(nameof(ProcRow.Mem), ListSortDirection.Descending),
        });
    }

    private void Sort_Changed(object sender, SelectionChangedEventArgs e) { if (_view != null) ApplySort(); }

    private async void Group_Changed(object sender, RoutedEventArgs e)
    {
        if (_view == null) return;
        _rows.Clear();
        await RefreshAsync();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is ProcRow r && r.Path != null) Sys.OpenInExplorer(r.Path);
        else if (Grid.SelectedItem is ProcRow) Sys.Info(Tr("Bu işlemin dosya konumuna erişilemiyor (sistem işlemi olabilir)."));
    }

    private void Kill_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ProcRow r) { Sys.Info(Tr("Önce listeden bir işlem seç.")); return; }
        string[] critical = { "csrss", "wininit", "winlogon", "services", "lsass", "smss", "system", "registry", "svchost", "dwm", "fontdrvhost", "memory compression" };
        if (critical.Contains(r.Name.ToLowerInvariant()))
        {
            Sys.Info(Trf("“{0}” Windows'un çalışması için gerekli bir sistem işlemi; sonlandırılamaz.", r.Name));
            return;
        }
        if (!Sys.Confirm(Trf("“{0}” ({1} işlem) sonlandırılsın mı?\n\nKaydedilmemiş çalışmalar kaybolabilir.", r.Title, r.Count), Tr("Görevi sonlandır"))) return;
        int fail = 0;
        foreach (var pid in r.Pids)
        {
            try { using var p = Process.GetProcessById(pid); p.Kill(true); }
            catch { fail++; }
        }
        if (fail > 0) Sys.Info(Trf("{0} işlem sonlandırılamadı (yetki gerekebilir).", fail));
        ActionLog.Add(ActionKind.ProcessKill, Trf("“{0}” sonlandırıldı", r.Title), Trf("{0} işlem", r.Pids.Count - fail));
    }
}
