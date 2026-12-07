using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Which programs cost the computer the most: space, processor load, startup, use, crashes; with one-click advice.</summary>
public class AppImpactPage : UserControl
{
    private readonly TextBlock _count = new(), _size = new(), _startup = new(), _unused = new();
    private readonly TextBlock _countNote = new(), _sizeNote = new(), _startupNote = new(), _unusedNote = new();
    private readonly StackPanel _advice = new();
    private readonly DataGrid _grid;
    private readonly TextBlock _status = Ui.Muted();
    private readonly Button _refresh;
    private List<AppImpact> _all = new();
    private bool _loading;

    private static Brush B(string k) => Ui.Br(k);

    public AppImpactPage()
    {
        _refresh = Ui.Btn(Tr("Yenile"), async (_, _) => await Load(), right: 0);
        var root = Ui.Page(Tr("Program Etkisi"),
            Tr("Her programın bilgisayara maliyeti tek tabloda: kapladığı yer, son 7 günde işlemciyi ne kadar yorduğu, açılışta başlayıp başlamadığı, ne kadar kullandığın ve çökmeleri. En çok yük olanlar üstte."),
            out var scroll, _refresh);

        var tiles = new UniformGrid { Columns = 4 };
        tiles.Children.Add(Ui.Tile(Tr("PROGRAM"), _count, _countNote));
        tiles.Children.Add(Ui.Tile(Tr("KAPLADIĞI YER"), _size, _sizeNote, "#A78BFA"));
        tiles.Children.Add(Ui.Tile(Tr("AÇILIŞTA BAŞLAYAN"), _startup, _startupNote, "#F5B83D"));
        tiles.Children.Add(Ui.Tile(Tr("90+ GÜNDÜR KULLANILMAYAN"), _unused, _unusedNote, "#FF5D6C"));
        foreach (Border b in tiles.Children) b.Margin = new Thickness(0, 0, 12, 12);
        root.Children.Add(tiles);

        _status.Margin = new Thickness(0, 0, 0, 4);
        root.Children.Add(Ui.Card(Tr("ÖNERİLER"), new StackPanel { Children = { _status, _advice } }));

        _grid = Ui.Grid(560,
            (Tr("Program"), "Name", -3), (Tr("Boyut"), "SizeText", 90), (Tr("Son kullanım"), "LastUsedText", 115), (Tr("Kullanım (7 gün)"), "UseText", 135),
            (Tr("İşlemci yükü (7 gün)"), "LoadText", 160), (Tr("Başlangıç"), "StartupText", 135), (Tr("Çökme (30 gün)"), "CrashText", 125));
        string[] sort = { "Name", "Size", "LastUsedSort", "UseMinutes", "LoadMinutes", "StartupOn", "Crashes" };
        for (int i = 0; i < sort.Length; i++) _grid.Columns[i].SortMemberPath = sort[i];
        _grid.MouseDoubleClick += (_, _) => { if (_grid.SelectedItem is AppImpact a) Uninstall(a); };
        var btns = Ui.Row(
            Ui.Btn(Tr("Başlangıçtan çıkar"), (_, _) => { if (Sel() is AppImpact a) StartupOff(a); }),
            Ui.Btn(Tr("Kaldır…"), (_, _) => { if (Sel() is AppImpact a) Uninstall(a); }),
            Ui.Btn(Tr("Güncellemeler"), (_, _) => Go("updates"), right: 0));
        root.Children.Add(Ui.Card(Tr("BÜTÜN PROGRAMLAR"), _grid, btns,
            Tr("İşlemci yükü: işlemci meşgulken en çok onu kullanan programın bu olduğu süre (Performans Geçmişi kaydından). Kullanım: Ekran Süresi kaydından.")));

        Content = scroll;
        Loaded += async (_, _) => { if (_all.Count == 0) await Load(); };
    }

    private AppImpact? Sel()
    {
        if (_grid.SelectedItem is AppImpact a) return a;
        Sys.Info(Tr("Önce listeden bir program seç."));
        return null;
    }

    private static void Go(string page)
    {
        if (Application.Current.MainWindow is MainWindow mw) mw.Open(page);
    }

    private async Task Load()
    {
        if (_loading) return;
        _loading = true;
        _refresh.IsEnabled = false;
        _advice.Children.Clear();
        _status.Text = Tr("Hesaplanıyor…");
        try
        {
            _all = await Task.Run(() => AppImpactService.Load(s => Dispatcher.BeginInvoke(() => _status.Text = s)));
            Show();
        }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally { _loading = false; _refresh.IsEnabled = true; }
    }

    private void Show()
    {
        _count.Text = _all.Count.ToString();
        _countNote.Text = Tr("kurulu program");
        _size.Text = Fmt.Bytes(_all.Sum(a => a.Size));
        var big = _all.OrderByDescending(a => a.Size).FirstOrDefault();
        _sizeNote.Text = big != null ? Trf("En büyüğü {0} ({1})", big.Name, Fmt.Bytes(big.Size)) : "";
        var st = _all.Where(a => a.StartupOn).ToList();
        _startup.Text = st.Count.ToString();
        _startupNote.Text = Trf("{0} tanesini bu hafta hiç kullanmadın", st.Count(a => a.UseMinutes < 1));
        var unused = _all.Where(a => a.LastUsed is DateTime t && (DateTime.Now - t).TotalDays >= 90).ToList();
        _unused.Text = unused.Count.ToString();
        _unusedNote.Text = Trf("toplam {0} yer kaplıyor", Fmt.Bytes(unused.Sum(a => a.Size)));

        var view = CollectionViewSource.GetDefaultView(_all);
        _grid.ItemsSource = view;

        _advice.Children.Clear();
        var todo = _all.Where(a => a.AdviceKind.Length > 0).OrderByDescending(a => a.Weight).Take(10).ToList();
        _status.Text = todo.Count == 0 ? Tr("✓ Yük olan bir program görünmüyor.") : Trf("{0} program için öneri var.", _all.Count(a => a.AdviceKind.Length > 0));
        _status.Foreground = B(todo.Count == 0 ? "Good" : "TextSecondary");
        foreach (var a in todo) _advice.Children.Add(AdviceRow(a));
    }

    private UIElement AdviceRow(AppImpact a)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        Button? act = a.AdviceKind switch
        {
            "startup" => Ui.Btn(Tr("Başlangıçtan çıkar"), (_, _) => StartupOff(a), accent: true, right: 0),
            "uninstall" => Ui.Btn(Tr("Kaldır…"), (_, _) => Uninstall(a), right: 0),
            "update" => Ui.Btn(Tr("Güncellemeler"), (_, _) => Go("updates"), right: 0),
            "load" => Ui.Btn(Tr("Performans Geçmişi"), (_, _) => Go("perfhist"), right: 0),
            _ => null
        };
        if (act != null) { DockPanel.SetDock(act, Dock.Right); act.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(act); }
        var icon = a.AdviceKind switch { "startup" => "", "uninstall" => "", "update" => "", _ => "" };
        var ic = new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 18, Foreground = B(a.AdviceKind == "update" ? "Bad" : "Warn"), Margin = new Thickness(0, 2, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(ic, Dock.Left);
        row.Children.Add(ic);
        var text = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(new TextBlock { Text = a.Name, FontWeight = FontWeights.SemiBold, Foreground = B("TextPrimary"), TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = a.Advice, Style = Ui.St("Muted"), TextWrapping = TextWrapping.Wrap });
        row.Children.Add(text);
        return row;
    }

    private void StartupOff(AppImpact a)
    {
        var on = a.Startup.Where(s => s.Enabled).ToList();
        if (on.Count == 0) { Sys.Info(Trf("“{0}” açılışta başlamıyor.", a.Name)); return; }
        if (on.Any(s => !s.CanChange)) { Sys.Info(Tr("Bu öğe tüm kullanıcılar için kayıtlı; değiştirmek için yönetici modu gerekir.")); return; }
        int ok = on.Count(s => StartupService.SetEnabled(s, false));
        if (ok < on.Count) Sys.Info(Tr("Değişiklik yapılamadı. Bu öğe için yönetici modu gerekebilir."));
        a.AdviceKind = "";
        a.Advice = "";
        Show();
    }

    private static void Uninstall(AppImpact a)
    {
        // The Programs page does the uninstall: restore point, the program's own uninstaller, then its leftovers
        if (Application.Current.MainWindow is not MainWindow mw) return;
        mw.Open("apps");
        if (mw.Host.Content is ProgramsPage pp) pp.Find(a.Program);
    }
}
