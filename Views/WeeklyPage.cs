using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Weekly health report: a score for each area over the last 7 days, the change from last week, what to do.</summary>
public class WeeklyPage : UserControl
{
    private readonly RingGauge _overall = new() { Caption = Tr("Genel sağlık"), HighIsGood = true, Warn = 80, Bad = 60, Diameter = 140, Empty = true };
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _change = new() { FontSize = 14, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _period = Ui.Muted();
    private readonly UniformGrid _areas = new() { Columns = 3 };
    private readonly StackPanel _tips = new();
    private readonly BarChart _weeks = new() { Height = 150, Format = v => v.ToString("0") };
    private readonly TextBlock _weeksNote = Ui.Muted();
    private readonly Button _refresh;
    private bool _loading, _loaded;

    private static Brush B(string k) => Ui.Br(k);

    public WeeklyPage()
    {
        _refresh = Ui.Btn(Tr("Yeniden hesapla"), async (_, _) => await Load(), right: 0);
        var root = Ui.Page(Tr("Haftalık Sağlık Raporu"),
            Tr("Son 7 günde bilgisayarın hızı, diskleri, donanımı, güvenliği, kararlılığı ve interneti: her biri 100 üzerinden puan, geçen haftayla karşılaştırma ve yapılacaklar."),
            out var scroll, _refresh);

        var top = new DockPanel();
        DockPanel.SetDock(_overall, Dock.Left);
        _overall.Margin = new Thickness(0, 4, 28, 0);
        top.Children.Add(_overall);
        _title.Foreground = B("TextPrimary");
        _period.Margin = new Thickness(0, 8, 0, 0);
        top.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _change, _period } });
        root.Children.Add(new Border { Style = Ui.St("Card"), Child = top });

        root.Children.Add(Ui.Card(Tr("BU HAFTA YAPILACAKLAR"), _tips));
        root.Children.Add(_areas);

        var weekly = new CheckBox { Content = Tr("Her pazartesi raporun özetini bildirim olarak göster"), IsChecked = AppSettings.Current.WeeklyReportEnabled, Margin = new Thickness(0, 12, 0, 0) };
        weekly.Click += (_, _) => { AppSettings.Current.WeeklyReportEnabled = weekly.IsChecked == true; AppSettings.Current.Save(); };
        _weeksNote.Margin = new Thickness(0, 6, 0, 0);
        root.Children.Add(Ui.Card(Tr("HAFTADAN HAFTAYA"), new StackPanel { Children = { _weeks, _weeksNote, weekly } }));

        Content = scroll;
        Loaded += async (_, _) => { if (!_loaded) await Load(); };
    }

    private static void Go(string page)
    {
        if (Application.Current.MainWindow is MainWindow mw) mw.Open(page);
    }

    private static string ColorKey(int? s) => s is null ? "TextSecondary" : s >= 80 ? "Good" : s >= 60 ? "Warn" : "Bad";

    private async Task Load()
    {
        if (_loading) return;
        _loading = true;
        _refresh.IsEnabled = false;
        _title.Text = Tr("Hesaplanıyor…");
        _title.Foreground = B("TextPrimary");
        _change.Text = "";
        try
        {
            var r = await Task.Run(() => HealthReport.Build(s => Dispatcher.BeginInvoke(() => _period.Text = s)));
            Show(r);
            _loaded = true;
        }
        catch (Exception ex) { _title.Text = ex.Message; }
        finally { _loading = false; _refresh.IsEnabled = true; }
    }

    private void Show(HealthResult r)
    {
        _overall.AnimateTo(r.Overall, r.Overall.ToString(), Tr("/ 100"));
        _title.Text = r.Overall >= 90 ? Tr("Bilgisayar bu hafta çok iyi durumda") : r.Overall >= 75 ? Tr("Bilgisayar bu hafta iyi durumda") : r.Overall >= 60 ? Tr("Birkaç şeye dikkat etmek gerekiyor") : Tr("Bu hafta ilgilenmen gereken sorunlar var");
        _title.Foreground = B(ColorKey(r.Overall));
        if (r.Previous is WeekScore p)
        {
            int d = r.Overall - p.Overall;
            _change.Text = d > 0 ? Trf("▲ Geçen haftaya göre {0} puan daha iyi (geçen hafta {1})", d, p.Overall)
                : d < 0 ? Trf("▼ Geçen haftaya göre {0} puan daha kötü (geçen hafta {1})", -d, p.Overall)
                : Trf("Geçen haftayla aynı ({0})", p.Overall);
            _change.Foreground = B(d > 0 ? "Good" : d < 0 ? "Bad" : "TextSecondary");
        }
        else
        {
            _change.Text = Tr("İlk rapor: gelecek hafta geçen haftayla karşılaştırma burada görünür.");
            _change.Foreground = B("TextSecondary");
        }
        _period.Text = Trf("{0} – {1} arası", r.From.ToString("d MMMM", Loc.Culture), r.To.ToString("d MMMM yyyy", Loc.Culture));

        // ---- to do
        _tips.Children.Clear();
        if (r.Tips.Count == 0)
            _tips.Children.Add(new TextBlock { Text = Tr("✓ Bu hafta yapılması gereken bir şey yok."), Foreground = B("Good"), FontSize = 14 });
        int n = 1;
        foreach (var t in r.Tips)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var go = Ui.Btn(Tr("Git"), (_, _) => Go(t.Page), right: 0);
            DockPanel.SetDock(go, Dock.Right);
            row.Children.Add(go);
            var num = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = B("Accent"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = (n++).ToString(), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            DockPanel.SetDock(num, Dock.Left);
            row.Children.Add(num);
            row.Children.Add(new TextBlock { Text = t.Text, Foreground = B("TextPrimary"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
            _tips.Children.Add(row);
        }

        // ---- areas
        _areas.Children.Clear();
        foreach (var a in r.Areas) _areas.Children.Add(AreaCard(a, r.Previous));

        // ---- weeks
        var weeks = r.History.OrderBy(w => w.Week).TakeLast(12).ToList();
        _weeks.Items = weeks.Select(w => (w.Week.ToString("d MMM", Loc.Culture), (double)w.Overall)).ToList();
        _weeks.HighlightIndex = weeks.Count - 1;
        _weeks.Refresh();
        _weeksNote.Text = weeks.Count < 2 ? Tr("Her hafta bir sütun eklenir; değişimi birkaç hafta sonra burada görürsün.") : Trf("Son {0} haftanın genel puanı.", weeks.Count);
    }

    private Border AreaCard(HealthArea a, WeekScore? prev)
    {
        // no caption under the ring: keep only its own height so the facts follow right under the header
        var ring = new RingGauge { HighIsGood = true, Warn = 80, Bad = 60, Diameter = 76, Empty = a.Score == null, Height = 82, Width = 90 };
        ring.AnimateTo(a.Score ?? 0, a.Score?.ToString() ?? "–", "");
        var head = new DockPanel();
        DockPanel.SetDock(ring, Dock.Left);
        ring.Margin = new Thickness(0, 0, 14, 0);
        head.Children.Add(ring);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = a.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("TextPrimary") });
        if (a.Score is int s && prev?.Areas.TryGetValue(a.Key, out var ps) == true && ps != s)
            titles.Children.Add(new TextBlock { Text = s > ps ? Trf("▲ {0} puan", s - ps) : Trf("▼ {0} puan", ps - s), Foreground = B(s > ps ? "Good" : "Bad"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
        titles.Children.Add(new TextBlock { Text = a.Summary, Foreground = B(ColorKey(a.Score)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        head.Children.Add(titles);

        var body = new StackPanel();
        body.Children.Add(head);
        var facts = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var f in a.Facts)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            row.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = B("TextSecondary"), Margin = new Thickness(2, 7, 8, 0), VerticalAlignment = VerticalAlignment.Top });
            row.Children.Add(new TextBlock { Text = f, Style = Ui.St("Muted"), TextWrapping = TextWrapping.Wrap });
            facts.Children.Add(row);
        }
        body.Children.Add(facts);
        var open = Ui.Btn(Tr("Ayrıntılar"), (_, _) => Go(a.Page), right: 0);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(open);
        return new Border { Style = Ui.St("Card"), Child = body, Margin = new Thickness(0, 0, 12, 12) };
    }
}
