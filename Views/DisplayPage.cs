using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Display troubleshooter: refresh rate stuck at 60 Hz, blurry resolution or text, missing graphics driver, second monitor, HDR, screen tests.</summary>
public class DisplayPage : UserControl
{
    private readonly CheckList _checks;
    private readonly DataGrid _grid;
    private readonly ComboBox _modes = new() { MinWidth = 230, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _topo = Ui.Muted();
    private readonly Button _hdr;
    private List<MonitorInfo> _mons = new();

    private static Brush B(string k) => Ui.Br(k);

    public DisplayPage()
    {
        DisplayService.ApplyWithConfirm = ApplyWithConfirm;
        var all = Ui.Btn(Tr("Hepsini kontrol et"), async (_, _) => await CheckAll(), accent: true, right: 0);
        var root = Ui.Page(Tr("Ekran"),
            Tr("Monitör 60 Hz'de mi takılı kaldı, yazılar bulanık mı, ikinci ekran görünmüyor mu, ekran kararıyor mu? Ekranları, çözünürlüğü, yenileme hızını ve ekran kartı sürücüsünü kontrol eder; tek tıkla düzeltir."),
            out var scroll, all);

        _checks = new CheckList(DisplayService.Check) { Idle = Tr("“Hepsini kontrol et”e bas.") };
        _checks.Done += _ => Load();
        root.Children.Add(Ui.Card(Tr("KONTROL"), _checks, Ui.Btn(Tr("Ekran ayarları"), (_, _) => Diags.Open("ms-settings:display"), right: 0),
            Tr("Çözünürlük ya da yenileme hızı değiştiğinde ekran bir an kararabilir. Değişiklikten sonra 15 saniye içinde onaylamazsan eski ayara kendiliğinden döner.")));

        // ---- monitors
        _grid = Ui.Grid(220, (Tr("Ekran"), "Title", -3), (Tr("Bağlantı"), "Connection", 120), (Tr("Boyut"), "SizeText", 70), (Tr("Çözünürlük"), "ResText", 120),
            (Tr("Yenileme"), "HzText", 150), (Tr("Ölçek"), "ScaleText", 70), ("HDR", "HdrText", 110), ("", "Role", 90));
        _grid.SelectionMode = DataGridSelectionMode.Single;
        _grid.SelectionChanged += (_, _) => FillModes();
        _hdr = Ui.Btn(Tr("HDR aç / kapat"), async (_, _) => await ToggleHdr(), right: 0);
        var modeRow = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        modeRow.Children.Add(new TextBlock { Text = Tr("Ayar:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = B("TextPrimary") });
        modeRow.Children.Add(_modes);
        modeRow.Children.Add(Ui.Btn(Tr("Uygula"), async (_, _) => await ApplySelected(), accent: true));
        modeRow.Children.Add(_hdr);
        _status.Foreground = B("TextSecondary");
        root.Children.Add(Ui.Card(Tr("EKRANLAR"), new StackPanel { Children = { _grid, modeRow, _status } }, null,
            Tr("Listeden bir ekran seç; ekranın kabul ettiği tüm çözünürlük ve yenileme hızlarından birini seçip uygulayabilirsin.")));

        // ---- projection
        var topo = new WrapPanel();
        foreach (var (t, label) in new[] { (1, Tr("Yalnızca bu ekran")), (2, Tr("Yinele")), (4, Tr("Genişlet")), (8, Tr("Yalnızca ikinci ekran")) })
            topo.Children.Add(Ui.Btn(label, async (_, _) => await SetTopology(t, label)));
        topo.Children.Add(Ui.Btn(Tr("Ekran kartını sıfırla"), (_, _) => ResetGraphics(), right: 0));
        _topo.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(Ui.Card(Tr("İKİNCİ EKRAN VE GÖRÜNTÜ"), new StackPanel { Children = { topo, _topo } }, null,
            Tr("İkinci ekran görünmüyorsa önce “Genişlet”e bas: Windows ekranları yeniden arar. Görüntü donduysa ya da siyah kaldıysa “Ekran kartını sıfırla” (Win+Ctrl+Shift+B) çoğu zaman düzeltir.")));

        // ---- tests
        var tests = Ui.Row(
            Ui.Btn(Tr("Ölü piksel testi"), (_, _) => Test(false)),
            Ui.Btn(Tr("Hareket ve akıcılık testi"), (_, _) => Test(true), right: 0));
        root.Children.Add(Ui.Card(Tr("EKRAN TESTLERİ"), tests, null,
            Tr("Ölü piksel testi ekranı tek renkle doldurur: tıkla ya da boşluğa bas, sonraki renge geçer; farklı renkte kalan nokta varsa o piksel bozuktur. Hareket testi ekranın saniyede kaç kare gösterdiğini ölçer. Testler seçili ekranda açılır, çıkmak için Esc.")));

        // ---- tips
        var tips = new StackPanel();
        foreach (var (h, t) in new[]
        {
            (Tr("Monitörün kutusunda 144 Hz yazıyor ama burada 60 Hz görünüyor"),
             Tr("Kabloyu masaüstünde ekran kartının girişine tak (anakartın girişine değil); DisplayPort ya da yüksek hızlı HDMI 2.0/2.1 kablo kullan; monitörün kendi menüsünde doğru girişi ve “yüksek yenileme” ayarını aç. Sonra burada yeniden kontrol et.")),
            (Tr("İkinci ekran hiç görünmüyor"),
             Tr("Monitörün açık ve doğru girişte (HDMI 1, DP…) olduğundan emin ol, kabloyu iki ucundan çıkarıp tak, sonra “Genişlet”e bas. Hâlâ yoksa ekran kartı sürücüsünü güncelle.")),
            (Tr("Ekran titriyor ya da ara ara kararıyor"),
             Tr("Kabloyu ve fişi kontrol et, yenileme hızını bir kademe düşürüp dene, ekran kartı sürücüsünü güncelle. Yalnızca bir uygulamada oluyorsa o uygulamanın donanım hızlandırmasını kapat.")),
            (Tr("Yazılar çok küçük ya da çok büyük"),
             Tr("Ekran ayarlarında “Ölçek”i değiştir (genellikle Windows'un önerdiği değer en iyisidir). Yalnızca bir uygulama bulanıksa o uygulamayı kapatıp aç.")),
        })
        {
            tips.Children.Add(new TextBlock { Text = h, FontWeight = FontWeights.SemiBold, Foreground = B("TextPrimary"), Margin = new Thickness(0, 6, 0, 2), TextWrapping = TextWrapping.Wrap });
            tips.Children.Add(Ui.Muted(t));
        }
        root.Children.Add(Ui.Card(Tr("İPUÇLARI"), tips));

        Content = scroll;
        Loaded += async (_, _) => { if (_grid.ItemsSource == null) await CheckAll(); };
    }

    private async Task CheckAll() => await _checks.Run();

    private async void Load()
    {
        var (mons, topo) = await Task.Run(() => (DisplayService.Monitors(), DisplayService.Topology()));
        var sel = (_grid.SelectedItem as MonitorInfo)?.Device;
        _mons = mons;
        _grid.ItemsSource = mons;
        _grid.SelectedItem = mons.FirstOrDefault(m => m.Device == sel) ?? mons.FirstOrDefault();
        _topo.Text = mons.Count <= 1 ? Tr("Şu an 1 ekran açık.")
            : Trf("Şu an {0} ekran açık · {1}.", mons.Count, topo == 2 ? Tr("aynı görüntü (yinele)") : Tr("masaüstü genişletilmiş"));
    }

    private MonitorInfo? Selected => _grid.SelectedItem as MonitorInfo ?? _mons.FirstOrDefault();

    private void FillModes()
    {
        var m = Selected;
        _modes.ItemsSource = m?.Modes.OrderByDescending(x => x.Area).ThenByDescending(x => x.Hz).Select(x => x.Text).ToList();
        if (m?.Current is { } c) _modes.SelectedItem = c.Text;
        _hdr.IsEnabled = m?.HdrSupported == true;
        _hdr.Content = m?.HdrOn == true ? Tr("HDR'ı kapat") : Tr("HDR'ı aç");
    }

    private void Say(string msg)
    {
        _status.Text = msg;
        _status.Foreground = B(msg.StartsWith("✓") ? "Good" : msg.StartsWith("✗") ? "Bad" : "TextSecondary");
    }

    private async Task ApplySelected()
    {
        if (Selected is not MonitorInfo m || _modes.SelectedItem is not string text) return;
        var mode = m.Modes.FirstOrDefault(x => x.Text == text);
        if (mode == null || mode == m.Current) { Say(Tr("Bu ayar zaten kullanılıyor.")); return; }
        var msg = await Task.Run(() => ApplyWithConfirm(m, mode));
        Say(msg);
        await CheckAll();
    }

    /// <summary>Tries the mode, asks whether the picture is fine for 15 seconds, then keeps it or goes back.</summary>
    private string ApplyWithConfirm(MonitorInfo m, DisplayMode mode)
    {
        var err = DisplayService.TryMode(m.Device, mode);
        if (err != null) return "✗ " + err;
        bool keep = Application.Current.Dispatcher.Invoke(() => KeepDialog.Ask(Trf("{0}: {1}", m.Title, mode.Text)));
        if (keep) return DisplayService.Keep(m, mode);
        DisplayService.Revert(m.Device);
        return Tr("Eski ayara dönüldü.");
    }

    private async Task SetTopology(int t, string label)
    {
        int before = DisplayService.Topology();
        if (before == t) { Say(Trf("Zaten “{0}” kullanılıyor.", label)); return; }
        var err = await Task.Run(() => DisplayService.SetTopology(t));
        if (err != null) { Say("✗ " + err); return; }
        await Task.Delay(1500);
        if (!KeepDialog.Ask(label))
        {
            if (before != 0) DisplayService.SetTopology(before);
            Say(Tr("Eski görünüme dönüldü."));
        }
        else
        {
            ActionLog.Add(ActionKind.Other, Trf("Ekran görünümü: {0}", label));
            Say(Trf("✓ Görünüm: {0}.", label));
        }
        await CheckAll();
    }

    private async Task ToggleHdr()
    {
        if (Selected is not MonitorInfo m || !m.HdrSupported) return;
        var msg = await Task.Run(() => DisplayService.SetHdr(m, !m.HdrOn));
        Say(msg);
        await CheckAll();
    }

    private void ResetGraphics()
    {
        if (!Sys.Confirm(Tr("Ekran kartı sürücüsü yeniden başlatılsın mı? Ekran bir iki saniye kararıp geri gelir; açık işlerin kaybolmaz."))) return;
        Say(DisplayService.ResetGraphics());
    }

    private void Test(bool motion)
    {
        var m = Selected;
        new ScreenTestWindow(motion, m).Show();
    }
}

/// <summary>“Can you see the picture?” with a countdown: no answer means no (the old setting comes back).</summary>
public class KeepDialog : Window
{
    private bool _keep;
    private int _left = 15;

    private KeepDialog(string what)
    {
        Title = "PC Asistan";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Ui.Br("CardBg");
        var count = new TextBlock { Style = Ui.St("Muted"), Margin = new Thickness(0, 6, 0, 16) };
        void Tick() => count.Text = Trf("{0} saniye içinde eski ayara dönülecek.", _left);
        Tick();
        var keep = Ui.Btn(Tr("Değişikliği koru"), (_, _) => { _keep = true; Close(); }, accent: true);
        var back = Ui.Btn(Tr("Geri al"), (_, _) => Close(), right: 0);
        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 20), MaxWidth = 460,
            Children =
            {
                new TextBlock { Text = Tr("Görüntü düzgün mü?"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Ui.Br("TextPrimary") },
                new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Br("TextSecondary"), Margin = new Thickness(0, 6, 0, 0) },
                count,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { keep, back } }
            }
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { _left--; if (_left <= 0) Close(); else Tick(); };
        Loaded += (_, _) => { timer.Start(); keep.Focus(); };
        Closed += (_, _) => timer.Stop();
        Loc.Attach(this);
    }

    public static bool Ask(string what)
    {
        var d = new KeepDialog(what);
        if (Application.Current.MainWindow is { IsVisible: true } owner) d.Owner = owner;
        d.ShowDialog();
        return d._keep;
    }
}

/// <summary>Full-screen tests on one monitor: solid colours for dead pixels, or a moving block that also measures frames per second.</summary>
public class ScreenTestWindow : Window
{
    private static readonly Color[] Colors =
    {
        System.Windows.Media.Colors.Black, System.Windows.Media.Colors.White, Color.FromRgb(255, 0, 0), Color.FromRgb(0, 255, 0),
        Color.FromRgb(0, 0, 255), Color.FromRgb(128, 128, 128)
    };
    private int _i;
    private readonly bool _motion;
    private readonly Canvas _canvas = new();
    private readonly Border _block = new() { Width = 80, Height = 80, Background = Brushes.White, CornerRadius = new CornerRadius(6) };
    private readonly TextBlock _hint = new() { Foreground = Brushes.Gray, FontSize = 16, Margin = new Thickness(24) };
    private int _frames;
    private DateTime _since = DateTime.Now, _start = DateTime.Now;

    public ScreenTestWindow(bool motion, MonitorInfo? on)
    {
        _motion = motion;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Brushes.Black;
        Cursor = motion ? null : System.Windows.Input.Cursors.None;
        if (on != null)
        {
            // Put the window on that monitor first; maximizing then fills it
            var scale = on.Scale > 0 ? on.Scale / 100.0 : 1;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = on.X / scale + 50; Top = on.Y / scale + 50; Width = 400; Height = 300;
        }
        _hint.Text = motion ? Tr("Kutu düzgün ve akıcı kaymalı. Takılma ya da iz bırakma varsa yenileme hızını kontrol et. Çıkmak için Esc.")
                            : Tr("Tıkla ya da boşluğa bas: sonraki renk. Çıkmak için Esc.");
        _canvas.Children.Add(_hint);
        if (motion)
        {
            _canvas.Children.Add(_block);
            System.Windows.Media.CompositionTarget.Rendering += OnFrame;
        }
        Content = _canvas;
        Loaded += (_, _) => WindowState = WindowState.Maximized;
        KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) Close();
            else if (!_motion && e.Key is System.Windows.Input.Key.Space or System.Windows.Input.Key.Right or System.Windows.Input.Key.Enter) Next();
        };
        MouseLeftButtonDown += (_, _) => { if (!_motion) Next(); };
        Closed += (_, _) => System.Windows.Media.CompositionTarget.Rendering -= OnFrame;
        if (!motion) Background = new SolidColorBrush(Colors[0]);
    }

    private void Next()
    {
        _i++;
        if (_i >= Colors.Length) { Close(); return; }
        Background = new SolidColorBrush(Colors[_i]);
        _hint.Visibility = Visibility.Collapsed;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        _frames++;
        var now = DateTime.Now;
        // One full sweep across the screen every 2 seconds
        double w = Math.Max(1, ActualWidth - _block.Width), t = (now - _start).TotalSeconds % 4;
        double x = t < 2 ? w * t / 2 : w * (4 - t) / 2;
        Canvas.SetLeft(_block, x);
        Canvas.SetTop(_block, ActualHeight / 2 - _block.Height / 2);
        if ((now - _since).TotalSeconds >= 1)
        {
            _hint.Text = Trf("Saniyede {0} kare gösteriliyor. Kutu düzgün ve akıcı kaymalı; takılma ya da iz bırakma varsa yenileme hızını kontrol et. Çıkmak için Esc.", (int)Math.Round(_frames / (now - _since).TotalSeconds));
            _frames = 0; _since = now;
        }
    }
}
