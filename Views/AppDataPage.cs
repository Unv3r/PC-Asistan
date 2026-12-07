using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>What fills AppData: each program's folder, how much of it is cache, folders left behind by removed programs.</summary>
public class AppDataPage : UserControl
{
    private readonly TextBlock _total = new(), _cache = new(), _orphan = new(), _biggest = new();
    private readonly TextBlock _totalNote = new(), _cacheNote = new(), _orphanNote = new(), _biggestNote = new();
    private readonly StackPanel _bars = new();
    private readonly StackPanel _advice = new();
    private readonly DataGrid _grid;
    private readonly TextBlock _status = Ui.Muted();
    private readonly Button _refresh;
    private List<AppDataFolder> _all = new();
    private CancellationTokenSource? _cts;

    private static Brush B(string k) => Ui.Br(k);

    public AppDataPage()
    {
        _refresh = Ui.Btn(Tr("Yeniden tara"), async (_, _) => await Load(), right: 0);
        var root = Ui.Page(Tr("AppData'da Ne Var?"),
            Tr("Programların ayarlarını, önbelleklerini ve indirdiklerini tuttuğu gizli AppData klasörü. Hangi klasörün hangi programa ait olduğu, ne kadarının önbellek olduğu ve kaldırılmış programlardan geride kalanlar."),
            out var scroll, _refresh);

        var tiles = new UniformGrid { Columns = 4 };
        tiles.Children.Add(Ui.Tile(Tr("APPDATA TOPLAMI"), _total, _totalNote));
        tiles.Children.Add(Ui.Tile(Tr("ÖNBELLEK"), _cache, _cacheNote, "#3DD68C"));
        tiles.Children.Add(Ui.Tile(Tr("SAHİPSİZ KLASÖRLER"), _orphan, _orphanNote, "#F5B83D"));
        tiles.Children.Add(Ui.Tile(Tr("EN BÜYÜK"), _biggest, _biggestNote, "#A78BFA"));
        foreach (Border b in tiles.Children) b.Margin = new Thickness(0, 0, 12, 12);
        root.Children.Add(tiles);

        _status.Margin = new Thickness(0, 0, 0, 6);
        root.Children.Add(Ui.Card(Tr("NE YAPABİLİRSİN"), new StackPanel { Children = { _status, _advice } }));
        root.Children.Add(Ui.Card(Tr("EN BÜYÜK KLASÖRLER"), _bars));

        _grid = Ui.Grid(520, (Tr("Klasör"), "Name", -2), (Tr("Yer"), "Root", 80), (Tr("Boyut"), "SizeText", 90), (Tr("Önbellek"), "CacheText", 90),
            (Tr("Sahibi"), "OwnerText", -2), (Tr("Son değişiklik"), "LastWriteText", 120), (Tr("Durum"), "StateText", -2));
        string[] sort = { "Name", "Root", "Size", "CacheSize", "OwnerText", "LastWriteSort", "StateText" };
        for (int i = 0; i < sort.Length; i++) _grid.Columns[i].SortMemberPath = sort[i];
        _grid.MouseDoubleClick += (_, _) => { if (_grid.SelectedItem is AppDataFolder f) Sys.OpenInExplorer(f.Path); };
        var btns = Ui.Row(
            Ui.Btn(Tr("Klasörü aç"), (_, _) => { if (Sel() is AppDataFolder f) Sys.OpenInExplorer(f.Path); }),
            Ui.Btn(Tr("Önbelleği temizle"), async (_, _) => { if (Sel() is AppDataFolder f) await CleanCache(f); }),
            Ui.Btn(Tr("Geri Dönüşüm Kutusu'na taşı"), (_, _) => { if (Sel() is AppDataFolder f) Recycle(f); }, right: 0));
        root.Children.Add(Ui.Card(Tr("BÜTÜN KLASÖRLER"), _grid, btns,
            Tr("Önbellek: programın kendisinin yeniden oluşturduğu geçici dosyalar; silmek güvenlidir. Sahipsiz: kurulu bir programla eşleşmeyen ve 90 günden uzun süredir değişmeyen klasör; silmeden önce içine bak.")));

        Content = scroll;
        Loaded += async (_, _) => { if (_all.Count == 0 && _cts == null) await Load(); };
        Unloaded += (_, _) => _cts?.Cancel();
    }

    private AppDataFolder? Sel()
    {
        if (_grid.SelectedItem is AppDataFolder f) return f;
        Sys.Info(Tr("Önce listeden bir klasör seç."));
        return null;
    }

    private static void Go(string page)
    {
        if (Application.Current.MainWindow is MainWindow mw) mw.Open(page);
    }

    private async Task Load()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _refresh.IsEnabled = false;
        _advice.Children.Clear();
        _status.Text = Tr("Taranıyor…");
        try
        {
            var list = await Task.Run(() => AppDataService.Scan(s => Dispatcher.BeginInvoke(() => { if (!cts.IsCancellationRequested) _status.Text = s; }), cts.Token));
            if (cts.IsCancellationRequested) return;
            _all = list;
            Show();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally
        {
            if (_cts == cts) { _cts = null; _refresh.IsEnabled = true; }
        }
    }

    private void Show()
    {
        long total = _all.Sum(f => f.Size), cache = _all.Sum(f => f.CacheSize);
        var orphans = _all.Where(f => f.Orphan).ToList();
        _total.Text = Fmt.Bytes(total);
        _totalNote.Text = Trf("{0} klasör (Local, Roaming, LocalLow)", _all.Count);
        _cache.Text = Fmt.Bytes(cache);
        _cacheNote.Text = Tr("silmek güvenli; programlar yeniden oluşturur");
        _orphan.Text = orphans.Count.ToString();
        _orphanNote.Text = Trf("toplam {0}", Fmt.Bytes(orphans.Sum(f => f.Size)));
        var big = _all.FirstOrDefault();
        _biggest.Text = big?.SizeText ?? "–";
        _biggestNote.Text = big != null ? $"{big.Name} ({big.Root})" : "";

        // ---- bars
        _bars.Children.Clear();
        long max = Math.Max(1, _all.FirstOrDefault()?.Size ?? 1);
        foreach (var f in _all.Take(12)) _bars.Children.Add(BarRow(f, max));

        // ---- advice
        _advice.Children.Clear();
        var tips = new List<(string text, string btn, Action act, long size)>();
        foreach (var g in _all.Where(f => f.Page.Length > 0 && f.Size >= 1L << 30).GroupBy(f => f.Page))
        {
            var page = g.Key;
            tips.Add((Trf("{0}: {1}. {2} sayfası bunları güvenle küçültür ya da temizler.", string.Join(", ", g.Select(f => f.Name)), Fmt.Bytes(g.Sum(f => f.Size)), g.First().PageLabel),
                g.First().PageLabel, () => Go(page), g.Sum(f => f.Size)));
        }
        var caches = _all.Where(f => f.CacheSize >= 200L * 1048576).OrderByDescending(f => f.CacheSize).ToList();
        if (caches.Count > 0)
            tips.Add((Trf("Önbellekler {0} yer kaplıyor (en çok {1}). Hepsini temizlemek güvenli; açık programların kullandığı dosyalar atlanır.", Fmt.Bytes(caches.Sum(f => f.CacheSize)), string.Join(", ", caches.Take(3).Select(f => f.Name))),
                Tr("Önbellekleri temizle"), async () => await CleanAll(caches), caches.Sum(f => f.CacheSize)));
        if (orphans.Count > 0)
            tips.Add((Trf("{0} klasörün sahibi bulunamadı ve 90 günden uzun süredir değişmiyor ({1}): {2}. Kaldırılmış programlardan kalmış olabilir; aşağıdaki listeden seçip içine bak.", orphans.Count, Fmt.Bytes(orphans.Sum(f => f.Size)), string.Join(", ", orphans.Take(4).Select(f => f.Name))),
                Tr("Listede göster"), () => { _grid.SelectedItem = orphans[0]; _grid.ScrollIntoView(orphans[0]); _grid.Focus(); }, orphans.Sum(f => f.Size)));
        foreach (var f in _all.Where(f => f.Page.Length == 0 && !f.System && f.Size >= 8L << 30).Take(3))
            tips.Add((Trf("{0} tek başına {1} kaplıyor. Gerekmeyen indirmeleri programın içinden silebilir ya da programı başka sürücüye taşıyabilirsin.", f.Owner.Length > 0 && !f.Owner.StartsWith(f.Name, StringComparison.OrdinalIgnoreCase) ? $"{f.Name} ({f.Owner})" : f.Name, f.SizeText),
                Tr("Başka sürücüye taşı"), () => Go("relocate"), f.Size));
        _status.Text = tips.Count == 0 ? Tr("✓ AppData'da dikkat çeken bir şey yok.") : "";
        _status.Visibility = tips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in tips.OrderByDescending(t => t.size)) _advice.Children.Add(TipRow(t.text, t.btn, t.act));

        _grid.ItemsSource = CollectionViewSource.GetDefaultView(_all);
    }

    private UIElement TipRow(string text, string btn, Action act)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        var b = Ui.Btn(btn, (_, _) => act(), right: 0);
        b.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(b, Dock.Right);
        row.Children.Add(b);
        row.Children.Add(new TextBlock { Text = text, Foreground = B("TextPrimary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private UIElement BarRow(AppDataFolder f, long max)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4), ToolTip = f.Path };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        var name = new StackPanel();
        name.Children.Add(new TextBlock { Text = f.Name, Foreground = B("TextPrimary"), TextTrimming = TextTrimming.CharacterEllipsis });
        name.Children.Add(new TextBlock { Text = $"{f.Root} · {f.OwnerText}", Style = Ui.St("Muted"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        g.Children.Add(name);
        var track = new Grid { Height = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0) };
        track.Children.Add(new Border { Background = B("Track"), CornerRadius = new CornerRadius(6) });
        double frac = f.Size / (double)max, cacheFrac = f.Size == 0 ? 0 : f.CacheSize / (double)f.Size;
        var fill = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, _) => fill.Width = Math.Max(4, track.ActualWidth * frac);
        var color = f.Orphan ? B("Warn") : f.System ? B("TextSecondary") : B("Accent");
        fill.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(6) });
        // the cache part of the bar, in green on the right
        var cachePart = new Border { Background = B("Good"), CornerRadius = new CornerRadius(0, 6, 6, 0), HorizontalAlignment = HorizontalAlignment.Right };
        fill.SizeChanged += (_, _) => cachePart.Width = fill.ActualWidth * cacheFrac;
        fill.Children.Add(cachePart);
        track.Children.Add(fill);
        Grid.SetColumn(track, 1);
        g.Children.Add(track);
        var size = new TextBlock { Text = f.SizeText, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(size, 2);
        g.Children.Add(size);
        g.Cursor = System.Windows.Input.Cursors.Hand;
        g.MouseLeftButtonUp += (_, _) => { _grid.SelectedItem = f; _grid.ScrollIntoView(f); };
        return g;
    }

    private async Task CleanCache(AppDataFolder f)
    {
        if (f.CacheSize == 0) { Sys.Info(Trf("“{0}” içinde önbellek klasörü bulunamadı.", f.Name)); return; }
        if (!Sys.Confirm(Trf("“{0}” önbelleği ({1}) silinsin mi?\n\nProgram bu dosyaları gerektiğinde yeniden oluşturur. Açıkken kullandığı dosyalar atlanır.", f.Name, f.CacheText), Tr("Önbelleği temizle"))) return;
        long freed = await Task.Run(() => AppDataService.CleanCache(f));
        Sys.Info(Trf("{0} boşaltıldı.", Fmt.Bytes(freed)));
        Show();
    }

    private async Task CleanAll(List<AppDataFolder> list)
    {
        if (!Sys.Confirm(Trf("{0} klasörün önbelleği ({1}) silinsin mi?\n\nProgramlar bu dosyaları gerektiğinde yeniden oluşturur. Açık programların kullandığı dosyalar atlanır.", list.Count, Fmt.Bytes(list.Sum(f => f.CacheSize))), Tr("Önbellekleri temizle"))) return;
        long freed = await Task.Run(() => list.Sum(AppDataService.CleanCache));
        Sys.Info(Trf("{0} boşaltıldı.", Fmt.Bytes(freed)));
        Show();
    }

    private void Recycle(AppDataFolder f)
    {
        if (f.System) { Sys.Info(Tr("Bu klasör Windows'a ait; silinmemeli.")); return; }
        if (!f.CanRecycle) { Sys.Info(Tr("Bu klasör Geri Dönüşüm Kutusu'na sığmayacak kadar büyük (4 GB üstü); kalıcı olarak silinirdi. Önce klasörü açıp içine bak, gerekmeyenleri kendin sil ya da sahibi olan programın içinden temizle.")); return; }
        var warn = f.Owner.Length > 0 ? Trf("\n\nBu klasör kurulu bir programa ait görünüyor ({0}); taşınırsa programın ayarları ve verileri sıfırlanır.", f.Owner) : "";
        if (!Sys.Confirm(Trf("“{0}” ({1}) Geri Dönüşüm Kutusu'na taşınsın mı?{2}\n\nİşlem Geçmişi'nden geri alınabilir.", f.Path, f.SizeText, warn), Tr("Klasörü taşı"))) return;
        if (!AppDataService.Recycle(f)) { Sys.Info(Tr("Taşınamadı: klasörü kullanan açık bir program olabilir.")); return; }
        _all.Remove(f);
        Show();
    }
}
