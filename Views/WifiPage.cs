using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public record RoomReading(string Name, double Dbm, double RxMbps, string Band, int Channel, string Ssid, DateTime Time);

/// <summary>Wi-Fi analyser: live signal meter, room-by-room measurements and a channel map with the least crowded channel.</summary>
public class WifiPage : UserControl
{
    private static readonly string RoomsFile = Path.Combine(History.Dir, "wifi-rooms.json");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly SignalMeter _meter = new() { Width = 220, Height = 220 };
    private readonly TextBlock _ssid = new() { FontSize = 20, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _band = Ui.Muted(), _rate = new() { FontSize = 14 }, _advice = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly LineChart _history = new() { Height = 110, Margin = new Thickness(0, 10, 0, 0) };
    private readonly List<(DateTime, double)> _samples = new();
    private readonly TextBox _roomName = new() { Width = 220, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _measure;
    private readonly StackPanel _rooms = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly ChannelMap _map = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly ToggleButton _b24 = new() { Content = "2,4 GHz", Margin = new Thickness(0, 0, 6, 0) }, _b5 = new() { Content = "5 GHz", Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _mapAdvice = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _mapNote = Ui.Muted();
    private readonly Button _rescan;
    private List<WifiNeighbor> _neighbors = new();
    private WifiInfo? _info;
    private bool _ticking;

    public WifiPage()
    {
        var root = Ui.Page(Tr("Wi-Fi Analizi"),
            Tr("Sinyal gücünü canlı izle, evin her odasında ölç ve çevredeki ağların hangi kanalları kullandığını gör. Modemin yerini ve kanalını seçmek için."),
            out var scroll);

        // --- live signal
        var right = new StackPanel { Margin = new Thickness(24, 10, 0, 0) };
        _ssid.Foreground = Ui.Br("TextPrimary");
        _rate.Foreground = Ui.Br("TextPrimary");
        _advice.Foreground = Ui.Br("TextPrimary");
        right.Children.Add(_ssid);
        right.Children.Add(_band);
        right.Children.Add(_rate);
        _history.Unit = " dBm"; _history.DateFormat = "HH:mm:ss"; _history.MinY = -95; _history.MaxY = -25;
        _history.LineColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
        right.Children.Add(_history);
        right.Children.Add(_advice);
        var live = new DockPanel();
        live.Children.Add(_meter);
        live.Children.Add(right);
        root.Children.Add(Ui.Card(Tr("CANLI SİNYAL"), live, null,
            Tr("Saniyede bir ölçülür. Dizüstü bilgisayarla evde dolaşırken bu göstergeye bak: -65 dBm'den iyisi rahat, -75'ten kötüsü sorunludur.")));

        // --- rooms
        _roomName.Text = Tr("Salon");
        _measure = Ui.Btn(Tr("Burayı ölç (5 sn)"), async (_, _) => await MeasureRoom(), accent: true);
        _roomName.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await MeasureRoom(); };
        var clear = Ui.Btn(Tr("Listeyi temizle"), (_, _) => { SaveRooms(new()); ShowRooms(); }, right: 0);
        var roomBox = new StackPanel();
        roomBox.Children.Add(Ui.Row(new TextBlock { Text = Tr("Oda adı:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = Ui.Br("TextPrimary") }, _roomName, _measure));
        roomBox.Children.Add(_rooms);
        root.Children.Add(Ui.Card(Tr("ODA ODA ÖLÇ"), roomBox, clear,
            Tr("Bilgisayarı bir odaya götür, oda adını yaz ve “Burayı ölç”e bas. Her oda sırayla eklenir; hangi odada Wi-Fi'nin zayıf olduğunu ve modemin ya da bir erişim noktasının nereye konması gerektiğini gösterir.")));

        // --- channel map
        _b24.Click += (_, _) => SetBand(false);
        _b5.Click += (_, _) => SetBand(true);
        _rescan = Ui.Btn(Tr("Yeniden tara"), async (_, _) => await Rescan(), right: 0);
        var mapHead = Ui.Row(_b24, _b5, _rescan);
        var mapBox = new StackPanel();
        mapBox.Children.Add(_map);
        _mapAdvice.Foreground = Ui.Br("TextPrimary");
        mapBox.Children.Add(_mapAdvice);
        _mapNote.Margin = new Thickness(0, 6, 0, 0);
        mapBox.Children.Add(_mapNote);
        root.Children.Add(Ui.Card(Tr("KANAL HARİTASI"), mapBox, mapHead,
            Tr("Her eğri bir ağ: yatayda kullandığı kanal, yükseklik sinyal gücü. Seninki kalın çizgiyle gösterilir. Üst üste binen ağlar birbirini yavaşlatır; yeşil alan önerilen kanal.")));

        Content = scroll;
        _timer.Tick += async (_, _) => await Tick();
        Loaded += async (_, _) => { _timer.Start(); ShowRooms(); await Tick(); await Rescan(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private async Task Tick()
    {
        if (_ticking) return;
        _ticking = true;
        try
        {
            var (info, _, _) = await Task.Run(() => NetHealthService.Wifi(false));
            _info = info;
            if (info?.Rssi is not int rssi)
            {
                _meter.Clear();
                _ssid.Text = Tr("Wi-Fi'ye bağlı değil");
                _band.Text = Tr("Kablolu bağlantıdaysan ya da Wi-Fi kapalıysa ölçülecek sinyal yok.");
                _rate.Text = ""; _advice.Text = "";
                return;
            }
            _meter.AnimateTo(rssi);
            _ssid.Text = info.Ssid;
            _band.Text = Trf("{0} · kanal {1} · {2}", info.Band, info.Channel, info.Standard);
            _rate.Text = Trf("Bağlantı hızı: ↓ {0:0} Mbps  ↑ {1:0} Mbps", info.RxMbps, info.TxMbps);
            _samples.Add((DateTime.Now, rssi));
            if (_samples.Count > 120) _samples.RemoveAt(0);
            _history.Points = _samples.ToList();
            _history.Refresh();
            _advice.Text = rssi >= -60 ? Tr("✓ Sinyal güçlü; bu noktada Wi-Fi tam hızına yakın çalışır.")
                : rssi >= -67 ? Tr("Sinyal iyi. Video ve oyun için yeterli.")
                : rssi >= -75 ? (info.Channel > 14 ? Tr("Sinyal orta: hız düşer, arada takılma olabilir. 5 GHz duvar ve kat arasından zor geçer; modeme yaklaşmak ya da bu odaya bir erişim noktası koymak fark eder.")
                                                   : Tr("Sinyal orta: hız düşer, arada takılma olabilir. Modeme yaklaşmak ya da modemi evin ortasına, yükseğe almak fark eder."))
                : Tr("Sinyal zayıf: kopmalar ve yavaşlık beklenir. Bu oda için mesh / erişim noktası ya da kablo en kalıcı çözüm.");
        }
        finally { _ticking = false; }
    }

    // ---------------- rooms ----------------
    private static List<RoomReading> LoadRooms()
    {
        try { return JsonSerializer.Deserialize<List<RoomReading>>(File.ReadAllText(RoomsFile)) ?? new(); }
        catch { return new(); }
    }

    private static void SaveRooms(List<RoomReading> list)
    {
        try { Directory.CreateDirectory(History.Dir); File.WriteAllText(RoomsFile, JsonSerializer.Serialize(list)); } catch { }
    }

    private async Task MeasureRoom()
    {
        var name = _roomName.Text.Trim();
        if (name.Length == 0) { _roomName.Focus(); return; }
        _measure.IsEnabled = false;
        try
        {
            var vals = new List<double>(); var rates = new List<double>(); WifiInfo? last = null;
            for (int i = 0; i < 5; i++)
            {
                _measure.Content = Trf("Ölçülüyor… {0}", 5 - i);
                var (info, _, _) = await Task.Run(() => NetHealthService.Wifi(false));
                if (info?.Rssi is int r) { vals.Add(r); rates.Add(info.RxMbps); last = info; }
                await Task.Delay(1000);
            }
            if (vals.Count == 0 || last == null) { Sys.Info(Tr("Wi-Fi'ye bağlı değilsin; ölçülemedi.")); return; }
            var list = LoadRooms();
            list.RemoveAll(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            list.Add(new RoomReading(name, vals.Average(), rates.Average(), last.Band, last.Channel, last.Ssid, DateTime.Now));
            SaveRooms(list);
            ShowRooms();
            _roomName.Text = "";
            _roomName.Focus();
        }
        finally { _measure.IsEnabled = true; _measure.Content = Tr("Burayı ölç (5 sn)"); }
    }

    private void ShowRooms()
    {
        _rooms.Children.Clear();
        var list = LoadRooms().OrderByDescending(r => r.Dbm).ToList();
        if (list.Count == 0)
        {
            _rooms.Children.Add(Ui.Muted(Tr("Henüz ölçüm yok.")));
            return;
        }
        foreach (var r in list)
        {
            var (lvl, color) = SignalMeter.Level(r.Dbm);
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = r.Name, Foreground = Ui.Br("TextPrimary"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var track = new Border { Height = 14, CornerRadius = new CornerRadius(7), Background = Ui.Br("Track"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var fill = new Border { Height = 14, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left };
            var bar = new Grid { Children = { track, fill }, Margin = new Thickness(0, 0, 16, 0) };
            bar.SizeChanged += (_, _) => fill.Width = Math.Max(14, (bar.ActualWidth - 16) * SignalMeter.Quality(r.Dbm));
            Grid.SetColumn(bar, 1); g.Children.Add(bar);
            var t = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Br("TextSecondary") };
            t.Inlines.Add(new System.Windows.Documents.Run($"{r.Dbm:0} dBm  {lvl}") { Foreground = new SolidColorBrush(color), FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new System.Windows.Documents.Run(Trf("  ·  {0:0} Mbps · {1} k{2}", r.RxMbps, r.Band, r.Channel)));
            Grid.SetColumn(t, 2); g.Children.Add(t);
            var del = new TextBlock { Text = "✕", Foreground = Ui.Br("TextSecondary"), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), ToolTip = Tr("Sil") };
            del.MouseLeftButtonUp += (_, _) => { var l = LoadRooms(); l.RemoveAll(x => x.Name == r.Name); SaveRooms(l); ShowRooms(); };
            Grid.SetColumn(del, 3); g.Children.Add(del);
            _rooms.Children.Add(g);
        }
        var worst = list[^1];
        if (list.Count >= 2 && worst.Dbm < -72)
            _rooms.Children.Add(new TextBlock
            {
                Text = Trf("En zayıf yer: {0} ({1:0} dBm). Modemi bu odaya doğru yaklaştırmak ya da araya bir erişim noktası / mesh koymak en çok burada fark eder.", worst.Name, worst.Dbm),
                TextWrapping = TextWrapping.Wrap, Foreground = Ui.Br("TextPrimary"), Margin = new Thickness(0, 8, 0, 0)
            });
    }

    // ---------------- channel map ----------------
    private async Task Rescan()
    {
        _rescan.IsEnabled = false;
        try
        {
            await Task.Run(NetHealthService.Rescan);
            await Task.Delay(3500);
            var (info, neighbors, note) = await Task.Run(NetHealthService.Wifi);
            _neighbors = neighbors;
            _info = info ?? _info;
            _mapNote.Text = note ?? Trf("{0} ağ görüldü · {1:HH:mm:ss}", neighbors.Count, DateTime.Now);
            if (_b24.IsChecked != true && _b5.IsChecked != true) SetBand(info?.Channel > 14);
            else SetBand(_b5.IsChecked == true);
        }
        finally { _rescan.IsEnabled = true; }
    }

    private void SetBand(bool five)
    {
        _b24.IsChecked = !five; _b5.IsChecked = five;
        var nets = _neighbors.Select(n => new ChannelMap.Net(n.Ssid, n.Channel, n.Rssi, n.Mine)).ToList();
        var mine = nets.FirstOrDefault(n => n.Mine && (five ? n.Channel > 14 : n.Channel <= 14));
        var best = ChannelMap.BestChannel(nets, five, includeDfs: false);
        _map.FiveGhz = five;
        _map.Networks = nets;
        _map.Suggested = best;
        _map.Refresh();
        var inBand = nets.Where(n => !n.Mine && (five ? n.Channel > 14 : n.Channel <= 14)).ToList();
        string text;
        if (five)
        {
            var dfs = ChannelMap.BestChannel(nets, true, includeDfs: true);
            int same = mine == null ? 0 : inBand.Count(n => n.Channel == mine.Channel && n.Rssi > -85);
            text = (mine != null ? Trf("Senin ağın kanal {0}'de; aynı kanalda {1} ağ daha var. ", mine.Channel, same) : "") +
                   Trf("Önerilen kanal: {0}.", best) +
                   (dfs != best ? Trf(" Modemin destekliyorsa {0} de boş (radar kanalı: açılışta 1–10 dakika tarama yapar).", dfs) : "") +
                   Tr(" Kanalı modem arayüzünden değiştirirsin (Kablosuz > 5 GHz > Kanal).");
        }
        else
        {
            int overlap = mine == null ? 0 : NetHealthService.Crowding(_neighbors, mine.Channel);
            text = (mine != null ? Trf("Senin ağın kanal {0}'de; çakışan {1} ağ var. ", mine.Channel, overlap) : "") +
                   Trf("Önerilen kanal: {0}. 2,4 GHz'de yalnızca 1, 6 ve 11 birbirine karışmaz; aradaki kanallar iki tarafı birden etkiler.", best) +
                   (inBand.Count > 15 ? Tr(" Çevren çok kalabalık; mümkünse 5 GHz kullan.") : "");
        }
        _mapAdvice.Text = inBand.Count == 0 && mine == null ? Tr("Bu bantta görünen ağ yok.") : text;
    }
}
