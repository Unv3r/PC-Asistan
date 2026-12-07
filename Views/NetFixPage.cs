using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Network troubleshooter: draws the path PC → link → router → provider → internet → DNS, colours the broken link,
/// measures latency under load and offers one-click repairs.</summary>
public class NetFixPage : UserControl
{
    private readonly Grid _path = new() { Margin = new Thickness(0, 18, 0, 6) };
    private readonly Dictionary<string, (Border circle, TextBlock icon, TextBlock value)> _nodes = new();
    private readonly Dictionary<string, Rectangle> _links = new();
    private readonly Border _verdict = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _verdictTitle = new() { FontSize = 16, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _verdictText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly StackPanel _details = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _checkBtn = new();
    private readonly Button _bloatBtn = new();
    private readonly TextBlock _bloatIdle = new(), _bloatLoaded = new(), _bloatGrade = new(), _bloatNote = new();
    private readonly TextBlock _repairStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly List<Button> _repairButtons = new();
    private bool _busy;

    private static readonly (string key, string icon)[] Nodes =
    {
        ("pc", ""), ("link", ""), ("router", ""), ("isp", ""), ("net", ""), ("dns", "")
    };

    private Brush B(string k) => (Brush)FindResource(k);

    public NetFixPage()
    {
        var root = new StackPanel { Margin = new Thickness(28, 24, 16, 16) };
        root.Children.Add(new TextBlock { Text = Tr("Ağ Sorun Giderici"), Style = (Style)FindResource("PageTitle") });
        root.Children.Add(new TextBlock
        {
            Text = Tr("İnternet yavaşsa ya da kopuyorsa sorunun nerede olduğunu bulur: bu bilgisayar, Wi-Fi, modem, operatör ya da DNS. Altta tek tıkla onarım araçları var."),
            Style = (Style)FindResource("PageSubtitle"), TextWrapping = TextWrapping.Wrap
        });

        // --- Path card
        var card = new StackPanel();
        var head = new DockPanel();
        _checkBtn.Content = Tr("Bağlantımı kontrol et");
        _checkBtn.Style = (Style)FindResource("AccentBtn");
        _checkBtn.Click += async (_, _) => await Check();
        DockPanel.SetDock(_checkBtn, Dock.Right);
        head.Children.Add(_checkBtn);
        head.Children.Add(new TextBlock { Text = Tr("BAĞLANTI YOLU"), Style = (Style)FindResource("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        card.Children.Add(head);
        BuildPath();
        card.Children.Add(_path);
        _verdict.Child = new StackPanel { Children = { _verdictTitle, _verdictText } };
        card.Children.Add(_verdict);
        card.Children.Add(_details);
        root.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = card });

        // --- Latency under load
        var bloat = new StackPanel();
        var bh = new DockPanel();
        _bloatBtn.Content = Tr("Ölç (yaklaşık 15 sn)");
        _bloatBtn.Click += async (_, _) => await MeasureBloat();
        DockPanel.SetDock(_bloatBtn, Dock.Right);
        bh.Children.Add(_bloatBtn);
        bh.Children.Add(new TextBlock { Text = Tr("YÜK ALTINDA GECİKME (OYUN, GÖRÜNTÜLÜ ARAMA)"), Style = (Style)FindResource("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        bloat.Children.Add(bh);
        bloat.Children.Add(new TextBlock
        {
            Text = Tr("Biri bir şey indirirken oyunun takılıyor ya da görüntülü arama donuyorsa sebep genelde budur: hat dolunca modem paketleri sıraya sokar ve gecikme fırlar. Önce boştaki, sonra indirme sürerken gecikme ölçülür."),
            Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 12)
        });
        var tiles = new UniformGrid { Columns = 3 };
        tiles.Children.Add(Tile(Tr("BOŞTA"), _bloatIdle, "ms", "#3DD68C"));
        tiles.Children.Add(Tile(Tr("İNDİRME SÜRERKEN"), _bloatLoaded, "ms", "#F5B83D"));
        tiles.Children.Add(Tile(Tr("NOT"), _bloatGrade, "", "#4F8CFF", last: true));
        bloat.Children.Add(tiles);
        _bloatNote.TextWrapping = TextWrapping.Wrap; _bloatNote.Margin = new Thickness(0, 10, 0, 0); _bloatNote.Foreground = B("TextPrimary");
        bloat.Children.Add(_bloatNote);
        root.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = bloat });

        // --- Repairs
        var rep = new StackPanel();
        var rh = new DockPanel();
        var quick = new Button { Content = Tr("Hızlı onarım"), Style = (Style)FindResource("AccentBtn"), IsEnabled = Sys.IsAdmin,
            ToolTip = Tr("Sırayla: DNS önbelleği, IP adresi, yerel ağ önbelleği ve ağ kartı. Sonra bağlantıyı yeniden kontrol eder.") };
        ToolTipService.SetShowOnDisabled(quick, true);
        quick.Click += async (_, _) => await QuickFix();
        _repairButtons.Add(quick);
        DockPanel.SetDock(quick, Dock.Right);
        rh.Children.Add(quick);
        rh.Children.Add(new TextBlock { Text = Tr("AĞI ONAR"), Style = (Style)FindResource("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        rep.Children.Add(rh);
        if (!Sys.IsAdmin)
            rep.Children.Add(new TextBlock { Text = Tr("Çoğu onarım yönetici modu ister (sol alttaki “Yönetici olarak aç”)."), Style = (Style)FindResource("Muted"), Margin = new Thickness(0, 6, 0, 0) });
        for (int i = 0; i < NetDiagService.Repairs.Length; i++)
            rep.Children.Add(RepairRow(NetDiagService.Repairs[i], i < NetDiagService.Repairs.Length - 1));
        _repairStatus.Foreground = B("TextPrimary");
        rep.Children.Add(_repairStatus);
        root.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = rep });

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
    }

    private Border Tile(string title, TextBlock value, string unit, string color, bool last = false)
    {
        value.Text = "–"; value.Style = (Style)FindResource("BigValue"); value.Margin = new Thickness(0, 6, 0, 0);
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) });
        sp.Children.Add(value);
        if (unit.Length > 0) sp.Children.Add(new TextBlock { Text = unit, Style = (Style)FindResource("Muted") });
        return new Border { CornerRadius = new CornerRadius(10), Background = B("WindowBg"), Padding = new Thickness(16), Margin = new Thickness(0, 0, last ? 0 : 10, 0), Child = sp };
    }

    private void BuildPath()
    {
        for (int i = 0; i < Nodes.Length; i++)
        {
            _path.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (key, icon) = Nodes[i];
            // connector to the next node, drawn behind the circles
            if (i < Nodes.Length - 1)
            {
                var line = new Rectangle { Height = 4, RadiusX = 2, RadiusY = 2, Fill = B("Track"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 28, 0, 0) };
                                // spans from this centre to the next centre
                line.HorizontalAlignment = HorizontalAlignment.Stretch;
                var holder = new Grid();
                holder.ColumnDefinitions.Add(new ColumnDefinition());
                holder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                holder.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(line, 1);
                holder.Children.Add(line);
                Grid.SetColumn(holder, i); Grid.SetColumnSpan(holder, 2);
                Panel.SetZIndex(holder, 0);
                _path.Children.Add(holder);
                _links[key] = line;
            }
            var iconTb = new TextBlock
            {
                Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 24,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = B("TextSecondary")
            };
            var circle = new Border
            {
                Width = 60, Height = 60, CornerRadius = new CornerRadius(30), Background = B("WindowBg"),
                BorderBrush = B("Track"), BorderThickness = new Thickness(3), Child = iconTb
            };
            var title = new TextBlock { Text = Tr(StepTitle(key)), Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            var value = new TextBlock { Text = " ", Style = (Style)FindResource("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
            var sp = new StackPanel { Children = { circle, title, value } };
            Grid.SetColumn(sp, i);
            Panel.SetZIndex(sp, 1);
            _path.Children.Add(sp);
            _nodes[key] = (circle, iconTb, value);
        }
    }

    private static string StepTitle(string key) => key switch
    {
        "pc" => "Bilgisayar", "link" => "Wi-Fi / Kablo", "router" => "Modem", "isp" => "Operatör", "net" => "İnternet", _ => "DNS"
    };

    private Brush StateBrush(HopState s) => s switch
    {
        HopState.Ok => B("Good"), HopState.Warn => B("Warn"), HopState.Bad => B("Bad"), HopState.Running => B("Accent"), _ => B("Track")
    };

    private void Show(List<DiagStep> steps)
    {
        for (int i = 0; i < Nodes.Length; i++)
        {
            var key = Nodes[i].key;
            var s = steps.FirstOrDefault(x => x.Key == key);
            if (s == null) continue;
            var (circle, icon, value) = _nodes[key];
            var br = StateBrush(s.State);
            circle.BorderBrush = br;
            icon.Foreground = s.State is HopState.Pending or HopState.Skipped ? B("TextSecondary") : br;
            value.Text = s.State == HopState.Running ? Tr("ölçülüyor…") : s.Value.Length > 0 ? s.Value : " ";
            if (key == "link" && s.Value.EndsWith("bps")) icon.Text = "";
            if (_links.TryGetValue(key, out var line))
            {
                var next = steps.FirstOrDefault(x => x.Key == Nodes[i + 1].key);
                line.Fill = s.State is HopState.Ok or HopState.Warn && next != null && next.State is not HopState.Pending and not HopState.Running
                    ? StateBrush(next.State is HopState.Skipped ? HopState.Ok : next.State) : B("Track");
            }
        }
        _details.Children.Clear();
        foreach (var s in steps.Where(s => s.Detail.Length > 0))
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            var dot = new Ellipse { Width = 9, Height = 9, Fill = StateBrush(s.State), Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            row.Children.Add(dot);
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = B("TextSecondary") };
            t.Inlines.Add(new System.Windows.Documents.Run(s.Title + ": ") { Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new System.Windows.Documents.Run(s.Detail));
            row.Children.Add(t);
            _details.Children.Add(row);
        }
    }

    private async Task Check()
    {
        if (_busy) return;
        _busy = true;
        _checkBtn.IsEnabled = false;
        _verdict.Visibility = Visibility.Collapsed;
        try
        {
            var steps = await Task.Run(() => NetDiagService.Run(s =>
            {
                var copy = s.Select(x => new DiagStep { Key = x.Key, Title = x.Title, State = x.State, Value = x.Value, Detail = x.Detail }).ToList();
                Dispatcher.BeginInvoke(() => Show(copy));
            }, CancellationToken.None));
            Show(steps);
            var (state, title, text) = NetDiagService.Verdict(steps);
            var br = StateBrush(state);
            _verdict.Background = new SolidColorBrush(Color.FromArgb(0x26, ((SolidColorBrush)br).Color.R, ((SolidColorBrush)br).Color.G, ((SolidColorBrush)br).Color.B));
            _verdict.BorderBrush = br; _verdict.BorderThickness = new Thickness(4, 0, 0, 0);
            _verdictTitle.Text = (state == HopState.Ok ? "✓ " : "⚠ ") + title;
            _verdictTitle.Foreground = br;
            _verdictText.Text = text;
            _verdictText.Foreground = B("TextPrimary");
            _verdict.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { _verdictTitle.Text = Tr("Kontrol tamamlanamadı"); _verdictText.Text = ex.Message; _verdict.Visibility = Visibility.Visible; }
        finally { _busy = false; _checkBtn.IsEnabled = true; }
    }

    private async Task MeasureBloat()
    {
        _bloatBtn.IsEnabled = false;
        _bloatIdle.Text = _bloatLoaded.Text = _bloatGrade.Text = "–";
        _bloatNote.Text = Tr("Ölçülüyor… (indirme 10 saniye sürer)");
        try
        {
            var (idle, loaded) = await Task.Run(() => NetDiagService.LoadedLatency((phase, v) => Dispatcher.BeginInvoke(() =>
            {
                if (phase == "idle") _bloatIdle.Text = v.ToString("0"); else _bloatLoaded.Text = v.ToString("0");
            }), CancellationToken.None));
            _bloatIdle.Text = idle.ToString("0");
            _bloatLoaded.Text = loaded > 0 ? loaded.ToString("0") : "–";
            var grade = NetDiagService.BloatGrade(idle, loaded);
            _bloatGrade.Text = grade;
            _bloatGrade.Foreground = B(grade is "A+" or "A" ? "Good" : grade is "B" or "C" ? "Warn" : "Bad");
            _bloatNote.Text = grade switch
            {
                "A+" or "A" => Tr("✓ Hat dolsa bile gecikme pek artmıyor; oyun ve görüntülü arama için iyi."),
                "B" or "C" => Trf("Hat dolunca gecikme {0:0} ms artıyor. Biri indirme yaparken oyunda hafif takılmalar olabilir.", loaded - idle),
                _ => Trf("Hat dolunca gecikme {0:0} ms artıyor: indirme varken oyun ve görüntülü arama ciddi takılır. Modemde “QoS” / “SQM” / “Akıllı kuyruk” varsa açmak çözer.", loaded - idle)
            };
        }
        catch (Exception ex) { _bloatNote.Text = Tr("Ölçülemedi: ") + ex.Message; }
        finally { _bloatBtn.IsEnabled = true; }
    }

    private FrameworkElement RepairRow(NetDiagService.Repair r, bool separator)
    {
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        var head = new WrapPanel();
        head.Children.Add(new TextBlock { Text = r.Title, Foreground = B("TextPrimary"), FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 2) });
        if (r.NeedsAdmin) head.Children.Add(Pill(Tr("Yönetici")));
        if (r.NeedsRestart) head.Children.Add(Pill(Tr("Yeniden başlatınca")));
        left.Children.Add(head);
        left.Children.Add(new TextBlock { Text = r.Description, Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        grid.Children.Add(left);
        bool locked = r.NeedsAdmin && !Sys.IsAdmin;
        var btn = new Button { Content = Tr("Çalıştır"), Width = 110, VerticalAlignment = VerticalAlignment.Center, IsEnabled = !locked, ToolTip = locked ? Tr("Yönetici modu gerekir") : null };
        ToolTipService.SetShowOnDisabled(btn, true);
        btn.Click += async (_, _) => await RunRepairs(new[] { r });
        _repairButtons.Add(btn);
        Grid.SetColumn(btn, 1);
        grid.Children.Add(btn);
        if (!separator) return grid;
        return new Border { BorderBrush = B("CardBorder"), BorderThickness = new Thickness(0, 0, 0, 1), Child = grid };
    }

    private Border Pill(string text) => new()
    {
        Background = B("Track"), CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(0, 0, 6, 2),
        VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = text, FontSize = 11, Foreground = B("TextSecondary") }
    };

    private async Task<bool> RunRepairs(IList<NetDiagService.Repair> list)
    {
        if (list.Count == 1 && list[0].Id == "winsock" &&
            !Sys.Confirm(Tr("Ağ ayarları Windows varsayılanına döndürülecek ve bilgisayarı yeniden başlatman gerekecek. Elle girilmiş IP/DNS ayarları ve bazı VPN programlarının ayarları sıfırlanabilir.\n\nDevam edilsin mi?"), Tr("Ağ yığınını sıfırla")))
            return false;
        foreach (var b in _repairButtons) b.IsEnabled = false;
        var done = new List<string>();
        var errors = new List<string>();
        try
        {
            foreach (var r in list)
            {
                _repairStatus.Text = Trf("{0}…", r.Title);
                var err = await Task.Run(() => NetDiagService.RunRepair(r.Id));
                if (err == null) done.Add(r.Title); else errors.Add(r.Title + ": " + err);
            }
            _repairStatus.Text = (done.Count > 0 ? "✓ " + string.Join(", ", done) + Tr(" tamamlandı.") : "") +
                                 (list.Any(r => r.NeedsRestart) && done.Count > 0 ? Tr(" Etkinleşmesi için bilgisayarı yeniden başlat.") : "") +
                                 (errors.Count > 0 ? "\n" + string.Join("\n", errors) : "");
        }
        finally
        {
            foreach (var b in _repairButtons)
                b.IsEnabled = Sys.IsAdmin || b.Content as string == Tr("Çalıştır") && b.ToolTip == null;
        }
        return errors.Count == 0;
    }

    private async Task QuickFix()
    {
        var ids = new[] { "flushdns", "renew", "arp", "adapter" };
        await RunRepairs(NetDiagService.Repairs.Where(r => ids.Contains(r.Id)).ToList());
        _repairStatus.Text += "\n" + Tr("Bağlantının oturması bekleniyor…");
        for (int i = 0; i < 15 && NetHealthService.Gateway() == null; i++) await Task.Delay(1000);
        await Task.Delay(2000);
        _repairStatus.Text = _repairStatus.Text.Replace("\n" + Tr("Bağlantının oturması bekleniyor…"), "");
        await Check();
    }
}
