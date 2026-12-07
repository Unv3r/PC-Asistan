using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Connection quality over time: uptime, drops and their likely cause, a day × hour heat map, latency chart, speed test history.</summary>
public class NetHistoryPage : UserControl
{
    private int _days = 1;
    private readonly TextBlock _uptime = new(), _uptimeNote = new(), _drops = new(), _dropsNote = new(), _avg = new(), _avgNote = new(), _worst = new(), _worstNote = new();
    private readonly HeatMap _heat = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly LineChart _chart = new() { Height = 180, Margin = new Thickness(0, 8, 0, 0) };
    private readonly DataGrid _outGrid = Ui.Grid(280, (Tr("Ne zaman"), nameof(NetOutage.StartText), 190), (Tr("Süre"), nameof(NetOutage.LengthText), 110), (Tr("Muhtemel sebep"), nameof(NetOutage.CauseText), 0));
    private readonly TextBlock _outNote = Ui.Muted();
    private readonly BarChart _speedChart = new() { Height = 150, Margin = new Thickness(0, 8, 0, 0) };
    private readonly DataGrid _speedGrid = Ui.Grid(220, (Tr("Ne zaman"), nameof(SpeedRecord.TimeText), 170), (Tr("İndirme"), nameof(SpeedRecord.DownText), 110),
        (Tr("Yükleme"), nameof(SpeedRecord.UpText), 110), (Tr("Gecikme"), nameof(SpeedRecord.PingText), 90), (Tr("Bağlantı"), nameof(SpeedRecord.Link), 0));
    private readonly TextBlock _speedNote = Ui.Muted();
    private readonly ToggleButton _record = new();
    private readonly List<ToggleButton> _ranges = new();
    private readonly TextBlock _status = Ui.Muted();
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromSeconds(2) };

    public NetHistoryPage()
    {
        var report = Ui.Btn(Tr("Rapor kaydet"), (_, _) => SaveReport(), right: 0);
        report.ToolTip = Tr("Kopmaları ve hız testlerini bir metin dosyasına yazar; operatöre şikâyette kullanabilirsin.");
        var root = Ui.Page(Tr("Bağlantı Geçmişi"),
            Tr("PC Asistan açıkken internet bağlantını arka planda 10 saniyede bir yoklar: ne zaman koptu, ne kadar sürdü, sorun evde mi hatta mı. Veriler yalnızca bu bilgisayarda tutulur (90 gün)."),
            out var scroll, report);

        // range + recording switch
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _record.Content = AppSettings.Current.NetHistoryEnabled ? Tr("Kayıt açık") : Tr("Kayıt kapalı");
        _record.IsChecked = AppSettings.Current.NetHistoryEnabled;
        _record.ToolTip = Tr("Arka planda bağlantı kalitesini kaydet (çok az kaynak kullanır)");
        _record.Click += (_, _) =>
        {
            bool on = _record.IsChecked == true;
            AppSettings.Current.NetHistoryEnabled = on; AppSettings.Current.Save();
            if (on) NetQualityService.Start(); else NetQualityService.Stop();
            _record.Content = on ? Tr("Kayıt açık") : Tr("Kayıt kapalı");
        };
        DockPanel.SetDock(_record, Dock.Right);
        bar.Children.Add(_record);
        var ranges = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (d, label) in new[] { (1, Tr("Son 24 saat")), (7, Tr("Son 7 gün")), (30, Tr("Son 30 gün")) })
        {
            var t = new ToggleButton { Content = label, Margin = new Thickness(0, 0, 6, 0), IsChecked = d == _days, Tag = d };
            t.Click += (_, _) => { _days = (int)t.Tag; foreach (var x in _ranges) x.IsChecked = x == t; Load(); };
            _ranges.Add(t);
            ranges.Children.Add(t);
        }
        bar.Children.Add(ranges);
        root.Children.Add(bar);
        root.Children.Add(_status);

        var tiles = new UniformGrid { Columns = 4 };
        tiles.Children.Add(Ui.Tile(Tr("BAĞLI KALMA"), _uptime, _uptimeNote, "#3DD68C"));
        tiles.Children.Add(Ui.Tile(Tr("KOPMA"), _drops, _dropsNote, "#F25F5C"));
        tiles.Children.Add(Ui.Tile(Tr("ORTALAMA GECİKME"), _avg, _avgNote, "#4F8CFF"));
        tiles.Children.Add(Ui.Tile(Tr("EN KÖTÜ SAAT"), _worst, _worstNote, "#F5B83D"));
        root.Children.Add(tiles);

        root.Children.Add(Ui.Card(Tr("GÜN VE SAATE GÖRE KALİTE"), _heat, Legend(),
            Tr("Her kare bir saat. Yeşil sorunsuz, sarı gecikmeli, kırmızı kopmalı; gri o saatte ölçüm yok (bilgisayar kapalıydı). Üzerine gelince ayrıntı görünür.")));
        _chart.Unit = " ms"; _chart.MinY = 0; _chart.LineColor = Color.FromRgb(0x4F, 0x8C, 0xFF);
        root.Children.Add(Ui.Card(Tr("GECİKME"), _chart));
        var outBox = new StackPanel { Children = { _outNote, _outGrid } };
        _outNote.Margin = new Thickness(0, 6, 0, 8);
        root.Children.Add(Ui.Card(Tr("KOPMALAR"), outBox));
        _speedChart.BarColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
        _speedChart.Format = v => v.ToString("0");
        _speedNote.Margin = new Thickness(0, 6, 0, 0);
        root.Children.Add(Ui.Card(Tr("HIZ TESTİ GEÇMİŞİ (İNDİRME, Mbps)"), new StackPanel { Children = { _speedNote, _speedChart, _speedGrid } }));

        Content = scroll;
        _debounce.Tick += (_, _) => { _debounce.Stop(); Load(); };
        void OnChanged() => Dispatcher.BeginInvoke(() => { if (IsLoaded) { _debounce.Stop(); _debounce.Start(); } });
        Loaded += (_, _) => { NetQualityService.Changed += OnChanged; Load(); };
        Unloaded += (_, _) => { NetQualityService.Changed -= OnChanged; _debounce.Stop(); };
    }

    private static UIElement Legend()
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (s, t) in new[] { (0.0, Tr("İyi")), (0.5, Tr("Gecikmeli")), (1.0, Tr("Kopma")) })
        {
            sp.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(HeatMap.ScoreColor(s)), Margin = new Thickness(10, 0, 5, 0) });
            sp.Children.Add(new TextBlock { Text = t, Style = Ui.St("Muted"), VerticalAlignment = VerticalAlignment.Center });
        }
        return sp;
    }

    /// <summary>0 good … 1 bad, from loss and latency.</summary>
    private static double Score(int sent, int lost, double avg)
    {
        if (sent == 0) return 0;
        double loss = lost * 100.0 / sent;
        double sl = loss <= 0 ? 0 : Math.Min(1, 0.5 + loss / 10);   // any loss is at least "yellow"
        double sa = avg <= 30 ? 0 : Math.Min(0.8, (avg - 30) / 120);
        return Math.Max(sl, sa);
    }

    private async void Load()
    {
        var to = DateTime.Now;
        var from = _days == 1 ? to.AddHours(-24) : to.Date.AddDays(-_days + 1);
        var heatFrom = to.Date.AddDays(-(Math.Max(7, _days) - 1));
        var (mins, heatMins, outs, speeds) = await Task.Run(() =>
            (NetQualityService.Minutes(from, to), NetQualityService.Minutes(heatFrom, to), NetQualityService.Outages(from), NetQualityService.Speeds()));

        _status.Text = !AppSettings.Current.NetHistoryEnabled ? Tr("Kayıt kapalı: yeni ölçüm yapılmıyor.") :
            mins.Count == 0 ? Tr("Henüz kayıt yok. PC Asistan açık kaldıkça (tepside de olur) veriler birikir; ilk sonuçlar birkaç dakika içinde görünür.") : "";
        _status.Visibility = _status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // tiles
        int sent = mins.Sum(m => m.Sent), lost = mins.Sum(m => m.Lost);
        double downSec = outs.Sum(o => o.Seconds);
        double measuredSec = sent * 10.0;
        _uptime.Text = sent == 0 ? "–" : Trf("%{0:0.##}", Math.Max(0, 100 - lost * 100.0 / sent));
        _uptime.Foreground = Ui.Br(sent == 0 ? "TextPrimary" : lost * 100.0 / sent < 0.5 ? "Good" : lost * 100.0 / sent < 2 ? "Warn" : "Bad");
        _uptimeNote.Text = sent == 0 ? "" : measuredSec < 3600 ? Trf("{0:0} dakika ölçüldü", Math.Max(1, measuredSec / 60)) : Trf("{0:0.#} saat ölçüldü", measuredSec / 3600);
        _drops.Text = outs.Count.ToString();
        _drops.Foreground = Ui.Br(outs.Count == 0 ? "Good" : outs.Count < 5 ? "Warn" : "Bad");
        _dropsNote.Text = outs.Count == 0 ? Tr("Kopma yok") : Trf("toplam {0}", new NetOutage(DateTime.Now, downSec, OutageCause.Provider).LengthText);
        var okMins = mins.Where(m => m.Sent > m.Lost).ToList();
        double avg = okMins.Count == 0 ? 0 : okMins.Sum(m => m.AvgMs * (m.Sent - m.Lost)) / okMins.Sum(m => m.Sent - m.Lost);
        _avg.Text = okMins.Count == 0 ? "–" : $"{avg:0} ms";
        _avg.Foreground = Ui.Br(okMins.Count == 0 ? "TextPrimary" : avg < 40 ? "Good" : avg < 100 ? "Warn" : "Bad");
        _avgNote.Text = okMins.Count == 0 ? "" : Trf("en yüksek {0:0} ms", okMins.Max(m => m.MaxMs));
        var byHour = mins.GroupBy(m => m.Time.Hour).Select(g => (h: g.Key, s: Score(g.Sum(x => x.Sent), g.Sum(x => x.Lost),
            g.Where(x => x.Sent > x.Lost).Select(x => x.AvgMs).DefaultIfEmpty(0).Average()), n: g.Sum(x => x.Sent))).Where(x => x.n >= 30).ToList();
        var worst = byHour.OrderByDescending(x => x.s).FirstOrDefault();
        _worst.Text = byHour.Count == 0 ? "–" : $"{worst.h:00}:00";
        _worstNote.Text = byHour.Count == 0 ? Tr("Yeterli veri yok") : worst.s < 0.15 ? Tr("Hiçbir saat belirgin kötü değil") : Trf("{0:00}:00–{1:00}:00 arası en sorunlu", worst.h, (worst.h + 1) % 24);

        // heat map: newest day on top
        var rows = new List<(string, double?[], string[])>();
        for (var d = to.Date; d >= heatFrom.Date; d = d.AddDays(-1))
        {
            var cells = new double?[24]; var tips = new string[24];
            var dayMins = heatMins.Where(m => m.Time.Date == d).ToList();
            for (int h = 0; h < 24; h++)
            {
                var hm = dayMins.Where(m => m.Time.Hour == h).ToList();
                int s = hm.Sum(m => m.Sent), l = hm.Sum(m => m.Lost);
                if (s == 0) { tips[h] = Tr("Ölçüm yok"); continue; }
                var okm = hm.Where(m => m.Sent > m.Lost).ToList();
                double a = okm.Count == 0 ? 0 : okm.Average(m => m.AvgMs);
                cells[h] = Score(s, l, a);
                tips[h] = Trf("Ortalama {0:0} ms · kayıp %{1:0.#} · {2} ölçüm", a, l * 100.0 / s, s);
            }
            rows.Add((d.ToString("dd MMM ddd", Loc.Culture), cells, tips));
        }
        _heat.Rows = rows; _heat.Refresh();

        // latency chart: per minute for a day, per hour for longer ranges
        var pts = _days == 1
            ? okMins.Select(m => (m.Time, m.AvgMs)).ToList()
            : okMins.GroupBy(m => new DateTime(m.Time.Year, m.Time.Month, m.Time.Day, m.Time.Hour, 0, 0)).Select(g => (g.Key, g.Average(x => x.AvgMs))).ToList();
        _chart.DateFormat = _days == 1 ? "HH:mm" : "dd MMM";
        _chart.Points = pts;
        _chart.MaxY = Math.Max(50, pts.Count > 0 ? pts.Max(p => p.Item2) * 1.15 : 50);
        _chart.Refresh();

        // drops
        _outGrid.ItemsSource = outs;
        _outGrid.Visibility = outs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (outs.Count == 0) _outNote.Text = mins.Count == 0 ? "" : Tr("✓ Bu dönemde kopma kaydedilmedi.");
        else
        {
            var home = outs.Count(o => o.Cause == OutageCause.HomeNetwork);
            var isp = outs.Count(o => o.Cause == OutageCause.Provider);
            var none = outs.Count(o => o.Cause == OutageCause.NoConnection);
            _outNote.Text = Trf("{0} kopmanın {1} tanesinde modeme de ulaşılamadı (Wi-Fi / modem sorunu), {2} tanesinde modem çalışıyordu ama internet yoktu (hat / operatör sorunu), {3} tanesinde bilgisayar ağa hiç bağlı değildi.", outs.Count, home, isp, none) +
                            (home > isp ? Tr(" Çoğunluk ev tarafında: Wi-Fi sinyali ya da modem. Sorun Giderici sayfası ayrıntı verir.") : isp > home ? Tr(" Çoğunluk hat tarafında: bu raporu operatöre gösterebilirsin.") : "");
        }

        // speed tests (oldest → newest)
        var sp = speeds.Where(s => s.Time >= from).ToList();
        if (sp.Count == 0) sp = speeds.TakeLast(20).ToList();
        _speedChart.Items = sp.TakeLast(30).Select(s => (s.Time.ToString(_days == 1 ? "HH:mm" : "dd.MM", Loc.Culture), s.Down)).ToList();
        _speedChart.LabelEvery = Math.Max(1, _speedChart.Items.Count / 10);
        _speedChart.Refresh();
        _speedChart.Visibility = sp.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _speedGrid.ItemsSource = sp.AsEnumerable().Reverse().ToList();
        _speedGrid.Visibility = sp.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _speedNote.Text = sp.Count == 0 ? Tr("Henüz hız testi yok. İnternet ve Wi-Fi sayfasında yaptığın her hız testi burada saklanır.")
            : Trf("{0} test · ortalama indirme {1:0} Mbps, en iyi {2:0}, en kötü {3:0} Mbps", sp.Count, sp.Average(s => s.Down), sp.Max(s => s.Down), sp.Min(s => s.Down));
    }

    private void SaveReport()
    {
        var dlg = new SaveFileDialog
        {
            FileName = Trf("Baglanti-raporu-{0:yyyy-MM-dd}.txt", DateTime.Now), Filter = Tr("Metin dosyası") + " (*.txt)|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (dlg.ShowDialog() != true) return;
        var from = DateTime.Now.AddDays(-30);
        var mins = NetQualityService.Minutes(from, DateTime.Now);
        var outs = NetQualityService.Outages(from);
        var speeds = NetQualityService.Speeds().Where(s => s.Time >= from).ToList();
        var c = NetHealthService.Connection();
        int sent = mins.Sum(m => m.Sent), lost = mins.Sum(m => m.Lost);
        var sb = new StringBuilder();
        sb.AppendLine(Tr("İNTERNET BAĞLANTI RAPORU (son 30 gün)"));
        sb.AppendLine(Trf("Oluşturulma: {0:dd.MM.yyyy HH:mm} · PC Asistan", DateTime.Now));
        if (c != null) sb.AppendLine(Trf("Bağlantı: {0} · {1} · ağ geçidi {2}", c.Type, c.Description, c.Gateway));
        sb.AppendLine();
        sb.AppendLine(Trf("Ölçüm: {0:0.#} saat boyunca 10 saniyede bir 1.1.1.1 / 8.8.8.8 adreslerine ping.", sent * 10.0 / 3600));
        if (sent > 0) sb.AppendLine(Trf("Yanıtsız ölçüm oranı: %{0:0.##}", lost * 100.0 / sent));
        sb.AppendLine(Trf("Kopma sayısı: {0} (toplam {1})", outs.Count, new NetOutage(DateTime.Now, outs.Sum(o => o.Seconds), OutageCause.Provider).LengthText));
        sb.AppendLine(Trf("  · Modem çalışırken internetin olmadığı (hat/operatör): {0}", outs.Count(o => o.Cause == OutageCause.Provider)));
        sb.AppendLine(Trf("  · Modeme ulaşılamayan (ev ağı/Wi-Fi): {0}", outs.Count(o => o.Cause == OutageCause.HomeNetwork)));
        sb.AppendLine();
        sb.AppendLine(Tr("KOPMALAR"));
        foreach (var o in outs.OrderBy(o => o.Start)) sb.AppendLine($"  {o.Start:dd.MM.yyyy HH:mm:ss}  {o.LengthText,-12}  {o.CauseText}");
        if (outs.Count == 0) sb.AppendLine("  –");
        sb.AppendLine();
        sb.AppendLine(Tr("HIZ TESTLERİ (Cloudflare)"));
        foreach (var s in speeds) sb.AppendLine($"  {s.Time:dd.MM.yyyy HH:mm}  ↓ {s.Down,7:0.0} Mbps  ↑ {s.Up,7:0.0} Mbps  {s.Ping,4:0} ms  {s.Link}");
        if (speeds.Count == 0) sb.AppendLine("  –");
        try { File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true)); Sys.Info(Trf("Rapor kaydedildi:\n{0}", dlg.FileName)); }
        catch (Exception ex) { Sys.Info(ex.Message); }
    }
}
