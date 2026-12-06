using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Space Windows uses out of sight: restore points, component store, installer cache, search index, system files.</summary>
public class HiddenSpacePage : UserControl
{
    private readonly StackPanel _cards = new();
    private bool _loaded;

    public HiddenSpacePage()
    {
        var root = new StackPanel { Margin = new Thickness(28, 24, 16, 16) };
        var head = new DockPanel();
        var refresh = new Button { Content = Tr("Yenile"), VerticalAlignment = VerticalAlignment.Top };
        refresh.Click += async (_, _) => await LoadAsync();
        DockPanel.SetDock(refresh, Dock.Right);
        head.Children.Add(refresh);
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = Tr("Gizli Alan Kullanımı"), Style = S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = Tr("Windows'un dosya gezgininde göstermeden kullandığı alanlar: geri yükleme noktaları, güncelleme bileşenleri, eski kurulum dosyaları, arama dizini ve büyük sistem dosyaları. Her birinin ne olduğu ve güvenle ne yapılabileceği yazar."), Style = S("PageSubtitle") });
        head.Children.Add(titles);
        root.Children.Add(head);
        if (!Sys.IsAdmin)
        {
            var b = new Button { Content = Tr("Yönetici olarak aç"), Style = S("AccentBtn"), VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => Sys.RestartAsAdmin();
            DockPanel.SetDock(b, Dock.Right);
            var dp = new DockPanel();
            dp.Children.Add(b);
            dp.Children.Add(new TextBlock { Text = Tr("Bu sayfadaki ölçümlerin ve düzeltmelerin çoğu için yönetici modu gerekir."), Style = S("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
            root.Children.Add(new Border { Style = S("Card"), Child = dp });
        }
        root.Children.Add(_cards);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private Style S(string key) => (Style)FindResource(key);
    private Brush B(string key) => (Brush)FindResource(key);

    private Border Card(string title, out StackPanel body)
    {
        body = new StackPanel();
        body.Children.Add(new TextBlock { Text = title, Style = S("CardTitle") });
        return new Border { Style = S("Card"), Child = body };
    }

    private TextBlock Big(string text) => new() { Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = B("TextPrimary"), TextWrapping = TextWrapping.Wrap };
    private TextBlock Note(string text) => new() { Text = text, Style = S("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private static WrapPanel Buttons() => new() { Margin = new Thickness(0, 10, 0, 0) };
    private static Button Btn(string text, RoutedEventHandler click, Style? style = null)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        if (style != null) b.Style = style;
        b.Click += click;
        return b;
    }

    private async Task LoadAsync()
    {
        _cards.Children.Clear();
        _cards.Children.Add(Note(Tr("Ölçülüyor…")));
        var shadowsTask = Task.Run(() => { try { return HiddenSpace.ShadowStorage(); } catch { return null; } });
        var orphansTask = Task.Run(HiddenSpace.InstallerOrphans);
        var indexTask = Task.Run(HiddenSpace.SearchIndexSize);
        var sysTask = Task.Run(HiddenSpace.SystemFiles);
        await Task.WhenAll(shadowsTask, orphansTask, indexTask, sysTask);
        _cards.Children.Clear();
        _cards.Children.Add(ShadowCard(shadowsTask.Result));
        _cards.Children.Add(ComponentCard());
        _cards.Children.Add(InstallerCard(orphansTask.Result));
        _cards.Children.Add(IndexCard(indexTask.Result));
        _cards.Children.Add(SystemFilesCard(sysTask.Result));
    }

    // ---------------- Restore points ----------------

    private Border ShadowCard(List<HiddenSpace.Shadow>? shadows)
    {
        var card = Card(Tr("SİSTEM GERİ YÜKLEME NOKTALARI"), out var body);
        if (shadows == null || shadows.Count == 0)
        {
            body.Children.Add(Note(Sys.IsAdmin ? Tr("Hiçbir sürücüde geri yükleme alanı ayrılmamış ya da sistem koruması kapalı.") : Tr("Görmek için yönetici modu gerekir.")));
            return card;
        }
        foreach (var s in shadows.OrderBy(x => x.Drive))
        {
            var max = s.Max >= long.MaxValue / 2 ? Tr("sınırsız") : s.VolumeSize > 0 ? $"{Fmt.Bytes(s.Max)} (%{Math.Round(100.0 * s.Max / s.VolumeSize)})" : Fmt.Bytes(s.Max);
            body.Children.Add(Big(Trf("{0}  {1} kullanılıyor", s.Drive, Fmt.Bytes(s.Used))));
            body.Children.Add(Note(Trf("{0} geri yükleme noktası · ayrılan alan {1} · üst sınır {2}", s.Copies, Fmt.Bytes(s.Allocated), max)));
            var bp = Buttons();
            foreach (var pct in new[] { 3, 5, 10 })
            {
                var shadow = s;
                bp.Children.Add(Btn(Trf("Sınırı %{0} yap", pct), async (_, _) =>
                {
                    if (!Sys.Confirm(Trf("{0} sürücüsünde geri yükleme noktalarına ayrılan alanın üst sınırı %{1} yapılsın mı?\n\nSınır kullanılan alandan küçükse en eski geri yükleme noktaları silinir. İşlem Geçmişi'nden eski sınıra dönülebilir (silinen noktalar geri gelmez).", shadow.Drive, pct), Tr("Geri yükleme alanı"))) return;
                    var err = await Task.Run(() => HiddenSpace.ResizeShadow(shadow, pct));
                    if (err != null) Sys.Info(err, Tr("Geri yükleme alanı"));
                    await LoadAsync();
                }));
            }
            bp.Children.Add(Btn(Tr("Sistem Koruması ayarları"), (_, _) => Open("SystemPropertiesProtection.exe", "")));
            body.Children.Add(bp);
        }
        body.Children.Add(Note(Tr("Geri yükleme noktaları bir sürücü ya da güncelleme sorun çıkarırsa bilgisayarı geri almayı sağlar; tamamen kapatmak önerilmez. %5 çoğu bilgisayar için yeterlidir.")));
        return card;
    }

    // ---------------- Component store ----------------

    private Border ComponentCard()
    {
        var card = Card(Tr("WINDOWS BİLEŞEN DEPOSU (WinSxS)"), out var body);
        body.Children.Add(Note(Tr("Windows güncellemeleri bileşenlerin eski sürümlerini burada tutar. Windows bunları zamanla kendisi temizler; beklemek istemezsen aynı temizliği şimdi çalıştırabilirsin. Klasörü elle silmek Windows'u bozar.")));
        var output = new TextBox
        {
            IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 11, Height = 150, Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed
        };
        var bp = Buttons();
        async Task RunDism(string args, Button b)
        {
            if (!Sys.IsAdmin) { Sys.Info(Tr("Bu işlem için yönetici modu gerekir.")); return; }
            foreach (var c in bp.Children.OfType<Button>()) c.IsEnabled = false;
            output.Visibility = Visibility.Visible;
            output.Text = Tr("Çalışıyor… Bu birkaç dakika sürebilir.") + "\n";
            void Line(string l)
            {
                if (string.IsNullOrWhiteSpace(l)) return;
                Dispatcher.BeginInvoke(() => { output.AppendText(l.Trim() + "\n"); output.ScrollToEnd(); });
            }
            var r = await Task.Run(() => Shell.Run("dism.exe", args, null, 3_600_000, Line));
            output.AppendText(r.ExitCode == 0 ? Tr("✓ Bitti.") + "\n" : Trf("Hata kodu: {0}", r.ExitCode) + "\n");
            output.ScrollToEnd();
            if (r.ExitCode == 0 && args.Contains("StartComponentCleanup"))
                ActionLog.Add(ActionKind.Cleanup, Tr("Windows bileşen deposu temizlendi"), "DISM /StartComponentCleanup");
            foreach (var c in bp.Children.OfType<Button>()) c.IsEnabled = true;
        }
        Button? analyze = null, clean = null;
        analyze = Btn(Tr("Ne kadar temizlenebilir?"), async (_, _) => await RunDism("/Online /Cleanup-Image /AnalyzeComponentStore", analyze!));
        clean = Btn(Tr("Temizle"), async (_, _) =>
        {
            if (!Sys.Confirm(Tr("Windows'un kendi bileşen temizliği (DISM StartComponentCleanup) çalıştırılsın mı?\n\nGüvenlidir ama 5–15 dakika sürebilir. Sonrasında yüklü güncellemelerin bir kısmı kaldırılamaz hâle gelebilir."), Tr("Bileşen deposu"))) return;
            await RunDism("/Online /Cleanup-Image /StartComponentCleanup", clean!);
        }, S("AccentBtn"));
        bp.Children.Add(analyze);
        bp.Children.Add(clean);
        body.Children.Add(bp);
        body.Children.Add(output);
        return card;
    }

    // ---------------- Installer cache ----------------

    private Border InstallerCard(List<FileInfo>? orphans)
    {
        var card = Card(Tr("SAHİPSİZ KURULUM DOSYALARI (C:\\Windows\\Installer)"), out var body);
        if (orphans == null)
        {
            body.Children.Add(Note(Sys.IsAdmin ? Tr("Kurulum kayıtları okunamadı; güvenlik için hiçbir dosya sahipsiz sayılmadı.") : Tr("Görmek için yönetici modu gerekir.")));
            return card;
        }
        long total = orphans.Sum(f => f.Length);
        body.Children.Add(Big(orphans.Count == 0 ? Tr("✓ Sahipsiz dosya yok") : Trf("{0} dosya · {1}", orphans.Count, Fmt.Bytes(total))));
        body.Children.Add(Note(Tr("Programlar kurulurken Windows bir kopyalarını burada saklar; onarma ve kaldırma için gerekir. Kaldırılmış programlardan kalan kopyalar hiçbir kurulu programa ait değildir. Silmek yerine başka bir sürücüye taşınır; bir sorun çıkarsa İşlem Geçmişi'nden geri taşınabilir.")));
        if (orphans.Count > 0)
        {
            var list = new TextBlock { Style = S("Muted"), FontFamily = new FontFamily("Consolas"), FontSize = 11, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap,
                Text = string.Join("\n", orphans.OrderByDescending(f => f.Length).Take(8).Select(f => $"{f.Name}  {Fmt.Bytes(f.Length)}")) + (orphans.Count > 8 ? "\n…" : "") };
            body.Children.Add(list);
            var bp = Buttons();
            bp.Children.Add(Btn(Tr("Başka bir klasöre taşı…"), async (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Tr("Sahipsiz kurulum dosyaları nereye taşınsın? (C: dışında bir sürücü seç)") };
                if (dlg.ShowDialog() != true) return;
                var target = Path.Combine(dlg.FolderName, "Installer-yedek-" + DateTime.Now.ToString("yyyyMMdd"));
                if (Path.GetPathRoot(target)!.Equals(Path.GetPathRoot(HiddenSpace.InstallerDir), StringComparison.OrdinalIgnoreCase) &&
                    !Sys.Confirm(Tr("Seçtiğin klasör de aynı sürücüde; taşımak yer açmaz. Yine de devam edilsin mi?"), Tr("Kurulum dosyaları"))) return;
                if (!Sys.Confirm(Trf("{0} dosya ({1}) şuraya taşınacak:\n{2}\n\nDevam edilsin mi?", orphans.Count, Fmt.Bytes(total), target), Tr("Kurulum dosyaları"))) return;
                var r = await Task.Run(() => HiddenSpace.MoveOrphans(orphans, target));
                Sys.Info((r.Message ?? "") + (r.Errors.Count > 0 ? "\n\n" + string.Join("\n", r.Errors.Take(10)) : ""), Tr("Kurulum dosyaları"));
                await LoadAsync();
            }, S("AccentBtn")));
            body.Children.Add(bp);
        }
        return card;
    }

    // ---------------- Search index ----------------

    private Border IndexCard(long size)
    {
        var card = Card(Tr("ARAMA DİZİNİ"), out var body);
        body.Children.Add(size > 0 ? Big(Fmt.Bytes(size)) : Note(Sys.IsAdmin ? Tr("Ölçülemedi") : Tr("Görmek için yönetici modu gerekir.")));
        body.Children.Add(Note(Tr("Başlat menüsü ve Gezgin aramasının hızlı çalışması için Windows dosyalarının bir dizinini tutar. Çok büyüdüyse dizinlenen konumları azaltabilir (örneğin oyun ya da proje klasörlerini çıkararak) veya dizini yeniden oluşturabilirsin.")));
        var bp = Buttons();
        bp.Children.Add(Btn(Tr("Dizin Oluşturma Seçenekleri"), (_, _) => Open("control.exe", "srchadmin.dll")));
        body.Children.Add(bp);
        return card;
    }

    // ---------------- System files ----------------

    private Border SystemFilesCard(List<(string name, long size, string note)> files)
    {
        var card = Card(Tr("BÜYÜK SİSTEM DOSYALARI"), out var body);
        if (files.Count == 0) { body.Children.Add(Note(Tr("Okunamadı."))); return card; }
        foreach (var (name, size, note) in files)
        {
            body.Children.Add(new TextBlock { Text = $"{name}  ·  {Fmt.Bytes(size)}", Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            body.Children.Add(Note(note));
        }
        return card;
    }

    private static void Open(string exe, string args)
    {
        try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }); } catch { }
    }
}
