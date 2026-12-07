using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>"Why is my PC slow?": live gauges, a few-second check of the usual causes with one-click fixes,
/// and the moments the PC struggled recently.</summary>
public class SlowPage : UserControl
{
    private readonly RingGauge _cpu = new() { Caption = Tr("İşlemci"), Warn = 60, Bad = 85 };
    private readonly RingGauge _ram = new() { Caption = Tr("Bellek"), Warn = 80, Bad = 90 };
    private readonly RingGauge _disk = new() { Caption = Tr("Disk"), Warn = 60, Bad = 90 };
    private readonly RingGauge _temp = new() { Caption = Tr("Sıcaklık"), Warn = 85, Bad = 95 };
    private readonly Border _verdict = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
    private readonly TextBlock _verdictTitle = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _verdictText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly UniformGrid _checks = new() { Columns = 2 };
    private readonly Button _run = new();
    private readonly TextBlock _progress = Ui.Muted();
    private readonly DataGrid _struggles = Ui.Grid(240, (Tr("Ne zaman"), nameof(PerfStruggle.StartText), 170), (Tr("Süre"), nameof(PerfStruggle.LengthText), 80),
        (Tr("Zorlanan"), nameof(PerfStruggle.What), 200), (Tr("En çok yük bindiren"), nameof(PerfStruggle.Culprit), 0));
    private readonly TextBlock _struggleNote = Ui.Muted();
    private readonly DispatcherTimer _live = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _busy, _sampling, _ran;

    private static Brush B(string k) => Ui.Br(k);

    public SlowPage()
    {
        _run.Content = Tr("Yeniden kontrol et");
        _run.Style = Ui.St("AccentBtn");
        _run.Click += async (_, _) => await Check();
        var root = Ui.Page(Tr("Neden Yavaş?"),
            Tr("Bilgisayar ağırlaştıysa sebebini bulur: işlemci, bellek, disk, ısınma, güç modu, başlangıç programları. Birkaç saniye ölçer, sorunu sade dille anlatır ve tek tıkla düzeltir."),
            out var scroll, _run);

        // live gauges
        var gauges = new UniformGrid { Columns = 4, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var g in new[] { _cpu, _ram, _disk, _temp }) { g.Empty = true; gauges.Children.Add(g); }
        root.Children.Add(Ui.Card(Tr("ŞU AN"), gauges));

        _verdict.Child = new StackPanel { Children = { _verdictTitle, _verdictText } };
        var checkBox = new StackPanel();
        checkBox.Children.Add(_progress);
        checkBox.Children.Add(_verdict);
        checkBox.Children.Add(_checks);
        root.Children.Add(Ui.Card(Tr("KONTROL"), checkBox));

        // recent struggles
        var hist = Ui.Btn(Tr("Performans Geçmişi"), (_, _) => Go("perfhist"), right: 0);
        _struggleNote.Margin = new Thickness(0, 6, 0, 8);
        root.Children.Add(Ui.Card(Tr("SON 24 SAATTE ZORLANDIĞI ANLAR"), new StackPanel { Children = { _struggleNote, _struggles } }, hist));

        // quick actions
        var acts = new StackPanel();
        acts.Children.Add(Action("", Tr("Windows Gezgini'ni yeniden başlat"), Tr("Görev çubuğu, Başlat menüsü ya da klasörler takılıyorsa çoğu zaman bu düzeltir. Açık klasör pencereleri kapanır."),
            Tr("Yeniden başlat"), async b =>
            {
                if (!Sys.Confirm(Tr("Windows Gezgini yeniden başlatılsın mı? Görev çubuğu birkaç saniye kaybolur, açık klasör pencereleri kapanır."))) return;
                b.IsEnabled = false;
                await Task.Run(SlowDiagService.RestartExplorer);
                b.IsEnabled = true;
            }));
        acts.Children.Add(Action("", Tr("Başlangıç programları"), Tr("Windows ile açılan programları kapat; açılış kısalır, arka planda daha az bellek gider."), Tr("Aç"), _ => { Go("startup"); return Task.CompletedTask; }));
        acts.Children.Add(Action("", Tr("Gereksiz dosyalar"), Tr("Geçici dosyalar ve önbellekler; disk dolduysa ilk adım."), Tr("Aç"), _ => { Go("clean"); return Task.CompletedTask; }));
        acts.Children.Add(Action("", Tr("Çalışan işlemler"), Tr("Neyin ne kadar kaynak kullandığını canlı izle, takılan programı kapat."), Tr("Aç"), _ => { Go("procs"); return Task.CompletedTask; }));
        acts.Children.Add(Action("", Tr("Güç modu"), Tr("Prizdeyken “Performans”, pildeyken “Dengeli” en iyisidir."), Tr("Aç"), _ => { Go("energy"); return Task.CompletedTask; }, last: true));
        root.Children.Add(Ui.Card(Tr("HIZLANDIR"), acts));

        Content = scroll;
        _live.Tick += async (_, _) => await Live();
        Loaded += async (_, _) =>
        {
            _live.Start();
            await Live();
            LoadStruggles();
            if (!_ran) await Check();
        };
        Unloaded += (_, _) => _live.Stop();
    }

    private static void Go(string page)
    {
        if (Application.Current.MainWindow is MainWindow mw) mw.Open(page);
    }

    private UIElement Action(string icon, string title, string text, string button, Func<Button, Task> click, bool last = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 10) };
        var b = new Button { Content = button, MinWidth = 110, VerticalAlignment = VerticalAlignment.Center };
        b.Click += async (_, _) => await click(b);
        DockPanel.SetDock(b, Dock.Right);
        row.Children.Add(b);
        var ic = new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = B("Accent"), Width = 34, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(ic);
        var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        sp.Children.Add(new TextBlock { Text = title, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
        sp.Children.Add(Ui.Muted(text));
        row.Children.Add(sp);
        if (last) return row;
        return new StackPanel { Children = { row, new Rectangle { Height = 1, Fill = B("CardBorder") } } };
    }

    private async Task Live()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var p = await Task.Run(PerfService.Now);
            _cpu.AnimateTo(p.Cpu, sub: p.CpuPerf < 99 ? Trf("hız %{0:0}", Math.Min(p.CpuPerf, 999)) : Tr("tam hız"));
            _ram.AnimateTo(p.Ram, sub: Trf("{0} boş", Fmt.Bytes(p.RamAvail)));
            _disk.AnimateTo(p.Disk, sub: Tr("etkinlik"));
            if (p.Temp is double t) _temp.AnimateTo(t, $"{t:0}°", Tr("işlemci"));
            else { _temp.Empty = true; _temp.Sub = Tr("okunamıyor"); _temp.InvalidateVisual(); }
        }
        catch { }
        finally { _sampling = false; }
    }

    private async Task Check()
    {
        if (_busy) return;
        _busy = true; _ran = true;
        _run.IsEnabled = false;
        _progress.Text = Tr("5 saniye ölçülüyor… Bu sırada bilgisayarı her zamanki gibi kullanabilirsin.");
        _progress.Visibility = Visibility.Visible;
        _checks.Opacity = 0.5;
        try
        {
            var r = await Task.Run(() => SlowDiagService.Run(5));
            Show(r);
        }
        catch (Exception ex) { _progress.Text = ex.Message; }
        finally { _busy = false; _run.IsEnabled = true; _checks.Opacity = 1; }
    }

    private Brush StateBrush(HopState s) => s switch
    {
        HopState.Warn => B("Warn"), HopState.Bad => B("Bad"), HopState.Skipped => B("Track"), _ => B("Good")
    };

    private void Show(SlowResult r)
    {
        _progress.Visibility = Visibility.Collapsed;
        var checks = r.Checks.Where(c => c.State != HopState.Skipped).ToList();
        var main = checks.Where(c => c.State != HopState.Ok).OrderByDescending(c => c.Weight).ThenByDescending(c => c.State).FirstOrDefault();
        Color col;
        if (main == null)
        {
            col = RingGauge.GoodC;
            _verdictTitle.Text = Tr("✓ Şu an her şey yolunda");
            _verdictText.Text = Tr("İşlemci, bellek ve disk rahat; ısınma ya da ayar sorunu yok. Yavaşlık ara sıra oluyorsa o an tekrar kontrol et ya da aşağıda son 24 saatte zorlandığı anlara bak.");
        }
        else
        {
            col = main.State == HopState.Bad ? RingGauge.BadC : RingGauge.WarnC;
            _verdictTitle.Text = Trf("En büyük etken: {0} ({1})", main.Title, main.Value);
            var others = checks.Where(c => c != main && c.State != HopState.Ok).Select(c => c.Title).ToList();
            _verdictText.Text = main.Detail + (others.Count > 0 ? "\n" + Tr("Ayrıca bakılacaklar: ") + string.Join(", ", others) : "");
        }
        _verdict.Background = new SolidColorBrush(Color.FromArgb(0x26, col.R, col.G, col.B));
        _verdict.BorderBrush = new SolidColorBrush(col);
        _verdict.BorderThickness = new Thickness(1);
        _verdictTitle.Foreground = new SolidColorBrush(col);
        _verdictText.Foreground = B("TextPrimary");
        _verdict.Visibility = Visibility.Visible;

        _checks.Children.Clear();
        // problems first, then the rest
        foreach (var c in checks.OrderByDescending(c => c.State == HopState.Ok ? 0 : 1).ThenByDescending(c => c.Weight))
            _checks.Children.Add(CheckCard(c));
    }

    private UIElement CheckCard(SlowCheck c)
    {
        var br = StateBrush(c.State);
        var sp = new StackPanel();
        var head = new DockPanel();
        var circle = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(19), BorderBrush = br, BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 12, 0),
            Child = new TextBlock { Text = c.Icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Foreground = br, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        head.Children.Add(circle);
        var val = new TextBlock { Text = c.Value, Foreground = br, FontWeight = FontWeights.SemiBold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(val, Dock.Right);
        head.Children.Add(val);
        head.Children.Add(new TextBlock { Text = c.Title, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        var d = Ui.Muted(c.Detail); d.Margin = new Thickness(50, 4, 0, 0);
        sp.Children.Add(d);
        if (c.FixLabel.Length > 0)
        {
            var b = new Button { Content = c.FixLabel, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(50, 10, 0, 0) };
            if (c.State == HopState.Bad) b.Style = Ui.St("AccentBtn");
            b.Click += async (_, _) => await Fix(c, b);
            sp.Children.Add(b);
        }
        return new Border
        {
            CornerRadius = new CornerRadius(10), Background = B("WindowBg"), Padding = new Thickness(14), Margin = new Thickness(0, 10, 10, 0),
            BorderBrush = c.State == HopState.Ok ? Brushes.Transparent : br, BorderThickness = new Thickness(1), Child = sp
        };
    }

    private async Task Fix(SlowCheck c, Button b)
    {
        var a = c.FixAction;
        if (a.StartsWith("open:")) { Go(a[5..]); return; }
        if (a == "power")
        {
            var err = PowerService.SetMode(PowerMode.Balanced);
            if (err != null) Sys.Info(err);
            await Check();
            return;
        }
        if (a.StartsWith("kill:"))
        {
            var name = a[5..];
            if (!Sys.Confirm(Trf("“{0}” kapatılsın mı?\n\nKaydedilmemiş bir işin varsa kaybolabilir.", c.FixTarget))) return;
            b.IsEnabled = false;
            int fail = await Task.Run(() => SlowDiagService.Kill(name));
            if (fail > 0) Sys.Info(Tr("Bazı işlemler kapatılamadı (yönetici izni gerekebilir)."));
            await Task.Delay(800);
            await Check();
        }
    }

    private async void LoadStruggles()
    {
        var mins = await Task.Run(() => PerfService.Minutes(DateTime.Now.AddHours(-24), DateTime.Now));
        var s = PerfService.Struggles(mins).OrderByDescending(x => x.Start).ToList();
        _struggles.ItemsSource = s;
        _struggles.Visibility = s.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _struggleNote.Text = !AppSettings.Current.PerfHistoryEnabled ? Tr("Performans kaydı kapalı; Performans Geçmişi sayfasından açabilirsin.")
            : mins.Count == 0 ? Tr("Kayıt yeni başladı. PC Asistan açık kaldıkça (tepside de olur) bilgisayarın zorlandığı anlar burada birikir.")
            : s.Count == 0 ? Trf("✓ Son 24 saatte ({0:0.#} saat ölçüm) bilgisayar hiç zorlanmadı.", mins.Count / 60.0)
            : Trf("{0} kez zorlandı. Her satırda o an en çok yük bindiren program var.", s.Count);
    }
}
