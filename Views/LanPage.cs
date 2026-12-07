using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>"Who is on my Wi-Fi?" — devices on the home network as tiles, with maker, name, state and a new-device alert.</summary>
public class LanPage : UserControl
{
    private readonly Button _scan;
    private readonly TextBlock _status = Ui.Muted();
    private readonly TextBlock _online = new(), _onlineNote = new(), _known = new(), _knownNote = new(), _new = new(), _newNote = new();
    private readonly WrapPanel _tiles = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly WrapPanel _offTiles = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly Border _offCard;
    private bool _scanned;

    public LanPage()
    {
        _scan = Ui.Btn(Tr("Ağı tara"), async (_, _) => await Scan(), accent: true, right: 0);
        var root = Ui.Page(Tr("Ağdaki Cihazlar"),
            Tr("Ev ağına bağlı telefon, TV, yazıcı, modem gibi tüm cihazlar. Tanımadığın bir cihaz varsa Wi-Fi şifreni başkası kullanıyor olabilir. Cihazlara kendi adını verebilirsin; yeni biri bağlanınca haber verilebilir."),
            out var scroll, _scan);

        var alert = new ToggleButton
        {
            Content = AppSettings.Current.NewDeviceAlert ? Tr("Yeni cihaz bildirimi açık") : Tr("Yeni cihaz bildirimi kapalı"),
            IsChecked = AppSettings.Current.NewDeviceAlert, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = Tr("PC Asistan açıkken 15 dakikada bir ağı tarar; daha önce görülmemiş bir cihaz bağlanınca bildirim gösterir.")
        };
        alert.Click += (_, _) =>
        {
            bool on = alert.IsChecked == true;
            AppSettings.Current.NewDeviceAlert = on; AppSettings.Current.Save();
            if (on) LanScanner.StartWatch(); else LanScanner.StopWatch();
            alert.Content = on ? Tr("Yeni cihaz bildirimi açık") : Tr("Yeni cihaz bildirimi kapalı");
        };
        root.Children.Add(alert);
        root.Children.Add(_status);

        var tiles = new UniformGrid { Columns = 3 };
        tiles.Children.Add(Ui.Tile(Tr("ŞU AN BAĞLI"), _online, _onlineNote, "#3DD68C"));
        tiles.Children.Add(Ui.Tile(Tr("BİLİNEN CİHAZ"), _known, _knownNote, "#4F8CFF"));
        tiles.Children.Add(Ui.Tile(Tr("YENİ"), _new, _newNote, "#F5B83D"));
        root.Children.Add(tiles);
        root.Children.Add(Ui.Card(Tr("ŞU AN AĞDA"), _tiles));
        _offCard = Ui.Card(Tr("DAHA ÖNCE GÖRÜLEN, ŞU AN YOK"), _offTiles);
        _offCard.Visibility = Visibility.Collapsed;
        root.Children.Add(_offCard);
        root.Children.Add(Ui.Muted(Tr("Üretici adı cihazın ağ kartı adresinden (MAC) IEEE listesine bakılarak bulunur; liste bir kez indirilip bilgisayarda saklanır. Telefonlar gizlilik için çoğu zaman rastgele adres kullanır, bu yüzden üreticileri görünmez. Bazı cihazlar uyku modundayken görünmeyebilir.")));

        Content = scroll;
        Loaded += async (_, _) => { if (!_scanned) await Scan(); };
    }

    private async Task Scan()
    {
        _scan.IsEnabled = false;
        _status.Text = Tr("Ağ taranıyor… (yaklaşık 10 saniye; ilk seferde üretici listesi de indirilir)");
        _status.Visibility = Visibility.Visible;
        try
        {
            var (list, err) = await Task.Run(() => LanScanner.Scan(m => Dispatcher.BeginInvoke(() => _status.Text = m)));
            _scanned = true;
            Show(list);
            _status.Text = err ?? Trf("Son tarama {0:HH:mm:ss}.", DateTime.Now);
        }
        catch (Exception ex) { _status.Text = Tr("Taranamadı: ") + ex.Message; }
        finally { _scan.IsEnabled = true; }
    }

    private void Show(List<LanDevice> list)
    {
        var on = list.Where(d => d.Online).ToList();
        var off = list.Where(d => !d.Online).OrderByDescending(d => d.LastSeen).ToList();
        _online.Text = on.Count.ToString();
        _onlineNote.Text = Trf("{0} tanesi telefon/tablet olabilir", on.Count(d => d.Icon == ""));
        _known.Text = list.Count.ToString();
        _knownNote.Text = Tr("Bu bilgisayarın gördüğü tüm cihazlar");
        int nw = list.Count(d => d.IsNew);
        _new.Text = nw.ToString();
        _new.Foreground = Ui.Br(nw > 0 ? "Warn" : "TextPrimary");
        _newNote.Text = nw > 0 ? Tr("Tanıyor musun? Tanımıyorsan Wi-Fi şifreni değiştir.") : Tr("Yeni cihaz yok");
        _tiles.Children.Clear();
        foreach (var d in on) _tiles.Children.Add(Tile(d));
        _offTiles.Children.Clear();
        foreach (var d in off) _offTiles.Children.Add(Tile(d));
        _offCard.Visibility = off.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border Tile(LanDevice d)
    {
        var accent = d.IsNew ? Ui.Br("Warn") : d.Online ? Ui.Br("Accent") : Ui.Br("TextSecondary");
        var icon = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = Ui.Br("Track"), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = d.Icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var info = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        var nameRow = new WrapPanel();
        var name = new TextBlock { Text = d.DisplayName, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ui.Br("TextPrimary"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200, ToolTip = d.DisplayName };
        nameRow.Children.Add(name);
        if (d.IsNew)
            nameRow.Children.Add(new Border { Background = Ui.Br("Warn"), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = d.Badge, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.Black } });
        info.Children.Add(nameRow);
        info.Children.Add(new TextBlock { Text = d.Kind, Style = Ui.St("Muted") });
        info.Children.Add(new TextBlock { Text = $"{d.Ip}  ·  {d.VendorText}", Foreground = Ui.Br("TextSecondary"), FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 230, ToolTip = d.VendorText });
        var state = new TextBlock { Text = d.StateText, FontSize = 12, Margin = new Thickness(0, 2, 0, 0), Foreground = d.Online ? Ui.Br("Good") : Ui.Br("TextSecondary") };
        info.Children.Add(state);

        // actions
        var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        TextBlock Link(string text, Action act)
        {
            var t = new TextBlock { Text = text, Foreground = Ui.Br("Accent"), FontSize = 12, Margin = new Thickness(0, 0, 12, 0), Cursor = Cursors.Hand };
            t.MouseLeftButtonUp += (_, _) => act();
            return t;
        }
        var edit = new TextBox { Text = d.Name.Length > 0 ? d.Name : d.DisplayName, Visibility = Visibility.Collapsed, MinWidth = 180, Margin = new Thickness(0, 2, 0, 2) };
        info.Children.Insert(1, edit);
        void Commit()
        {
            LanScanner.Rename(d.Mac, edit.Text);
            d.Name = edit.Text.Trim();
            name.Text = d.DisplayName;
            edit.Visibility = Visibility.Collapsed; nameRow.Visibility = Visibility.Visible;
        }
        edit.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
            else if (e.Key == Key.Escape) { edit.Visibility = Visibility.Collapsed; nameRow.Visibility = Visibility.Visible; }
        };
        edit.LostKeyboardFocus += (_, _) => { if (edit.Visibility == Visibility.Visible) Commit(); };
        if (!d.IsMe)
            links.Children.Add(Link(Tr("Adlandır"), () => { nameRow.Visibility = Visibility.Collapsed; edit.Visibility = Visibility.Visible; edit.Focus(); edit.SelectAll(); }));
        if (!d.Online && !d.RandomMac)
            links.Children.Add(Link(Tr("Uyandır"), () =>
            {
                state.Text = LanScanner.Wake(d.Mac) ? Tr("Uyandırma sinyali gönderildi (cihaz destekliyorsa açılır).") : Tr("Gönderilemedi.");
            }));
        if (!d.Online)
            links.Children.Add(Link(Tr("Unut"), () => { LanScanner.Forget(d.Mac); _offTiles.Children.Remove(FindTile(d)); }));
        if (d.IsGateway)
            links.Children.Add(Link(Tr("Modem arayüzünü aç"), () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://" + d.Ip) { UseShellExecute = true }); } catch { }
            }));
        info.Children.Add(links);

        var dock = new DockPanel();
        dock.Children.Add(icon);
        dock.Children.Add(info);
        var tile = new Border
        {
            Width = 320, Margin = new Thickness(0, 8, 10, 0), Padding = new Thickness(14, 12, 14, 12), CornerRadius = new CornerRadius(10),
            Background = Ui.Br("WindowBg"), BorderBrush = d.IsNew ? Ui.Br("Warn") : Brushes.Transparent, BorderThickness = new Thickness(1),
            Child = dock, Tag = d.Mac, ToolTip = $"MAC: {d.Mac}\n" + Trf("İlk görülme: {0}", d.FirstSeenText) + (d.Host.Length > 0 ? "\n" + Trf("Ağdaki adı: {0}", d.Host) : "")
        };
        return tile;
    }

    private UIElement FindTile(LanDevice d) => _offTiles.Children.OfType<Border>().First(b => b.Tag as string == d.Mac);
}
