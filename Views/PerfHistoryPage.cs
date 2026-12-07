using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Performance over time: when the PC struggled, what it struggled with and which program caused it.</summary>
public class PerfHistoryPage : UserControl
{
    public record Rank(string Name, string Minutes, string Avg, string Peak);

    private int _days = 1;
    private readonly TextBlock _cpu = new(), _cpuNote = new(), _ram = new(), _ramNote = new(), _heavy = new(), _heavyNote = new(), _hot = new(), _hotNote = new();
    private readonly HeatMap _heat = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly LineChart _cpuChart = new() { MinY = 0, MaxY = 100, LineColor = Color.FromRgb(0x4F, 0x8C, 0xFF) };
    private readonly LineChart _ramChart = new() { MinY = 0, MaxY = 100, LineColor = Color.FromRgb(0xB0, 0x7C, 0xFF), ShowAxes = false };
    private readonly LineChart _tempChart = new() { Height = 150, Margin = new Thickness(0, 8, 0, 0), Unit = "°", LineColor = Color.FromRgb(0xF5, 0x8B, 0x3D) };
    private readonly Border _tempCard;
    private readonly DataGrid _struggles = Ui.Grid(300, (Tr("Ne zaman"), nameof(PerfStruggle.StartText), 170), (Tr("Süre"), nameof(PerfStruggle.LengthText), 80),
        (Tr("Zorlanan"), nameof(PerfStruggle.What), 200), (Tr("En çok yük bindiren"), nameof(PerfStruggle.Culprit), 0));
    private readonly TextBlock _struggleNote = Ui.Muted();
    private readonly DataGrid _ranks = Ui.Grid(300, (Tr("Program"), nameof(Rank.Name), 0), (Tr("En çok kullanan olduğu süre"), nameof(Rank.Minutes), 190),
        (Tr("Ortalama işlemci"), nameof(Rank.Avg), 130), (Tr("En yüksek"), nameof(Rank.Peak), 100));
    private readonly TextBlock _rankNote = Ui.Muted();
    private readonly ToggleButton _record = new();
    private readonly List<ToggleButton> _ranges = new();
    private readonly TextBlock _status = Ui.Muted();
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromSeconds(3) };

    public PerfHistoryPage()
    {
        var root = Ui.Page(Tr("Performans Geçmişi"),
            Tr("PC Asistan açıkken işlemci, bellek, disk ve sıcaklığı arka planda 15 saniyede bir kaydeder. “Dün akşam neden kastı?” sorusunun cevabı burada: ne zaman zorlandı, neyle zorlandı, hangi program yüzünden. Veriler yalnızca bu bilgisayarda tutulur (90 gün)."),
            out var scroll);

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _record.IsChecked = AppSettings.Current.PerfHistoryEnabled;
        _record.Content = AppSettings.Current.PerfHistoryEnabled ? Tr("Kayıt açık") : Tr("Kayıt kapalı");
        _record.ToolTip = Tr("Arka planda performansı kaydet (çok az kaynak kullanır)");
        _record.Click += (_, _) =>
        {
            bool on = _record.IsChecked == true;
            AppSettings.Current.PerfHistoryEnabled = on; AppSettings.Current.Save();
            if (on) PerfService.Start(); else PerfService.Stop();
            _record.Content = on ? Tr("Kayıt açık") : Tr("Kayıt kapalı");
        };
        DockPanel.SetDock(_record, Dock.Right);
        bar.Children.Add(_record);
        var ranges = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (d, label) in new[] { (1, Tr("Son 24 saat")), (7, Tr("Son 7 gün")), (30, Tr("Son 30 gün")) })
        {
            var t = new ToggleButton { Content = label, Margin = new Thickness(0, 0, 6, 0), IsChecked = d == _days, Tag = d };
            t.Click += (_, _) => { _days = (int)t.Tag; foreach (var x in _ranges) x.IsChecked = x == t; Load(); };
            _ranges.Add(t);
            ranges.Children.Add(t);
        }
        bar.Children.Add(ranges);
        root.Children.Add(bar);
        root.Children.Add(_status);

        var tiles = new UniformGrid { Columns = 4 };
        tiles.Children.Add(Ui.Tile(Tr("ORTALAMA İŞLEMCİ"), _cpu, _cpuNote, "#4F8CFF"));
        tiles.Children.Add(Ui.Tile(Tr("EN YÜKSEK BELLEK"), _ram, _ramNote, "#B07CFF"));
        tiles.Children.Add(Ui.Tile(Tr("ZORLANDIĞI SÜRE"), _heavy, _heavyNote, "#F25F5C"));
        tiles.Children.Add(Ui.Tile(Tr("EN SICAK"), _hot, _hotNote, "#F5B83D"));
        root.Children.Add(tiles);

        root.Children.Add(Ui.Card(Tr("GÜN VE SAATE GÖRE YÜK"), _heat, Legend(),
            Tr("Her kare bir saat. Yeşil rahat, sarı yoğun, kırmızı zorlandı; gri o saatte kayıt yok (bilgisayar kapalıydı). Üzerine gelince ayrıntı görünür.")));

        var load = new Grid { Height = 190, Margin = new Thickness(0, 8, 0, 0) };
        load.Children.Add(_cpuChart);
        load.Children.Add(_ramChart);
        root.Children.Add(Ui.Card(Tr("İŞLEMCİ VE BELLEK (%)"), load, Series(("İşlemci", _cpuChart.LineColor), ("Bellek", _ramChart.LineColor))));
        _tempCard = Ui.Card(Tr("SICAKLIK (EN YÜKSEK, °C)"), _tempChart);
        root.Children.Add(_tempCard);

        _struggleNote.Margin = new Thickness(0, 6, 0, 8);
        root.Children.Add(Ui.Card(Tr("ZORLANDIĞI ANLAR"), new StackPanel { Children = { _struggleNote, _struggles } }));
        _rankNote.Margin = new Thickness(0, 6, 0, 8);
        root.Children.Add(Ui.Card(Tr("EN ÇOK YÜK BİNDİREN PROGRAMLAR"), new StackPanel { Children = { _rankNote, _ranks } }));

        Content = scroll;
        _debounce.Tick += (_, _) => { _debounce.Stop(); Load(); };
        void OnChanged() => Dispatcher.BeginInvoke(() => { if (IsLoaded && _days == 1) { _debounce.Stop(); _debounce.Start(); } });
        Loaded += (_, _) => { PerfService.Changed += OnChanged; Load(); };
        Unloaded += (_, _) => { PerfService.Changed -= OnChanged; _debounce.Stop(); };
    }

    private static UIElement Legend()
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (s, t) in new[] { (0.0, Tr("Rahat")), (0.5, Tr("Yoğun")), (1.0, Tr("Zorlandı")) })
        {
            sp.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(HeatMap.ScoreColor(s)), Margin = new Thickness(10, 0, 5, 0) });
            sp.Children.Add(new TextBlock { Text = t, Style = Ui.St("Muted"), VerticalAlignment = VerticalAlignment.Center });
        }
        return sp;
    }

    private static UIElement Series(params (string name, Color color)[] items)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (n, c) in items)
        {
            sp.Children.Add(new Border { Width = 14, Height = 3, Background = new SolidColorBrush(c), Margin = new Thickness(12, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = Tr(n), Style = Ui.St("Muted"), VerticalAlignment = VerticalAlignment.Center });
        }
        return sp;
    }

    /// <summary>0 relaxed … 1 struggling.</summary>
    private static double Score(double cpu, double ram, double disk) =>
        Math.Max(Math.Clamp((cpu - 40) / 50, 0, 1), Math.Max(Math.Clamp((ram - 70) / 25, 0, 1), Math.Clamp((disk - 40) / 55, 0, 1)));

    private async void Load()
    {
        var to = DateTime.Now;
        var from = _days == 1 ? to.AddHours(-24) : to.Date.AddDays(-_days + 1);
        var heatFrom = to.Date.AddDays(-(Math.Max(7, _days) - 1));
        var (mins, heatMins) = await Task.Run(() => (PerfService.Minutes(from, to), PerfService.Minutes(heatFrom, to)));

        _status.Text = !AppSettings.Current.PerfHistoryEnabled ? Tr("Kayıt kapalı: yeni ölçüm yapılmıyor.") :
            mins.Count == 0 ? Tr("Henüz kayıt yok. PC Asistan açık kaldıkça (tepside de olur) veriler birikir; ilk sonuçlar birkaç dakika içinde görünür.") : "";
        _status.Visibility = _status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // tiles
        if (mins.Count == 0)
        {
            foreach (var t in new[] { _cpu, _ram, _heavy, _hot }) { t.Text = "–"; t.Foreground = Ui.Br("TextPrimary"); }
            foreach (var t in new[] { _cpuNote, _ramNote, _heavyNote, _hotNote }) t.Text = "";
        }
        else
        {
            double cpu = mins.Average(m => m.Cpu);
            _cpu.Text = $"%{cpu:0}";
            _cpu.Foreground = Ui.Br(cpu < 40 ? "Good" : cpu < 70 ? "Warn" : "Bad");
            _cpuNote.Text = mins.Count < 60 ? Trf("{0} dakika ölçüldü", mins.Count) : Trf("{0:0.#} saat ölçüldü", mins.Count / 60.0);
            var maxRam = mins.MaxBy(m => m.Ram)!;
            _ram.Text = $"%{maxRam.Ram:0}";
            _ram.Foreground = Ui.Br(maxRam.Ram < 80 ? "Good" : maxRam.Ram < 90 ? "Warn" : "Bad");
            _ramNote.Text = Trf("ortalama %{0:0} · {1}", mins.Average(m => m.Ram), maxRam.Time.ToString(_days == 1 ? "HH:mm" : "dd MMM HH:mm", Loc.Culture));
            int heavy = mins.Count(m => m.Heavy);
            _heavy.Text = heavy < 60 ? Trf("{0} dk", heavy) : Trf("{0:0.#} saat", heavy / 60.0);
            _heavy.Foreground = Ui.Br(heavy * 100.0 / mins.Count < 2 ? "Good" : heavy * 100.0 / mins.Count < 10 ? "Warn" : "Bad");
            _heavyNote.Text = Trf("ölçülen sürenin %{0:0.#}'i", heavy * 100.0 / mins.Count);
            var temps = mins.Where(m => m.Temp != null).ToList();
            var hot = temps.MaxBy(m => m.Temp!.Value);
            _hot.Text = hot == null ? "–" : $"{hot.Temp:0} °C";
            _hot.Foreground = Ui.Br(hot == null ? "TextPrimary" : hot.Temp < 85 ? "Good" : hot.Temp < 95 ? "Warn" : "Bad");
            _hotNote.Text = hot == null ? Tr("Sıcaklık okunamıyor") : Trf("ortalama {0:0} °C · {1}", temps.Average(m => m.Temp!.Value), hot.Time.ToString(_days == 1 ? "HH:mm" : "dd MMM HH:mm", Loc.Culture));
        }

        // heat map, newest day on top
        var rows = new List<(string, double?[], string[])>();
        for (var d = to.Date; d >= heatFrom.Date; d = d.AddDays(-1))
        {
            var cells = new double?[24]; var tips = new string[24];
            var day = heatMins.Where(m => m.Time.Date == d).ToList();
            for (int h = 0; h < 24; h++)
            {
                var hm = day.Where(m => m.Time.Hour == h).ToList();
                if (hm.Count == 0) { tips[h] = Tr("Kayıt yok"); continue; }
                double c = hm.Average(m => m.Cpu), r = hm.Average(m => m.Ram), k = hm.Average(m => m.Disk);
                // an hour with a few struggling minutes should not look green: weigh the worst minutes in
                var worst = hm.Select(m => Score(m.Cpu, m.Ram, m.Disk)).OrderByDescending(x => x).Take(Math.Max(1, hm.Count / 6)).Average();
                cells[h] = Math.Max(Score(c, r, k), worst * 0.85);
                var top = hm.Where(m => m.TopCpu.Length > 0).GroupBy(m => m.TopCpu).OrderByDescending(g => g.Sum(m => m.TopCpuPct)).FirstOrDefault()?.Key;
                tips[h] = Trf("İşlemci %{0:0} · bellek %{1:0} · disk %{2:0}", c, r, k) + (hm.Any(m => m.Heavy) ? "\n" + Trf("{0} dakika zorlandı", hm.Count(m => m.Heavy)) : "") +
                          (top != null ? "\n" + Trf("En çok: {0}", top) : "");
            }
            rows.Add((d.ToString("dd MMM ddd", Loc.Culture), cells, tips));
        }
        _heat.Rows = rows; _heat.Refresh();

        // charts: per minute for a day, per 10 min for a week, per hour beyond
        int bucket = _days == 1 ? 1 : _days <= 7 ? 10 : 60;
        DateTime Key(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, bucket == 60 ? 0 : t.Minute / bucket * bucket, 0);
        var groups = mins.GroupBy(m => Key(m.Time)).OrderBy(g => g.Key).ToList();
        string fmt = _days == 1 ? "HH:mm" : "dd MMM";
        _cpuChart.DateFormat = fmt;
        _cpuChart.Points = groups.Select(g => (g.Key, g.Average(m => m.Cpu))).ToList();
        _ramChart.Points = groups.Select(g => (g.Key, g.Average(m => m.Ram))).ToList();
        _cpuChart.Refresh(); _ramChart.Refresh();
        var tg = groups.Where(g => g.Any(m => m.Temp != null)).ToList();
        _tempChart.DateFormat = fmt;
        _tempChart.Points = tg.Select(g => (g.Key, g.Where(m => m.Temp != null).Max(m => m.Temp!.Value))).ToList();
        if (_tempChart.Points.Count > 0)
        {
            _tempChart.MinY = Math.Max(0, Math.Floor(_tempChart.Points.Min(p => p.y) / 10) * 10 - 10);
            _tempChart.MaxY = Math.Max(_tempChart.MinY.Value + 20, Math.Ceiling(_tempChart.Points.Max(p => p.y) / 10) * 10 + 5);
        }
        _tempChart.Refresh();
        _tempCard.Visibility = mins.Count > 0 && tg.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        // struggles
        var st = PerfService.Struggles(mins).OrderByDescending(s => s.Start).ToList();
        _struggles.ItemsSource = st;
        _struggles.Visibility = st.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _struggleNote.Text = mins.Count == 0 ? "" : st.Count == 0 ? Tr("✓ Bu dönemde bilgisayar hiç zorlanmadı (işlemci %85, bellek ya da disk %90 üstüne çıkmadı).")
            : Trf("{0} kez zorlandı. İşlemci %85'in, bellek ya da disk %90'ın üstüne çıktığı dakikalar birleştirildi.", st.Count);

        // programs that were on top most
        var ranks = mins.Where(m => m.TopCpu.Length > 0 && m.TopCpuPct >= 3).GroupBy(m => m.TopCpu)
            .Select(g => (name: g.Key, n: g.Count(), avg: g.Average(m => m.TopCpuPct), peak: g.Max(m => m.TopCpuPct)))
            .OrderByDescending(x => x.n * x.avg).Take(15)
            .Select(x => new Rank(x.name, x.n < 60 ? Trf("{0} dk", x.n) : Trf("{0:0.#} saat", x.n / 60.0), $"%{x.avg:0}", $"%{x.peak:0}")).ToList();
        _ranks.ItemsSource = ranks;
        _ranks.Visibility = ranks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _rankNote.Text = mins.Count == 0 ? "" : ranks.Count == 0 ? Tr("Hiçbir program kayda değer işlemci kullanmadı.")
            : Tr("Her dakika en çok işlemci kullanan program sayılır. Listenin başındakiler bilgisayarı en çok meşgul edenler; tanımadığın ya da kullanmadığın biri varsa Programlar ya da Başlangıç sayfasından kapatabilirsin.");
    }
}
