using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class PortsPage : UserControl
{
    private List<PortEntry> _all = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };

    public PortsPage()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) => await LoadAsync();
        Loaded += async (_, _) => { await LoadAsync(); if (Auto.IsChecked == true) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private async Task LoadAsync()
    {
        _all = await Task.Run(PortsService.Load);
        Apply();
    }

    private void Apply()
    {
        var sel = Grid.SelectedItem as PortEntry;
        IEnumerable<PortEntry> v = _all;
        var q = Search.Text.Trim();
        bool searching = int.TryParse(q, out int port);
        if (searching) v = v.Where(e => e.Port.ToString().StartsWith(q));
        else if (q != "") v = v.Where(e => e.Process.Contains(q, StringComparison.OrdinalIgnoreCase) || e.Known.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (DevOnly.IsChecked == true && !searching) v = v.Where(e => !e.IsSystem);
        var list = v.ToList();
        Grid.ItemsSource = list;
        if (sel != null) Grid.SelectedItem = list.FirstOrDefault(e => e.Port == sel.Port && e.Pid == sel.Pid && e.Protocol == sel.Protocol);

        if (searching && q.Length >= 2)
        {
            var hit = _all.Where(e => e.Port == port).ToList();
            Summary.Text = hit.Count == 0 ? Trf("{0} portu boş, kullanabilirsin.", port)
                : Trf("{0} portunu {1} kullanıyor.", port, string.Join(", ", hit.Select(h => $"{h.Process} (PID {h.Pid})").Distinct()));
        }
        else
        {
            int tcp = _all.Count(e => e.IsTcp && !e.IsSystem), open = _all.Count(e => e.IsTcp && !e.IsSystem && !e.Loopback);
            Summary.Text = Trf("{0} program portu dinleniyor (TCP) · {1} tanesi ağa açık", tcp, open);
        }
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) Apply(); }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
    private void Auto_Click(object sender, RoutedEventArgs e) { if (Auto.IsChecked == true) _timer.Start(); else _timer.Stop(); }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not PortEntry { IsTcp: true } p) return;
        try { Process.Start(new ProcessStartInfo($"http://localhost:{p.Port}") { UseShellExecute = true }); } catch { }
    }

    private async void Kill_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not PortEntry p) { Sys.Info(Tr("Önce listeden bir port seç.")); return; }
        if (p.IsSystem) { Sys.Info(Trf("“{0}” bir Windows bileşeni; kapatmak sistemi bozabilir.", p.Process)); return; }
        if (!Sys.Confirm(Trf("{0} portunu kullanan “{1}” (PID {2}) kapatılsın mı?\nKaydedilmemiş işler kaybolabilir.", p.Port, p.Process, p.Pid), Tr("Programı kapat"))) return;
        try
        {
            using var pr = Process.GetProcessById(p.Pid);
            pr.Kill(true);
            pr.WaitForExit(3000);
            ActionLog.Add(ActionKind.ProcessKill, Trf("“{0}” kapatıldı", p.Process), Trf("{0} portunu kullanıyordu", p.Port));
        }
        catch (Exception ex) { Sys.Info(Tr("Kapatılamadı: ") + ex.Message + (Sys.IsAdmin ? "" : Tr("\n\nBaşka bir kullanıcının ya da sistemin işlemiyse yönetici olarak başlatman gerekir."))); }
        await LoadAsync();
    }
}
