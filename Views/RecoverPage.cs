using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Getting a deleted file back: the places it usually still is, then Windows File Recovery with a simple form.</summary>
public class RecoverPage : UserControl
{
    private readonly TextBlock _bin = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _src = new() { MinWidth = 360 }, _dest = new() { MinWidth = 360 }, _kind = new() { MinWidth = 360 };
    private readonly TextBox _text = new() { MinWidth = 360, Visibility = Visibility.Collapsed };
    private readonly TextBlock _textLabel = new() { Visibility = Visibility.Collapsed };
    private readonly RadioButton _regular = new() { IsChecked = true }, _extensive = new();
    private readonly TextBlock _warn = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _cmd = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _start, _installBtn;
    private readonly TextBlock _toolState = new() { TextWrapping = TextWrapping.Wrap };
    private List<RecoverService.Volume> _vols = new();

    private static Brush B(string k) => Ui.Br(k);

    public RecoverPage()
    {
        var root = Ui.Page(Tr("Dosya Kurtarma"),
            Tr("Bir dosyayı yanlışlıkla mı sildin? Önce genelde hâlâ durduğu yerlere bakar; orada yoksa Microsoft'un ücretsiz Windows File Recovery aracını komut yazmadan, birkaç seçimle çalıştırır."),
            out var scroll);

        var urgent = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12), Background = new SolidColorBrush(Color.FromArgb(0x26, 0xF5, 0xB8, 0x3D)),
            Child = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Foreground = B("TextPrimary"),
                Text = Tr("Önemli: dosyanın silindiği sürücüye artık hiçbir şey kaydetme, indirme ya da kurma. Yeni her dosya silinenin üstüne yazılabilir ve kurtarma şansı düşer. Kurtarılanları başka bir sürücüye (USB bellek, harici disk) kaydet.")
            }
        };
        root.Children.Add(urgent);

        // ---- first look here
        var first = new StackPanel();
        first.Children.Add(Step("\uE74D", Tr("Geri Dönüşüm Kutusu"), _bin, Ui.Btn(Tr("Aç"), (_, _) => Diags.Open("shell:RecycleBinFolder"), right: 0)));
        first.Children.Add(Step("\uE81C", Tr("PC Asistan İşlem Geçmişi"), Ui.Muted(Tr("PC Asistan'ın temizlik ya da kaldırma sırasında taşıdığı dosyalar buradan geri alınabilir.")),
            Ui.Btn(Tr("Aç"), (_, _) => { if (Application.Current.MainWindow is MainWindow mw) mw.Open("history"); }, right: 0)));
        first.Children.Add(Step("\uE8A7", Tr("Önceki sürümler"), Ui.Muted(Tr("Dosyanın bulunduğu klasöre sağ tıkla → Özellikler → Önceki Sürümler. Dosya Geçmişi ya da Sistem Koruması açıksa eski bir kopyası orada olabilir.")), null));
        first.Children.Add(Step("\uE753", Tr("OneDrive, Google Drive, Dropbox"), Ui.Muted(Tr("Dosya eşitlenen bir klasördeyse bulutun kendi çöp kutusunda 30 gün (OneDrive) ya da daha uzun süre durur. Web sitesinden “Geri dönüşüm kutusu” / “Çöp kutusu”na bak.")),
            Ui.Btn(Tr("OneDrive çöp kutusu"), (_, _) => Diags.Open("https://onedrive.live.com/?v=recyclebin"), right: 0)));
        first.Children.Add(Step("\uE8C8", Tr("Programın kendi kopyası"), Ui.Muted(Tr("Word, Excel ve PowerPoint kaydedilmemiş belgeleri bir süre saklar: Dosya → Bilgi → Belgeyi Yönet → Kaydedilmemiş Belgeleri Kurtar.")), null));
        root.Children.Add(Ui.Card(Tr("ÖNCE BURALARA BAK"), first));

        // ---- winfr
        _installBtn = Ui.Btn(Tr("Ücretsiz kur (Microsoft Store)"), (_, _) => InstallTool(), accent: true, right: 0);
        var tool = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(_installBtn, Dock.Right);
        tool.Children.Add(_installBtn);
        _toolState.VerticalAlignment = VerticalAlignment.Center;
        tool.Children.Add(_toolState);

        var form = new Grid();
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        form.ColumnDefinitions.Add(new ColumnDefinition());
        int row = 0;
        void Add(string label, UIElement e, TextBlock? lbl = null)
        {
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var t = lbl ?? new TextBlock();
            t.Text = label; t.Foreground = B("TextPrimary"); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 6, 12, 6);
            Grid.SetRow(t, row); form.Children.Add(t);
            if (e is FrameworkElement fe) { fe.Margin = new Thickness(0, 6, 0, 6); fe.HorizontalAlignment = HorizontalAlignment.Left; }
            Grid.SetRow(e, row); Grid.SetColumn(e, 1); form.Children.Add(e);
            row++;
        }
        Add(Tr("Silindiği sürücü"), _src);
        Add(Tr("Ne arıyorsun?"), _kind);
        Add(Tr("Adı ya da klasörü"), _text, _textLabel);
        _regular.Content = Tr("Normal: yakın zamanda silinenler, hızlı");
        _extensive.Content = Tr("Kapsamlı: eskiden silinen, formatlanan, USB bellek ve SD kart; uzun sürer");
        _extensive.Margin = new Thickness(0, 4, 0, 0);
        Add(Tr("Tarama"), new StackPanel { Children = { _regular, _extensive } });
        Add(Tr("Kurtarılanların gideceği yer"), _dest);

        _start = Ui.Btn(Tr("Kurtarmayı başlat"), (_, _) => Start(), accent: true, right: 0);
        _start.HorizontalAlignment = HorizontalAlignment.Left;
        _start.Margin = new Thickness(0, 14, 0, 0);
        _cmd.Foreground = B("TextSecondary");
        _warn.Foreground = B("Warn");
        var winfr = new StackPanel { Children = { tool, form, _warn, _cmd, _start, _status } };
        root.Children.Add(Ui.Card(Tr("SİLİNEN DOSYAYI KURTAR"), winfr, null,
            Tr("Windows File Recovery, Microsoft'un ücretsiz kurtarma aracıdır. Bulduğu dosyaları seçtiğin sürücüde yeni bir klasöre kopyalar; asıl sürücüye dokunmaz.")));

        foreach (var k in RecoverService.Kinds) _kind.Items.Add(new ComboBoxItem { Content = k.Label, Tag = k });
        _kind.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => Update();
        _src.SelectionChanged += (_, _) => { AutoMode(); Update(); };
        _dest.SelectionChanged += (_, _) => Update();
        _text.TextChanged += (_, _) => Update();
        _regular.Checked += (_, _) => Update();
        _extensive.Checked += (_, _) => Update();

        Content = scroll;
        Loaded += async (_, _) => await Refresh();
    }

    private static UIElement Step(string icon, string title, UIElement body, Button? btn)
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        if (btn != null) { btn.VerticalAlignment = VerticalAlignment.Center; btn.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(btn, Dock.Right); row.Children.Add(btn); }
        var ic = new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = B("Accent"), Width = 36, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(ic, Dock.Left);
        row.Children.Add(ic);
        row.Children.Add(new StackPanel { Children = { new TextBlock { Text = title, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold }, body } });
        return row;
    }

    private async Task Refresh()
    {
        var (bin, vols, tool) = await Task.Run(() => (RecycleBin.Query(), RecoverService.Volumes(), RecoverService.Winfr));
        _bin.Text = bin.count > 0 ? Trf("{0} öğe, {1}. Silinen dosya genelde buradadır: aç, sağ tıkla → Geri yükle.", bin.count, Fmt.Bytes(bin.size)) : Tr("Boş. Shift+Delete ile silinen ya da USB bellekten silinen dosyalar buraya gelmez.");
        _bin.Foreground = B(bin.count > 0 ? "TextPrimary" : "TextSecondary");
        _bin.Style = bin.count > 0 ? null : Ui.St("Muted");
        _vols = vols;
        var srcSel = _src.SelectedIndex; var destSel = _dest.SelectedIndex;
        _src.Items.Clear(); _dest.Items.Clear();
        foreach (var v in vols) { _src.Items.Add(new ComboBoxItem { Content = v.Text, Tag = v }); _dest.Items.Add(new ComboBoxItem { Content = v.Text, Tag = v }); }
        _src.SelectedIndex = srcSel >= 0 && srcSel < vols.Count ? srcSel : 0;
        // destination: the drive with most free space that isn't the source
        _dest.SelectedIndex = destSel >= 0 && destSel < vols.Count ? destSel : vols.Count > 1 ? vols.IndexOf(vols.Where((v, i) => i != _src.SelectedIndex).OrderByDescending(v => v.Free).First()) : 0;
        bool have = tool != null;
        _toolState.Text = have ? Tr("✓ Windows File Recovery kurulu.") : Tr("Windows File Recovery kurulu değil. Ücretsizdir ve Microsoft Store'dan gelir (yaklaşık 10 MB).");
        _toolState.Foreground = B(have ? "Good" : "Warn");
        _installBtn.Visibility = have ? Visibility.Collapsed : Visibility.Visible;
        AutoMode();
        Update();
    }

    private RecoverService.Volume? Src => (_src.SelectedItem as ComboBoxItem)?.Tag as RecoverService.Volume;
    private RecoverService.Volume? Dest => (_dest.SelectedItem as ComboBoxItem)?.Tag as RecoverService.Volume;
    private RecoverKind Kind => (RecoverKind)((ComboBoxItem)_kind.SelectedItem).Tag;

    /// <summary>FAT/exFAT (USB sticks, SD cards) only work with the extensive mode.</summary>
    private void AutoMode()
    {
        if (Src is RecoverService.Volume s && !s.Format.Equals("NTFS", StringComparison.OrdinalIgnoreCase)) _extensive.IsChecked = true;
    }

    private string DestFolder(RecoverService.Volume d) => Path.Combine(d.Letter + "\\", Trf("Kurtarılan dosyalar {0:yyyy-MM-dd HH.mm}", DateTime.Now));

    private string? Problem()
    {
        if (Src is not RecoverService.Volume s || Dest is not RecoverService.Volume d) return Tr("Sürücü seç.");
        if (s.Letter == d.Letter) return Tr("Kurtarılanlar silindiği sürücüye kaydedilemez: başka bir sürücü seç (gerekirse bir USB bellek tak). Aynı sürücüye yazmak kurtarmak istediğin dosyaların üstüne yazabilir.");
        if (Kind.Key is "name" or "folder" && _text.Text.Trim().Length == 0) return Kind.Key == "name" ? Tr("Dosyanın adını (ya da bir kısmını) yaz.") : Tr("Klasörün yolunu yaz (örneğin C:\\Users\\Ad\\Desktop\\Proje).");
        if (_regular.IsChecked == true && !s.Format.Equals("NTFS", StringComparison.OrdinalIgnoreCase)) return Tr("Bu sürücü NTFS değil: yalnızca kapsamlı tarama çalışır.");
        return null;
    }

    private void Update()
    {
        bool named = Kind.Key is "name" or "folder";
        _text.Visibility = _textLabel.Visibility = named ? Visibility.Visible : Visibility.Collapsed;
        _textLabel.Text = Kind.Key == "folder" ? Tr("Klasörün yolu") : Tr("Dosya adı");
        var notes = new List<string>();
        if (Src is RecoverService.Volume s)
        {
            if (s.Ssd) notes.Add(Tr("Bu sürücü SSD: Windows silinen dosyaların yerini çoğunlukla hemen temizler (TRIM), kurtarma şansı düşüktür. Yine de denemeye değer."));
            if (_extensive.IsChecked == true) notes.Add(Trf("Kapsamlı tarama {0} boyutunda bir sürücüde saatler sürebilir.", Fmt.Bytes(s.Size)));
        }
        var p = Problem();
        if (p != null) notes.Insert(0, p);
        _warn.Text = string.Join("\n", notes);
        _warn.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _warn.Foreground = B(p != null ? "Bad" : "Warn");
        _start.IsEnabled = p == null && RecoverService.Winfr != null;
        _cmd.Text = p == null && Src is RecoverService.Volume src && Dest is RecoverService.Volume dst
            ? "winfr " + RecoverService.Args(src, DestFolder(dst), Kind, _text.Text, _extensive.IsChecked == true) : "";
    }

    private void Start()
    {
        if (Problem() != null || Src is not RecoverService.Volume s || Dest is not RecoverService.Volume d || RecoverService.Winfr is not string winfr) return;
        var dest = DestFolder(d);
        if (!Sys.Confirm(Trf("{0} sürücüsünde silinen dosyalar aranacak, bulunanlar şuraya kopyalanacak:\n{1}\n\nAyrı bir pencere açılacak; sorulursa “y” yazıp Enter'a bas. Başlatılsın mı?", s.Letter, dest))) return;
        var msg = RecoverService.Start(winfr, RecoverService.Args(s, dest, Kind, _text.Text, _extensive.IsChecked == true), dest);
        _status.Text = msg;
        _status.Foreground = B(msg.StartsWith("✓") ? "Good" : "Bad");
        if (msg.StartsWith("✓"))
        {
            var open = Ui.Btn(Tr("Klasörü aç"), (_, _) => Sys.OpenInExplorer(dest), right: 0);
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Margin = new Thickness(0, 8, 0, 0);
            if (_status.Parent is StackPanel sp && !sp.Children.OfType<Button>().Any(b => (string)b.Content == Tr("Klasörü aç"))) sp.Children.Add(open);
        }
    }

    private async void InstallTool()
    {
        if (!Sys.Confirm(Tr("Windows File Recovery Microsoft Store'dan kurulsun mu? Ayrı bir pencerede kurulur; bitince buraya dön."))) return;
        RecoverService.InstallWinfr();
        // wait for it to appear (up to 5 minutes)
        for (int i = 0; i < 100 && RecoverService.Winfr == null; i++) await Task.Delay(3000);
        await Refresh();
    }
}
