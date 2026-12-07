using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Disk space at a glance: how full each drive is, how fast it fills and when it will be full,
/// where the space on the system drive goes, and a one-click safe cleanup.</summary>
public class SpacePage : UserControl
{
    private readonly StackPanel _drives = new();
    private readonly StackPanel _slices = new();
    private readonly TextBlock _slicesNote = Ui.Muted();
    private readonly TextBlock _quickBig = new() { FontSize = 28, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _quickNote = Ui.Muted();
    private readonly StackPanel _quickList = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _quickBtn = new();
    private readonly StackPanel _more = new();
    private readonly DataGrid _log = Ui.Grid(220, (Tr("Ne zaman"), nameof(ActionEntry.TimeText), 140), (Tr("Ne yapıldı"), nameof(ActionEntry.Title), 0));
    private List<CleanItem> _safe = new();
    private CancellationTokenSource? _cts;
    private bool _cleaning;

    private static Brush B(string k) => Ui.Br(k);

    public SpacePage()
    {
        var refresh = Ui.Btn(Tr("Yenile"), (_, _) => Load(), right: 0);
        var root = Ui.Page(Tr("Disk Alanı"),
            Tr("Sürücülerin ne kadar dolu, ne hızla doluyor ve bu gidişle ne zaman dolacak. Alanın nereye gittiği ve tek tıkla güvenle boşaltılabilecek yer."),
            out var scroll, refresh);

        root.Children.Add(Ui.Card(Tr("SÜRÜCÜLER"), _drives));

        _quickBtn.Content = Tr("Şimdi temizle");
        _quickBtn.Style = Ui.St("AccentBtn");
        _quickBtn.IsEnabled = false;
        _quickBtn.Click += async (_, _) => await QuickClean();
        _quickBig.Text = "…";
        _quickBig.Foreground = B("Good");
        var quick = new StackPanel { Children = { _quickBig, _quickNote, _quickList } };
        root.Children.Add(Ui.Card(Tr("HIZLI KAZANÇ"), quick, _quickBtn));

        _slicesNote.Margin = new Thickness(0, 6, 0, 4);
        root.Children.Add(Ui.Card(Tr("SİSTEM SÜRÜCÜSÜNDE ALAN NEREYE GİDİYOR"), new StackPanel { Children = { _slicesNote, _slices } },
            Ui.Btn(Tr("Ayrıntılı tara"), (_, _) => Go("storage"), right: 0)));

        BuildMore();
        root.Children.Add(Ui.Card(Tr("DAHA FAZLA YER AÇ"), _more));
        root.Children.Add(Ui.Card(Tr("TEMİZLİK GEÇMİŞİ"), _log, Ui.Btn(Tr("Tüm işlemler"), (_, _) => Go("history"), right: 0)));

        Content = scroll;
        Loaded += (_, _) => { if (_drives.Children.Count == 0) Load(); };
        Unloaded += (_, _) => _cts?.Cancel();
    }

    private static void Go(string page)
    {
        if (Application.Current.MainWindow is MainWindow mw) mw.Open(page);
    }

    private void BuildMore()
    {
        var items = new (string icon, string title, string text, string page)[]
        {
            ("", Tr("İndirilenler"), Tr("Bir kez kurulup unutulan kurulum dosyaları ve eski indirmeler."), "downloads"),
            ("", Tr("Kopya dosyalar"), Tr("Aynı dosyanın birden çok kopyası."), "dupes"),
            ("", Tr("Benzer fotoğraflar"), Tr("Seri çekimler ve neredeyse aynı fotoğraflar."), "photos"),
            ("", Tr("Kullanılmayan dosyalar"), Tr("Uzun süredir açılmamış büyük dosyalar."), "old"),
            ("", Tr("Yapay zekâ modelleri"), Tr("Ollama, LM Studio gibi araçların indirdiği büyük modeller."), "ai"),
            ("", Tr("Geliştirici temizliği"), Tr("node_modules, derleme çıktıları, paket önbellekleri."), "dev"),
            ("", Tr("Başka sürücüye taşı"), Tr("Büyük klasörleri programları bozmadan başka diske taşı."), "relocate"),
        };
        for (int i = 0; i < items.Length; i++)
        {
            var (icon, title, text, page) = items[i];
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
            var b = new Button { Content = Tr("Aç"), MinWidth = 80, VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => Go(page);
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            row.Children.Add(new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 18, Foreground = B("Accent"), Width = 34, VerticalAlignment = VerticalAlignment.Center });
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
            sp.Children.Add(Ui.Muted(text));
            row.Children.Add(sp);
            _more.Children.Add(row);
            if (i < items.Length - 1) _more.Children.Add(new Rectangle { Height = 1, Fill = B("CardBorder") });
        }
    }

    private async void Load()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        // drives + trend (fast)
        var vols = await Task.Run(() =>
        {
            var v = SystemInfo.Volumes();
            try { History.Record(v); } catch { }
            return v.Select(x => (v: x, t: SpaceService.Trend(x))).ToList();
        });
        _drives.Children.Clear();
        for (int i = 0; i < vols.Count; i++) _drives.Children.Add(DriveRow(vols[i].v, vols[i].t, i < vols.Count - 1));

        _log.ItemsSource = ActionLog.Load().Where(a => a.Kind is ActionKind.Cleanup or ActionKind.Recycled).OrderByDescending(a => a.Time).Take(30).ToList();

        // safe cleanup + breakdown (slower) in parallel
        _quickBig.Text = "…"; _quickNote.Text = Tr("Hesaplanıyor…"); _quickList.Children.Clear(); _quickBtn.IsEnabled = false;
        _slices.Children.Clear(); _slicesNote.Text = Tr("Klasörler ölçülüyor…");
        var safeTask = Task.Run(SpaceService.SafeCleanup, ct);
        var sliceTask = Task.Run(() => SpaceService.Breakdown(ct), ct);
        try
        {
            _safe = await safeTask;
            ShowQuick();
            var slices = await sliceTask;
            if (!ct.IsCancellationRequested) ShowSlices(slices, vols.Select(x => x.v).FirstOrDefault(v => Environment.SystemDirectory.StartsWith(v.Name, StringComparison.OrdinalIgnoreCase)));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _slicesNote.Text = ex.Message; }
    }

    private UIElement DriveRow(VolumeInfo v, SpaceTrend t, bool sep)
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });

        var ring = new RingGauge { Caption = v.Title, Warn = 80, Bad = 90, Diameter = 100, Margin = new Thickness(0, 0, 20, 0) };
        ring.AnimateTo(v.Percent, sub: Tr("dolu"));
        grid.Children.Add(ring);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        info.Children.Add(new TextBlock { Text = Trf("{0} boş", Fmt.Bytes(v.Free)), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = B(v.Percent >= 90 ? "Bad" : v.Percent >= 80 ? "Warn" : "TextPrimary") });
        info.Children.Add(Ui.Muted(Trf("{0} / {1} kullanılıyor", Fmt.Bytes(v.Used), Fmt.Bytes(v.Total))));
        string pace, forecast;
        if (t.Days < 3) { pace = Tr("Doluluk takibi yeni başladı."); forecast = Tr("Birkaç gün sonra dolma tahmini burada görünür."); }
        else
        {
            double perWeek = t.GbPerDay * 7;
            pace = Math.Abs(perWeek) < 0.3 ? Trf("Son {0} günde doluluk neredeyse sabit.", t.Days)
                : perWeek > 0 ? Trf("Haftada ortalama {0} doluyor.", Fmt.Bytes((long)(perWeek * 1073741824)))
                : Trf("Haftada ortalama {0} boşalıyor.", Fmt.Bytes((long)(-perWeek * 1073741824)));
            forecast = t.Days < 7 ? Tr("Bir haftalık kayıttan sonra dolma tahmini burada görünür.") : t.FullOn is DateTime f
                ? ((f - DateTime.Today).TotalDays < 60 ? "⚠ " : "") + Trf("Bu gidişle yaklaşık {0} içinde dolar ({1}).", Days((f - DateTime.Today).TotalDays), f.ToString("MMMM yyyy", Loc.Culture))
                : Tr("Bu gidişle dolma riski yok.");
        }
        var p = Ui.Muted(pace); p.Margin = new Thickness(0, 8, 0, 0); info.Children.Add(p);
        var fc = new TextBlock { Text = forecast, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
            Foreground = B(t.FullOn is DateTime ff && (ff - DateTime.Today).TotalDays < 60 ? "Warn" : "TextPrimary") };
        info.Children.Add(fc);
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var chart = new LineChart { Height = 120, Unit = " GB", DateFormat = "dd MMM", LineColor = Color.FromRgb(0x4F, 0x8C, 0xFF), StepLine = true };
        chart.Points = t.Points.Select(x => (x.day, x.usedGb)).ToList();
        double total = v.Total / 1073741824.0;
        double lo = t.Points.Count > 0 ? t.Points.Min(x => x.usedGb) : 0, hi = t.Points.Count > 0 ? t.Points.Max(x => x.usedGb) : total;
        double pad = Math.Max(2, (hi - lo) * 0.5);
        chart.MinY = Math.Max(0, Math.Floor(lo - pad)); chart.MaxY = Math.Min(Math.Ceiling(total), Math.Ceiling(hi + pad));
        if (chart.MaxY <= chart.MinY) chart.MaxY = chart.MinY + 1;
        Grid.SetColumn(chart, 2);
        grid.Children.Add(chart);
        if (!sep) return grid;
        return new StackPanel { Children = { grid, new Rectangle { Height = 1, Fill = B("CardBorder") } } };
    }

    private static string Days(double d) => d < 14 ? Trf("{0:0} gün", Math.Max(1, d)) : d < 60 ? Trf("{0:0} hafta", d / 7) : d < 730 ? Trf("{0:0} ay", d / 30) : Trf("{0:0} yıl", d / 365);

    private void ShowQuick()
    {
        long total = _safe.Sum(i => i.Size);
        _quickBig.Text = Fmt.Bytes(total);
        _quickBig.Foreground = B(total > 0 ? "Good" : "TextSecondary");
        _quickNote.Text = total == 0 ? Tr("✓ Güvenle silinebilecek gereksiz dosya yok.")
            : Tr("güvenle boşaltılabilir: geçici dosyalar, önbellekler ve günlükler. Kişisel dosyalarına ve Geri Dönüşüm Kutusu'na dokunulmaz.");
        _quickBtn.IsEnabled = total > 0 && !_cleaning;
        _quickList.Children.Clear();
        foreach (var i in _safe.Take(6))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var s = new TextBlock { Text = i.SizeText, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(s, Dock.Right);
            row.Children.Add(s);
            row.Children.Add(new TextBlock { Text = i.Name, Foreground = B("TextSecondary") });
            _quickList.Children.Add(row);
        }
        if (_safe.Count > 6) _quickList.Children.Add(Ui.Muted(Trf("ve {0} kategori daha", _safe.Count - 6)));
    }

    private async Task QuickClean()
    {
        if (_safe.Count == 0 || _cleaning) return;
        if (!Sys.Confirm(Trf("{0} gereksiz dosya silinsin mi?\n\n{1}\n\nGeçici dosyalar ve önbellekler kalıcı olarak silinir; kişisel dosyalarına dokunulmaz.",
                Fmt.Bytes(_safe.Sum(i => i.Size)), string.Join("\n", _safe.Select(i => "• " + i.Name))))) return;
        _cleaning = true;
        _quickBtn.IsEnabled = false;
        _quickNote.Text = Tr("Temizleniyor…");
        try
        {
            var freed = await Task.Run(() => SpaceService.Clean(_safe));
            Sys.Info(Trf("{0} boşaltıldı.", Fmt.Bytes(freed)));
        }
        finally { _cleaning = false; }
        Load();
    }

    private void ShowSlices(List<SpaceSlice> slices, VolumeInfo? sys)
    {
        _slices.Children.Clear();
        long max = Math.Max(1, slices.Select(s => s.Size).DefaultIfEmpty(1).Max());
        long known = slices.Sum(s => s.Size);
        _slicesNote.Text = sys == null ? "" : Trf("{0} kullanılan alanın {1}'i aşağıdaki yerlerde.", Fmt.Bytes(sys.Used), Fmt.Bytes(Math.Min(known, sys.Used)));
        foreach (var s in slices.Where(s => s.Size > 50L * 1024 * 1024))
        {
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            var name = new TextBlock { Text = s.Name, Foreground = B("TextPrimary"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = s.Path.Length > 0 ? s.Path : null };
            row.Children.Add(name);
            var track = new Grid { Height = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = B("Track") });
            var fill = new Border { CornerRadius = new CornerRadius(5), Background = B("Accent"), HorizontalAlignment = HorizontalAlignment.Left };
            double frac = s.Size / (double)max;
            track.SizeChanged += (_, e) => fill.Width = Math.Max(4, e.NewSize.Width * frac);
            track.Children.Add(fill);
            Grid.SetColumn(track, 1);
            row.Children.Add(track);
            var size = new TextBlock { Text = Fmt.Bytes(s.Size), Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 10, 0) };
            Grid.SetColumn(size, 2);
            row.Children.Add(size);
            if (s.Page.Length > 0)
            {
                var b = new Button { Content = Tr("Aç"), Padding = new Thickness(10, 2, 10, 3), VerticalAlignment = VerticalAlignment.Center };
                b.Click += (_, _) => Go(s.Page);
                Grid.SetColumn(b, 3);
                row.Children.Add(b);
            }
            else if (s.Path.Length > 0 && Directory.Exists(s.Path))
            {
                var b = new Button { Content = Tr("Göster"), Padding = new Thickness(10, 2, 10, 3), VerticalAlignment = VerticalAlignment.Center };
                b.Click += (_, _) => Sys.OpenInExplorer(s.Path);
                Grid.SetColumn(b, 3);
                row.Children.Add(b);
            }
            _slices.Children.Add(row);
        }
    }
}
