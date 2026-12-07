using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Hardware health at a glance: disks (SMART), battery, devices with problems, hardware errors, temperatures, memory test.</summary>
public class HwHealthPage : UserControl
{
    private readonly RingGauge _score = new() { Caption = Tr("Genel durum"), HighIsGood = true, Warn = 80, Bad = 60, Diameter = 130 };
    private readonly TextBlock _verdictTitle = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _verdictList = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel _disks = new();
    private readonly StackPanel _battery = new();
    private readonly Border _batteryCard;
    private readonly StackPanel _devices = new();
    private readonly UniformGrid _events = new() { Columns = 5 };
    private readonly StackPanel _temps = new();
    private readonly StackPanel _mem = new();
    private readonly Button _refresh;
    private bool _loading;

    private static Brush B(string k) => Ui.Br(k);

    public HwHealthPage()
    {
        _refresh = Ui.Btn(Tr("Yenile"), async (_, _) => await Load(), right: 0);
        var root = Ui.Page(Tr("Donanım Sağlığı"),
            Tr("Disklerin kalan ömrü ve hataları, pil, sorunlu aygıtlar, son 30 günün donanım hataları ve sıcaklıklar tek sayfada. Bir parça bozulmaya başlamışsa önceden haber verir."),
            out var scroll, _refresh);

        var top = new DockPanel();
        DockPanel.SetDock(_score, Dock.Left);
        _score.Margin = new Thickness(0, 4, 24, 0);
        _score.Empty = true;
        top.Children.Add(_score);
        top.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _verdictTitle, _verdictList } });
        root.Children.Add(new Border { Style = Ui.St("Card"), Child = top });

        root.Children.Add(Ui.Card(Tr("DİSKLER"), _disks));
        _batteryCard = Ui.Card(Tr("PİL"), _battery, Ui.Btn(Tr("Pil sayfası"), (_, _) => Go("battery"), right: 0));
        root.Children.Add(_batteryCard);

        var devBtns = Ui.Row(
            Ui.Btn(Tr("Aygıtları yeniden tara"), async (s, _) => await ScanDevices((Button)s), right: 8),
            Ui.Btn(Tr("Aygıt Yöneticisi"), (_, _) => HwHealthService.OpenDeviceManager(), right: 0));
        root.Children.Add(Ui.Card(Tr("SORUNLU AYGITLAR"), _devices, devBtns));

        root.Children.Add(Ui.Card(Tr("SON 30 GÜNDE"), _events, Ui.Btn(Tr("Sorun Geçmişi"), (_, _) => Go("problems"), right: 0),
            Tr("Windows'un olay günlüklerine yazdığı donanımla ilgili hatalar. Hepsi sıfırsa harika; arada bir görülen tek bir olay genelde önemsizdir.")));
        root.Children.Add(Ui.Card(Tr("SICAKLIKLAR (SON 7 GÜN)"), _temps, Ui.Btn(Tr("Canlı sıcaklıklar"), (_, _) => Go("sensors"), right: 0)));
        root.Children.Add(Ui.Card(Tr("BELLEK (RAM) TESTİ"), _mem));

        Content = scroll;
        Loaded += async (_, _) => { if (_disks.Children.Count == 0) await Load(); };
    }

    private static void Go(string page)
    {
        if (Application.Current.MainWindow is MainWindow mw) mw.Open(page);
    }

    private static Brush StateBrush(HopState s) => s switch
    {
        HopState.Bad => B("Bad"), HopState.Warn => B("Warn"), HopState.Ok => B("Good"), _ => B("TextSecondary")
    };

    private async Task Load()
    {
        if (_loading) return;
        _loading = true;
        _refresh.IsEnabled = false;
        _verdictTitle.Text = Tr("Kontrol ediliyor…");
        _verdictList.Children.Clear();
        try
        {
            var (disks, bat, devs, ev, mins) = await Task.Run(() => (HwHealthService.Disks(), HwHealthService.Battery(), HwHealthService.Devices(),
                HwHealthService.Events(30), PerfService.Minutes(DateTime.Now.AddDays(-7), DateTime.Now)));
            Show(disks, bat, devs, ev, mins);
        }
        catch (Exception ex) { _verdictTitle.Text = ex.Message; }
        finally { _loading = false; _refresh.IsEnabled = true; }
    }

    private void Show(List<DiskHealth> disks, BatterySummary? bat, List<DeviceProblem> devs, HwEvents ev, List<PerfMinute> mins)
    {
        // ---- findings and score
        var issues = new List<(HopState s, string text)>();
        foreach (var d in disks)
        {
            if (d.State == HopState.Bad) issues.Add((HopState.Bad, Trf("{0}: disk hata bildiriyor ya da ömrü bitmek üzere. Önemli dosyalarını hemen yedekle.", d.Name)));
            else if (d.State == HopState.Warn) issues.Add((HopState.Warn, d.Temp >= 65 ? Trf("{0} çok ısınıyor ({1:0} °C).", d.Name, d.Temp) : Trf("{0}: ömrünün çoğunu kullanmış; yedeklerini düzenli al.", d.Name)));
        }
        if (bat != null && bat.Health < 60) issues.Add((HopState.Bad, Trf("Pil orijinal kapasitesinin yalnızca %{0:0}'ini tutuyor; değiştirme zamanı yaklaşıyor.", bat.Health)));
        else if (bat != null && bat.Health < 80) issues.Add((HopState.Warn, Trf("Pil yıpranmış: orijinal kapasitenin %{0:0}'i.", bat.Health)));
        if (devs.Count > 0) issues.Add((HopState.Warn, Trf("{0} aygıtta sürücü sorunu var.", devs.Count)));
        if (ev.BlueScreens > 0) issues.Add((ev.BlueScreens > 2 ? HopState.Bad : HopState.Warn, Trf("Son 30 günde {0} mavi ekran.", ev.BlueScreens)));
        if (ev.DiskErrors > 0) issues.Add((ev.DiskErrors > 5 ? HopState.Bad : HopState.Warn, Trf("Son 30 günde {0} disk hatası kaydı.", ev.DiskErrors)));
        if (ev.Whea > 3) issues.Add((HopState.Warn, Trf("Son 30 günde {0} donanım hatası (WHEA) kaydı.", ev.Whea)));
        if (ev.Shutdowns > 3) issues.Add((HopState.Warn, Trf("Son 30 günde {0} kez beklenmedik şekilde kapandı.", ev.Shutdowns)));
        if (ev.MemTestOk == false) issues.Add((HopState.Bad, Tr("Son bellek testi hata buldu: RAM arızalı olabilir.")));
        var hot = mins.Where(m => m.Temp != null).Select(m => m.Temp!.Value).DefaultIfEmpty(0).Max();
        if (hot >= 95) issues.Add((HopState.Warn, Trf("İşlemci son 7 günde {0:0} °C'ye kadar ısındı.", hot)));

        double score = 100 - issues.Sum(i => i.s == HopState.Bad ? 30 : 10);
        score = Math.Clamp(score, 5, 100);
        _score.AnimateTo(score, $"{score:0}", Tr("/ 100"));
        var col = issues.Any(i => i.s == HopState.Bad) ? "Bad" : issues.Count > 0 ? "Warn" : "Good";
        _verdictTitle.Foreground = B(col);
        _verdictTitle.Text = issues.Count == 0 ? Tr("✓ Donanım sağlıklı görünüyor") : issues.Any(i => i.s == HopState.Bad) ? Tr("Dikkat edilmesi gereken bir sorun var") : Tr("Küçük sorunlar var");
        _verdictList.Children.Clear();
        if (issues.Count == 0) _verdictList.Children.Add(Ui.Muted(Tr("Diskler, pil ve aygıtlar sorun bildirmiyor; son 30 günde ciddi bir donanım hatası kaydı yok.")));
        foreach (var (s, text) in issues.OrderByDescending(i => i.s))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            row.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = StateBrush(s), Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top });
            row.Children.Add(new TextBlock { Text = text, Foreground = B("TextPrimary"), TextWrapping = TextWrapping.Wrap });
            _verdictList.Children.Add(row);
        }

        // ---- disks
        _disks.Children.Clear();
        if (disks.Count == 0) _disks.Children.Add(Ui.Muted(Tr("Disk bilgisi okunamadı.")));
        if (disks.Any(d => !d.CountersRead) && !Sys.IsAdmin)
        {
            var n = Ui.Muted(Tr("Kalan ömür, sıcaklık ve hata sayıları için yönetici modu gerekir (sol alttaki “Yönetici olarak aç”)."));
            n.Margin = new Thickness(0, 6, 0, 0);
            _disks.Children.Add(n);
        }
        for (int i = 0; i < disks.Count; i++) _disks.Children.Add(DiskRow(disks[i], i < disks.Count - 1));

        // ---- battery
        _battery.Children.Clear();
        _batteryCard.Visibility = bat == null ? Visibility.Collapsed : Visibility.Visible;
        if (bat != null)
        {
            var s = bat.Health >= 80 ? HopState.Ok : bat.Health >= 60 ? HopState.Warn : HopState.Bad;
            _battery.Children.Add(Bar(Tr("Kapasite"), bat.Health, Trf("%{0:0}", bat.Health), s,
                (bat.Health >= 80 ? Tr("İyi durumda.") : bat.Health >= 60 ? Tr("Yıpranmış ama kullanılabilir.") : Tr("Ciddi şekilde yıpranmış.")) +
                (bat.Cycles > 0 ? " " + Trf("{0} şarj döngüsü.", bat.Cycles) : "")));
        }

        // ---- devices
        _devices.Children.Clear();
        if (devs.Count == 0)
        {
            var ok = Ui.Muted(Tr("✓ Tüm aygıtlar düzgün çalışıyor.")); ok.Margin = new Thickness(0, 8, 0, 0);
            _devices.Children.Add(ok);
        }
        else
        {
            var note = Ui.Muted(Tr("Bu aygıtlar Aygıt Yöneticisi'nde sarı işaretli. Önce “Yeniden başlat”ı dene; düzelmezse üreticinin sitesinden sürücüyü kur.") +
                                (Sys.IsAdmin ? "" : " " + Tr("Yeniden başlatma ve tarama yönetici modu ister.")));
            note.Margin = new Thickness(0, 6, 0, 4);
            _devices.Children.Add(note);
            foreach (var d in devs)
            {
                var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var b = new Button { Content = Tr("Yeniden başlat"), IsEnabled = Sys.IsAdmin, VerticalAlignment = VerticalAlignment.Center };
                b.Click += async (_, _) =>
                {
                    b.IsEnabled = false;
                    var err = await Task.Run(() => HwHealthService.RestartDevice(d));
                    if (err != null) Sys.Info(err);
                    await Load();
                };
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
                row.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 18, Foreground = B("Warn"), Width = 32, VerticalAlignment = VerticalAlignment.Center });
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = d.Name, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
                sp.Children.Add(Ui.Muted((d.Class.Length > 0 ? d.Class + " · " : "") + d.CodeText));
                row.Children.Add(sp);
                _devices.Children.Add(row);
            }
        }

        // ---- events
        _events.Children.Clear();
        _events.Children.Add(EventTile(Tr("Mavi ekran"), ev.BlueScreens, 1, 3));
        _events.Children.Add(EventTile(Tr("Disk hatası"), ev.DiskErrors, 1, 6));
        _events.Children.Add(EventTile(Tr("Donanım hatası"), ev.Whea, 4, 20));
        _events.Children.Add(EventTile(Tr("Beklenmedik kapanma"), ev.Shutdowns, 2, 6));
        _events.Children.Add(EventTile(Tr("Ekran sürücüsü sıfırlandı"), ev.DisplayResets, 3, 10, last: true));

        // ---- temperatures
        _temps.Children.Clear();
        var tm = mins.Where(m => m.Temp != null).ToList();
        if (tm.Count == 0)
            _temps.Children.Add(Ui.Muted(AppSettings.Current.PerfHistoryEnabled ? Tr("Henüz sıcaklık kaydı yok (ya da bu bilgisayar sıcaklığı Windows'a bildirmiyor). Performans kaydı açık kaldıkça burada özet görünür.")
                : Tr("Performans kaydı kapalı; Performans Geçmişi sayfasından açabilirsin.")));
        else
        {
            double avg = tm.Average(m => m.Temp!.Value), max = tm.Max(m => m.Temp!.Value);
            var maxAt = tm.MaxBy(m => m.Temp!.Value)!;
            var s = max >= 95 ? HopState.Bad : max >= 85 ? HopState.Warn : HopState.Ok;
            _temps.Children.Add(Bar(Tr("İşlemci"), Math.Min(100, max), $"{max:0} °C", s,
                Trf("Ortalama {0:0} °C, en yüksek {1:0} °C ({2}).", avg, max, maxAt.Time.ToString("dd MMM HH:mm", Loc.Culture)) + " " +
                (s == HopState.Ok ? Tr("Normal.") : Tr("Yüksek: fan çıkışlarını temizle, dizüstüyü sert bir yüzeye koy; oyunda kısa süreli 90 °C üstü çoğu dizüstüde normaldir."))));
        }
        foreach (var d in disks.Where(d => d.Temp != null))
            _temps.Children.Add(Bar(d.Name, Math.Min(100, d.Temp!.Value * 100 / 80), $"{d.Temp:0} °C", d.Temp >= 65 ? HopState.Warn : HopState.Ok,
                d.TempMax is double mx ? Trf("Şimdiye kadarki en yüksek: {0:0} °C", mx) : ""));

        // ---- memory test
        _mem.Children.Clear();
        var mrow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var mb = new Button { Content = Tr("Bellek testini başlat"), VerticalAlignment = VerticalAlignment.Center };
        mb.Click += (_, _) => HwHealthService.MemoryTest();
        DockPanel.SetDock(mb, Dock.Right);
        mrow.Children.Add(mb);
        mrow.Children.Add(Ui.Muted(
            (ev.LastMemTest is DateTime at
                ? (ev.MemTestOk == true ? Trf("✓ Son test {0}: hata bulunmadı.", at.ToString("dd MMM yyyy", Loc.Culture)) : Trf("✗ Son test {0}: bellek hatası bulundu!", at.ToString("dd MMM yyyy", Loc.Culture)))
                : Tr("Bu bilgisayarda hiç bellek testi yapılmamış.")) + " " +
            Tr("Rastgele donmalar ve mavi ekranlar arızalı RAM'den olabilir. Windows Bellek Tanılama yeniden başlatınca 10–20 dakika test eder; açılan pencerede “şimdi” ya da “bir dahaki açılışta” seçebilirsin.")));
        _mem.Children.Add(mrow);
    }

    private UIElement DiskRow(DiskHealth d, bool sep)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
        var head = new DockPanel();
        var state = d.State;
        var badge = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 2, 10, 3), VerticalAlignment = VerticalAlignment.Center,
            Background = StateBrush(state), Child = new TextBlock
            {
                Text = state switch { HopState.Bad => Tr("Sorunlu"), HopState.Warn => Tr("Dikkat"), HopState.Ok => Tr("Sağlıklı"), _ => Tr("Bilinmiyor") },
                Foreground = Brushes.Black, FontWeight = FontWeights.SemiBold, FontSize = 12
            }
        };
        DockPanel.SetDock(badge, Dock.Right);
        head.Children.Add(badge);
        head.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = B("Accent"), Width = 34, VerticalAlignment = VerticalAlignment.Center });
        var t = new StackPanel();
        t.Children.Add(new TextBlock { Text = d.Name, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold, FontSize = 14 });
        t.Children.Add(Ui.Muted($"{d.Kind} · {Fmt.Bytes(d.Size)}"));
        head.Children.Add(t);
        sp.Children.Add(head);

        if (d.Wear is double w)
        {
            double life = Math.Clamp(100 - w, 0, 100);
            sp.Children.Add(Bar(Tr("Kalan ömür"), life, $"%{life:0}", life <= 10 ? HopState.Bad : life <= 30 ? HopState.Warn : HopState.Ok,
                Tr("SSD'ler sınırlı sayıda yazma kaldırır; üretici verisine göre kalan pay.")));
        }
        var facts = new List<string>();
        if (d.Temp is double tc) facts.Add(Trf("Sıcaklık {0:0} °C", tc));
        if (d.PowerOnHours is double h && h > 0) facts.Add(Trf("{0:N0} saat çalışmış (~{1:0.#} yıl)", h, h / 24 / 365));
        if (d.StartStops is double ss && ss > 0) facts.Add(Trf("{0:N0} kez açılıp kapanmış", ss));
        if (d.CountersRead) facts.Add(d.ReadErrors > 0 || d.WriteErrors > 0 ? Trf("Düzeltilemeyen hata: {0:0} okuma, {1:0} yazma", d.ReadErrors ?? 0, d.WriteErrors ?? 0) : Tr("Okuma/yazma hatası yok"));
        if (facts.Count > 0) { var f = Ui.Muted(string.Join("  ·  ", facts)); f.Margin = new Thickness(34, 6, 0, 0); sp.Children.Add(f); }
        if (!sep) return sp;
        return new StackPanel { Children = { sp, new Rectangle { Height = 1, Fill = B("CardBorder") } } };
    }

    /// <summary>Label, a coloured progress bar and a note.</summary>
    private static UIElement Bar(string label, double pct, string value, HopState s, string note)
    {
        var sp = new StackPanel { Margin = new Thickness(34, 10, 0, 0) };
        var head = new DockPanel();
        var v = new TextBlock { Text = value, Foreground = StateBrush(s), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(v, Dock.Right);
        head.Children.Add(v);
        head.Children.Add(new TextBlock { Text = label, Foreground = B("TextPrimary") });
        sp.Children.Add(head);
        var track = new Grid { Height = 8, Margin = new Thickness(0, 5, 0, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = B("Track") });
        var fill = new Border { CornerRadius = new CornerRadius(4), Background = StateBrush(s), HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, e) => fill.Width = Math.Max(4, e.NewSize.Width * Math.Clamp(pct, 0, 100) / 100);
        track.Children.Add(fill);
        sp.Children.Add(track);
        if (note.Length > 0) { var n = Ui.Muted(note); n.Margin = new Thickness(0, 4, 0, 0); sp.Children.Add(n); }
        return sp;
    }

    private static UIElement EventTile(string title, int n, int warn, int bad, bool last = false)
    {
        var s = n >= bad ? HopState.Bad : n >= warn ? HopState.Warn : HopState.Ok;
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = n.ToString(), FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = StateBrush(s) });
        sp.Children.Add(new TextBlock { Text = title, Style = Ui.St("Muted"), TextWrapping = TextWrapping.Wrap });
        return new Border { CornerRadius = new CornerRadius(10), Background = B("WindowBg"), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 10, last ? 0 : 10, 0), Child = sp };
    }

    private async Task ScanDevices(Button b)
    {
        if (!Sys.IsAdmin) { Sys.Info(Tr("Aygıt taraması yönetici modu ister (sol alttaki “Yönetici olarak aç”).")); return; }
        b.IsEnabled = false;
        var err = await Task.Run(HwHealthService.ScanDevices);
        if (err != null) Sys.Info(err);
        b.IsEnabled = true;
        await Load();
    }
}
