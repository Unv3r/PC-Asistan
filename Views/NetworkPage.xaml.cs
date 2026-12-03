using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class NetworkPage : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly ObservableCollection<NetProc> _rows = new();
    private readonly Dictionary<int, NetProc> _byPid = new();
    private Dictionary<int, (long down, long up)> _prev = new();
    private Dictionary<int, (long down, long up)> _base = new();
    private DateTime _prevTime;
    private bool _busy, _etw;

    public NetworkPage()
    {
        InitializeComponent();
        var view = CollectionViewSource.GetDefaultView(_rows);
        view.Filter = o => ActiveOnly.IsChecked != true || o is NetProc p && (p.Down >= 1 || p.Up >= 1 || p.Connections > 0);
        view.SortDescriptions.Add(new SortDescription(nameof(NetProc.Total), ListSortDirection.Descending));
        view.SortDescriptions.Add(new SortDescription(nameof(NetProc.Connections), ListSortDirection.Descending));
        Grid.ItemsSource = view;
        _timer.Tick += async (_, _) => await TickAsync();
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) { Init(); _timer.Start(); await TickAsync(); }
            else _timer.Stop();
        };
    }

    private void Init()
    {
        if (_etw) return;
        _etw = NetworkMonitor.Start();
        AdminBtn.Visibility = Sys.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
        foreach (var c in new[] { ColDown, ColUp, ColTotDown, ColTotUp })
            c.Visibility = _etw ? Visibility.Visible : Visibility.Collapsed;
        ResetBtn.Visibility = _etw ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = _etw
            ? Tr("Veri miktarları bu sayfa ilk açıldığından beri ölçülür (Windows çekirdek olay izleme). Program kapanınca ölçüm durur.")
            : Sys.IsAdmin
                ? Tr("Trafik ölçümü başlatılamadı: ") + NetworkMonitor.Error + Tr(" — yalnızca bağlantılar gösteriliyor.")
                : Tr("Şu an yalnızca hangi programın nereye bağlı olduğu görünüyor. Program başına indirme/gönderme hızını görmek için yönetici olarak başlat.");
    }

    private async Task TickAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var data = await Task.Run(() =>
            {
                var conns = NetworkMonitor.Connections();
                var totals = _etw ? NetworkMonitor.Totals() : new();
                var pids = conns.Keys.Union(totals.Keys).ToList();
                var names = pids.ToDictionary(p => p, NetworkMonitor.ProcName);
                return (conns, totals, names);
            });
            var now = DateTime.UtcNow;
            double secs = _prevTime == default ? 1 : Math.Max(0.2, (now - _prevTime).TotalSeconds);
            _prevTime = now;

            var seen = new HashSet<int>();
            foreach (var (pid, nm) in data.names)
            {
                if (!_byPid.TryGetValue(pid, out var row))
                {
                    row = new NetProc { Pid = pid, Name = nm.name, Path = nm.path };
                    _byPid[pid] = row; _rows.Add(row);
                }
                seen.Add(pid);
                data.conns.TryGetValue(pid, out var c);
                row.Connections = c.count;
                row.Remotes = c.remotes == null ? "" : string.Join(", ", c.remotes.Take(6)) + (c.remotes.Count > 6 ? $" +{c.remotes.Count - 6}" : "");
                if (data.totals.TryGetValue(pid, out var t))
                {
                    _base.TryGetValue(pid, out var b);
                    _prev.TryGetValue(pid, out var p);
                    row.Down = (t.down - p.down) / secs;
                    row.Up = (t.up - p.up) / secs;
                    row.TotalDown = t.down - b.down;
                    row.TotalUp = t.up - b.up;
                }
            }
            foreach (var row in _byPid.Values.Where(r => !seen.Contains(r.Pid))) { row.Down = 0; row.Up = 0; row.Connections = 0; row.Remotes = ""; }
            _prev = data.totals;

            CollectionViewSource.GetDefaultView(_rows).Refresh();
            int active = _rows.Count(r => r.Connections > 0 || r.Down >= 1 || r.Up >= 1);
            if (_etw)
            {
                double d = _rows.Sum(r => r.Down), u = _rows.Sum(r => r.Up);
                Summary.Text = $"↓ {Fmt.Bytes((long)d)}/sn   ↑ {Fmt.Bytes((long)u)}/sn   ·   {active} etkin program   ·   " +
                               Trf("{0} içinde ↓ {1}  ↑ {2}", Fmt.Duration(DateTime.Now - NetworkMonitor.Since), Fmt.Bytes(_rows.Sum(r => r.TotalDown)), Fmt.Bytes(_rows.Sum(r => r.TotalUp)));
            }
            else
            {
                Summary.Text = Trf("{0} program internete bağlı · {1} bağlantı", active, data.conns.Values.Sum(c => c.count));
            }
        }
        catch { }
        finally { _busy = false; }
    }

    private void Filter_Click(object sender, RoutedEventArgs e) => CollectionViewSource.GetDefaultView(_rows).Refresh();

    private void Reset_Click(object sender, RoutedEventArgs e) => _base = NetworkMonitor.Totals();

    private void Admin_Click(object sender, RoutedEventArgs e) => Sys.RestartAsAdmin();

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is NetProc p && File.Exists(p.Path)) Sys.OpenInExplorer(p.Path);
    }
}
