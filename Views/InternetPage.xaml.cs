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
        Loaded += async (_, _) =>
        {
            _gw = NetHealthService.Gateway(); if (_running) _ping.Start(); _wifi.Start();
            LoadConnection();
            LoadBand();
            await LoadWifi();
        };
        Unloaded += (_, _) => { _ping.Stop(); _wifi.Stop(); };
    }

    private PublicInfo? _public;
    private bool _publicLoading;

    /// <summary>Connection details card: adapter, local/public IP, gateway, DNS. Re-run after a DNS change.</summary>
    private async void LoadConnection(bool refreshPublic = false)
    {
        var c = await Task.Run(NetHealthService.Connection);
        var rows = new List<KeyValuePair<string, string>>();
        if (c == null)
            rows.Add(new(Tr("Bağlantı"), Tr("Etkin bir ağ bağlantısı bulunamadı.")));
        else
        {
            rows.Add(new(Tr("Bağdaştırıcı"), $"{c.Type} · {(c.Description.Length > 0 ? c.Description : c.Adapter)}"));
            rows.Add(new(Tr("Yerel IP (IPv4)"), c.Ipv4.Length == 0 ? "–" : $"{c.Ipv4}/{c.Prefix}" + (c.Dhcp ? Tr("  (otomatik, DHCP)") : Tr("  (elle)"))));
            rows.Add(new(Tr("Ağ geçidi (modem)"), c.Gateway.Length == 0 ? "–" : c.Gateway));
            rows.Add(new(Tr("DNS sunucuları"), (c.Dns.Count == 0 ? "–" : string.Join(", ", c.Dns)) +
                                               (c.DnsAutomatic ? Tr("  (otomatik)") : Tr("  (elle ayarlı)"))));
            rows.Add(new(Tr("Bağlantı hızı"), c.SpeedBps <= 0 ? "–" : c.SpeedBps >= 1_000_000_000 ? $"{c.SpeedBps / 1e9:0.#} Gbps" : $"{c.SpeedBps / 1e6:0} Mbps"));
            rows.Add(new(Tr("MAC adresi"), c.Mac));
            if (c.Ipv6.Count > 0) rows.Add(new("IPv6", string.Join(", ", c.Ipv6.Take(2))));
        }
        if (refreshPublic) _public = null;
        rows.Add(new(Tr("Genel IP (internette görünen)"), _public?.Ip ?? Tr("Öğreniliyor…")));
        rows.Add(new(Tr("Operatör"), _public == null ? "…" : _public.Provider));
        rows.Add(new(Tr("Konum (yaklaşık)"), _public == null ? "…" : _public.Place));
        ConnList.ItemsSource = rows;
        if (_public != null || _publicLoading) return;
        _publicLoading = true;
        try { _public = await NetHealthService.Public(); }
        finally { _publicLoading = false; }
        var list = rows.ToList();
        int i = list.FindIndex(r => r.Key == Tr("Genel IP (internette görünen)"));
        list[i] = new(list[i].Key, _public?.Ip ?? Tr("Öğrenilemedi (internet yok?)"));
        list[i + 1] = new(list[i + 1].Key, _public?.Provider ?? "–");
        list[i + 2] = new(list[i + 2].Key, _public?.Place ?? "–");
        ConnList.ItemsSource = list;
    }

    private void ConnRefresh_Click(object sender, RoutedEventArgs e) => LoadConnection(true);

    private void ConnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (ConnList.ItemsSource is not IEnumerable<KeyValuePair<string, string>> rows) return;
        try { Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(r => $"{r.Key}: {r.Value}"))); } catch { }
    }

    /// <summary>After a DNS change: rebuild the list so "(currently used)" moves, keeping measured times.</summary>
    private void AfterDnsChange()
    {
        LoadConnection();
        if (_dns.Count == 0) return;
        var old = _dns.ToDictionary(d => d.Server, d => d);
        _dns = NetHealthService.DnsCandidates();
        foreach (var d in _dns)
            if (old.TryGetValue(d.Server, out var o)) { d.Median = o.Median; d.Failures = o.Failures; }
        var ok = _dns.Where(d => d.Median >= 0).OrderBy(d => d.Median);
        DnsGrid.ItemsSource = ok.Concat(_dns.Where(d => d.Median < 0)).ToList();
    }

    // ---------------- Wi-Fi band ----------------
    private NetHealthService.WifiBand? _band;
    private bool _bandBusy;

    private async void LoadBand()
    {
        _band = await Task.Run(NetHealthService.GetBand);
        if (_band == null) { BandCard.Visibility = Visibility.Collapsed; return; }
        BandCard.Visibility = Visibility.Visible;
        BandNote.Text = Trf("Wi-Fi kartının ({0}) hangi banda bağlanacağı. 5 GHz daha hızlıdır ama duvar ve kat arasından zor geçer; 2,4 GHz uzağa ulaşır ama yavaş ve kalabalıktır.", _band.Description) +
                        (_band.Strict ? Tr(" “Yalnızca” seçeneklerinde kart diğer banttaki ağları hiç görmez.") : "") +
                        (Sys.IsAdmin ? "" : Tr(" Değiştirmek için yönetici modu gerekir."));
        BandButtons.Children.Clear();
        foreach (var mode in new[] { "auto", "24", "5" })
        {
            bool cur = _band.Current == mode;
            var b = new Button
            {
                Content = (cur ? "✓ " : "") + NetHealthService.BandName(mode, _band.Strict), Margin = new Thickness(0, 0, 8, 0),
                IsEnabled = Sys.IsAdmin && !_bandBusy, Tag = mode
            };
            if (cur) b.Style = (Style)FindResource("AccentBtn");
            b.Click += Band_Click;
            BandButtons.Children.Add(b);
        }
    }

    private async void Band_Click(object sender, RoutedEventArgs e)
    {
        if (_band == null || _bandBusy || sender is not Button { Tag: string mode } || mode == _band.Current) return;
        if (_band.Strict && mode != "auto" &&
            !Sys.Confirm(Trf("Wi-Fi kartı “{0}” olarak ayarlanacak. Bağlantı birkaç saniye kopup yeniden kurulur; bu bantta yayın yapmayan ağlara bağlanamazsın. “Otomatik” ile geri alabilirsin.\n\nDevam edilsin mi?",
                NetHealthService.BandName(mode, true)), Tr("Wi-Fi bandı"))) return;
        _bandBusy = true;
        foreach (var c in BandButtons.Children.OfType<Button>()) c.IsEnabled = false;
        BandStatus.Text = Tr("Ayarlanıyor, Wi-Fi yeniden bağlanıyor…");
        var band = _band;
        var err = await Task.Run(() => NetHealthService.SetBand(band, mode));
        if (err != null)
        {
            BandStatus.Text = Tr("Değiştirilemedi: ") + err;
            _bandBusy = false;
            LoadBand();
            return;
        }
        // The adapter restarts; give it time to reconnect before reading everything again
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(1000);
            if (i >= 5 && NetHealthService.Gateway() != null) break;
        }
        _bandBusy = false;
        _gw = NetHealthService.Gateway();
        BandStatus.Text = _gw != null ? Trf("✓ {0} ayarlandı ve yeniden bağlandı.", NetHealthService.BandName(mode, band.Strict))
                                      : Trf("✓ {0} ayarlandı. Henüz bağlanamadı; bu bantta ağın yoksa “Otomatik”e döndür.", NetHealthService.BandName(mode, band.Strict));
        RefreshAll();
    }

    private void RefreshAll()
    {
        _gw = NetHealthService.Gateway();
        LoadConnection(true);
        if (!_bandBusy) LoadBand();
        _ = RescanWifi();
    }

    private async Task RescanWifi()
    {
        WifiRefresh.IsEnabled = false;
        try
        {
            await Task.Run(NetHealthService.Rescan);
            await LoadWifi();          // current connection right away
            await Task.Delay(4000);   // the scan takes a few seconds
            await LoadWifi();
        }
        finally { WifiRefresh.IsEnabled = true; }
    }

    private void RefreshAll_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private async void WifiRefresh_Click(object sender, RoutedEventArgs e) => await RescanWifi();

    private WifiInfo? _lastWifi;

    private async Task LoadWifi()
    {
        var (info, neighbors, note) = await Task.Run(NetHealthService.Wifi);
        _lastWifi = info;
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
        if (err == null) AfterDnsChange();
    }

    private async void DnsAuto_Click(object sender, RoutedEventArgs e)
    {
        var err = await Task.Run(() => NetHealthService.SetDns(Array.Empty<string>()));
        DnsNote.Text = err == null ? Tr("✓ DNS otomatiğe (modem/operatör) döndürüldü.") : Tr("Değiştirilemedi: ") + err;
        if (err == null) AfterDnsChange();
    }

    private static readonly Color DownColor = Color.FromRgb(0x3D, 0xD6, 0x8C), UpColor = Color.FromRgb(0xBA, 0x8C, 0xFF),
                                  PingColor = Color.FromRgb(0xF5, 0xB8, 0x3D);

    private async void Speed_Click(object sender, RoutedEventArgs e)
    {
        SpeedBtn.IsEnabled = false;
        SpeedResult.Text = "";
        DownVal.Text = UpVal.Text = PingVal.Text = "–";
        Gauge.Unit = "ms";
        Gauge.Reset(Tr("Gecikme ölçülüyor"), PingColor);
        string phase = "";
        void Live(string p, double v) => Dispatcher.BeginInvoke(() =>
        {
            if (p != phase)
            {
                phase = p;
                if (p == "down") { Gauge.Unit = "Mbps"; Gauge.Reset(Tr("İndiriliyor"), DownColor); }
                else if (p == "up") { Gauge.Unit = "Mbps"; Gauge.Reset(Tr("Yükleniyor"), UpColor); }
            }
            Gauge.AnimateTo(v);
            var text = v < 10 ? v.ToString("0.0") : v.ToString("0");
            if (p == "ping") PingVal.Text = v.ToString("0");
            else if (p == "down") DownVal.Text = text;
            else if (p == "up") UpVal.Text = text;
        });
        try
        {
            var (down, up, ping) = await NetHealthService.SpeedTest(m => Dispatcher.BeginInvoke(() => SpeedNote.Text = m), CancellationToken.None, Live);
            await Dispatcher.InvokeAsync(() => { });   // let the last live updates land first
            var conn = NetHealthService.Connection();
            NetQualityService.AddSpeed(down, up, ping, conn == null ? "" : conn.Type == "Wi-Fi" && _lastWifi != null ? $"Wi-Fi {_lastWifi.Band} ch{_lastWifi.Channel}" : conn.Type);
            DownVal.Text = down.ToString(down < 10 ? "0.0" : "0");
            UpVal.Text = up.ToString(up < 10 ? "0.0" : "0");
            PingVal.Text = ping.ToString("0");
            Gauge.Unit = "Mbps";
            Gauge.SetCaption(Tr("İndirme"), DownColor);
            Gauge.AnimateTo(down);
            SpeedNote.Text = Trf("{0:HH:mm} itibarıyla. ", DateTime.Now) + (down < 10 ? Tr("Oldukça yavaş: modemi yeniden başlatmayı ya da kabloyla denemeyi düşün.") : down < 50 ? Tr("Günlük kullanım için yeterli.") : Tr("Hızlı bir bağlantı. 👍"));
        }
        catch (Exception ex) { SpeedNote.Text = Tr("Hız testi yapılamadı: ") + ex.Message; Gauge.Reset("", PingColor); }
        finally { SpeedBtn.IsEnabled = true; }
    }
}
