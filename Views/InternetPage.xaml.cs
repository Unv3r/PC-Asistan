using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class InternetPage : UserControl
{
    private readonly DispatcherTimer _ping = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _wifi = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly List<(DateTime t, double? ms)> _samples = new();
    private readonly List<(DateTime start, TimeSpan len)> _outages = new();
    private DateTime? _outStart;
    private IPAddress? _gw;
    private static readonly IPAddress Internet = IPAddress.Parse("1.1.1.1");
    private bool _pinging, _running = true;
    private CancellationTokenSource? _cts;

    public InternetPage()
    {
        InitializeComponent();
        PingChart.Unit = " ms"; PingChart.DateFormat = "HH:mm:ss"; PingChart.MinY = 0;
        PingChart.LineColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
        DnsApply.Visibility = DnsAuto.Visibility = Sys.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        _ping.Tick += async (_, _) => await PingTick();
        _wifi.Tick += async (_, _) => await LoadWifi();
        Loaded += async (_, _) => { _gw = NetHealthService.Gateway(); if (_running) _ping.Start(); _wifi.Start(); await LoadWifi(); };
        Unloaded += (_, _) => { _ping.Stop(); _wifi.Stop(); };
    }

    private async Task LoadWifi()
    {
        var (info, neighbors, note) = await Task.Run(NetHealthService.Wifi);
        if (info == null)
        {
            Signal.Text = "–"; SignalNote.Text = Tr("Wi-Fi'ye bağlı değil (kablolu bağlantı ya da Wi-Fi kapalı).");
            Link.Text = Tr("Kablolu?"); LinkNote.Text = "";
            WifiCard.Visibility = Visibility.Collapsed;
            return;
        }
        Signal.Text = Trf("%{0}", info.Quality);
        Signal.Foreground = (Brush)FindResource(info.Quality >= 70 ? "Good" : info.Quality >= 45 ? "Warn" : "Bad");
        SignalNote.Text = $"{info.Ssid}" + (info.Rssi is int r ? $" · {r} dBm" : "") +
                          (info.Quality < 45 ? Tr(" · Zayıf: modeme yaklaş ya da arada duvar olmasın.") : "");
        Link.Text = $"{info.RxMbps:0} Mbps";
        LinkNote.Text = Trf("{0} · {1}, kanal {2}", info.Standard, info.Band, info.Channel);

        WifiCard.Visibility = Visibility.Visible;
        WifiGrid.ItemsSource = neighbors;
        var advice = new List<string>();
        if (info.Band == "2,4 GHz")
        {
            var same5 = neighbors.Any(n => n.Ssid == info.Ssid && n.Band != "2,4 GHz");
            advice.Add(same5 ? Trf("Modemin 5 GHz yayını da var; ona bağlanırsan ({0} 5G gibi bir adla) hız ve kararlılık artar.", info.Ssid)
                             : Tr("2,4 GHz bandındasın: uzağa iyi ulaşır ama yavaştır ve kalabalıktır. Modemin destekliyorsa 5 GHz'i kullan."));
        }
        int crowd = NetHealthService.Crowding(neighbors, info.Channel);
        if (neighbors.Count > 0)
        {
            advice.Add(crowd == 0 ? Trf("Kanal {0} temiz; çevrede çakışan ağ yok.", info.Channel)
                : Trf("Kanal {0}'de seninle çakışan {1} ağ var.", info.Channel, crowd) + (info.Channel <= 14 ? Trf(" Modem ayarlarından {0}. kanalı seçmek parazitlenmeyi azaltabilir.", BestChannel(neighbors)) : ""));
        }
        if (note != null) advice.Add(note);
        WifiAdvice.Text = string.Join("\n", advice);
    }

    private static int BestChannel(List<WifiNeighbor> n)
    {
        int best = 1, min = int.MaxValue;
        foreach (var ch in new[] { 1, 6, 11 })
        {
            int c = NetHealthService.Crowding(n, ch);
            if (c < min) { min = c; best = ch; }
        }
        return best;
    }

    private async Task PingTick()
    {
        if (_pinging) return;
        _pinging = true;
        try
        {
            var gwTask = NetHealthService.PingAsync(_gw);
            var ms = await NetHealthService.PingAsync(Internet);
            var gw = await gwTask;
            var now = DateTime.Now;
            _samples.Add((now, ms));
            if (_samples.Count > 300) _samples.RemoveAt(0);

            if (ms == null) _outStart ??= now;
            else if (_outStart is DateTime os)
            {
                if ((now - os).TotalSeconds >= 3) _outages.Add((os, now - os));
                _outStart = null;
            }

            var ok = _samples.Where(s => s.ms != null).Select(s => s.ms!.Value).ToList();
            Ping.Text = ms is double m ? $"{m:0} ms" : Tr("Yanıt yok");
            Ping.Foreground = (Brush)FindResource(ms == null ? "Bad" : ms < 40 ? "Good" : ms < 100 ? "Warn" : "Bad");
            if (ok.Count > 1)
            {
                double jitter = ok.Zip(ok.Skip(1), (a, b) => Math.Abs(a - b)).Average();
                PingNote.Text = Trf("Ortalama {0:0} ms · dalgalanma {1:0} ms", ok.Average(), jitter) + (gw is double g ? Trf(" · modem {0:0} ms", g) : _gw != null ? Tr(" · modem yanıt vermiyor") : "");
            }
            double loss = _samples.Count == 0 ? 0 : _samples.Count(s => s.ms == null) * 100.0 / _samples.Count;
            Loss.Text = Trf("%{0:0.#}", loss);
            Loss.Foreground = (Brush)FindResource(loss < 1 ? "Good" : loss < 5 ? "Warn" : "Bad");
            LossNote.Text = _outages.Count == 0 ? Trf("Son {0} ölçümde kopma yok.", _samples.Count)
                : Trf("{0} kopma · son: {1:HH:mm:ss} ({2:0} sn)", _outages.Count, _outages[^1].start, _outages[^1].len.TotalSeconds);

            PingChart.Points = _samples.Where(s => s.ms != null).Select(s => (s.t, s.ms!.Value)).ToList();
            PingChart.MaxY = Math.Max(50, ok.Count > 0 ? ok.Max() * 1.2 : 50);
            PingChart.Refresh();
            if (ms == null && gw != null) PingDetail.Text = Tr("Modeme ulaşılıyor ama internete ulaşılamıyor: sorun modem ya da operatör tarafında.");
            else if (ms == null && gw == null) PingDetail.Text = Tr("Modeme de ulaşılamıyor: Wi-Fi/kablo bağlantısını kontrol et.");
            else if (gw is double g2 && g2 > 30) PingDetail.Text = Trf("Modeme gecikme yüksek ({0:0} ms): Wi-Fi sinyali zayıf ya da ağda yoğun trafik var.", g2);
            else PingDetail.Text = "";
        }
        finally { _pinging = false; }
    }

    private void PingToggle_Click(object sender, RoutedEventArgs e)
    {
        _running = !_running;
        if (_running) _ping.Start(); else _ping.Stop();
        PingBtn.Content = _running ? Tr("Durdur") : Tr("Devam et");
    }

    private List<DnsResult> _dns = new();

    private async void Dns_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        DnsBtn.IsEnabled = false;
        _dns = NetHealthService.DnsCandidates();
        DnsGrid.ItemsSource = null; DnsGrid.ItemsSource = _dns; DnsGrid.Visibility = Visibility.Visible;
        DnsNote.Text = Tr("Ölçülüyor…");
        try
        {
            await NetHealthService.BenchDns(_dns, _ => Dispatcher.BeginInvoke(() => DnsGrid.Items.Refresh()), _cts.Token);
            var ok = _dns.Where(d => d.Median >= 0).OrderBy(d => d.Median).ToList();
            DnsGrid.ItemsSource = ok.Concat(_dns.Where(d => d.Median < 0)).ToList();
            var cur = _dns.Where(d => d.Current && d.Median >= 0).OrderBy(d => d.Median).FirstOrDefault();
            var best = ok.FirstOrDefault();
            if (best == null) DnsNote.Text = Tr("Hiçbir DNS sunucusu yanıt vermedi; internet bağlantını kontrol et.");
            else if (cur == null || best.Current || cur.Median - best.Median < 5)
                DnsNote.Text = Trf("✓ Şu an kullandığın DNS ({0}) zaten iyi; değiştirmeye gerek yok.", cur?.Name ?? best.Name);
            else
                DnsNote.Text = Trf("{0} ({1}) senin bağlantında en hızlısı: {2:0} ms, şu anki DNS'in {3:0} ms. ", best.Name, best.Server, best.Median, cur.Median) +
                               (Sys.IsAdmin ? Tr("Seçip “Seçileni kullan”a basabilirsin.") : Tr("Değiştirmek için Ayarlar > Ağ ve İnternet > (bağlantın) > DNS sunucusu ataması > Düzenle; ya da PC Asistan'ı yönetici olarak başlat."));
        }
        catch (OperationCanceledException) { }
        finally { DnsBtn.IsEnabled = true; _cts = null; }
    }

    private async void DnsApply_Click(object sender, RoutedEventArgs e)
    {
        if (DnsGrid.SelectedItem is not DnsResult d || d.Current) { Sys.Info(Tr("Önce listeden kullanmak istediğin DNS sunucusunu seç.")); return; }
        var pair = NetHealthService.Pair(d.Server);
        if (!Sys.Confirm(Trf("Bağlantının DNS sunucusu {0} ({1}) olarak değiştirilecek. “Otomatiğe döndür” ile geri alabilirsin.\n\nDevam edilsin mi?", d.Name, string.Join(", ", pair)), Tr("DNS değiştir"))) return;
        var err = await Task.Run(() => NetHealthService.SetDns(pair));
        DnsNote.Text = err == null ? Trf("✓ DNS {0} olarak ayarlandı.", d.Name) : Tr("Değiştirilemedi: ") + err;
    }

    private async void DnsAuto_Click(object sender, RoutedEventArgs e)
    {
        var err = await Task.Run(() => NetHealthService.SetDns(Array.Empty<string>()));
        DnsNote.Text = err == null ? Tr("✓ DNS otomatiğe (modem/operatör) döndürüldü.") : Tr("Değiştirilemedi: ") + err;
    }

    private async void Speed_Click(object sender, RoutedEventArgs e)
    {
        SpeedBtn.IsEnabled = false;
        SpeedResult.Text = "";
        try
        {
            var (down, up, ping) = await NetHealthService.SpeedTest(m => Dispatcher.BeginInvoke(() => SpeedNote.Text = m), CancellationToken.None);
            SpeedResult.Text = Trf("↓ {0:0} Mbps   ↑ {1:0} Mbps   ⏱ {2:0} ms", down, up, ping);
            SpeedNote.Text = Trf("{0:HH:mm} itibarıyla. ", DateTime.Now) + (down < 10 ? Tr("Oldukça yavaş: modemi yeniden başlatmayı ya da kabloyla denemeyi düşün.") : down < 50 ? Tr("Günlük kullanım için yeterli.") : Tr("Hızlı bir bağlantı. 👍"));
        }
        catch (Exception ex) { SpeedNote.Text = Tr("Hız testi yapılamadı: ") + ex.Message; }
        finally { SpeedBtn.IsEnabled = true; }
    }
}
