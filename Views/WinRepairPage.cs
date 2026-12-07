using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Windows Repair: a quick health check that suggests the right fix, and the classic repairs (SFC, DISM, chkdsk,
/// Windows Update reset…) run with one click and live output.</summary>
public class WinRepairPage : UserControl
{
    private readonly StackPanel _checks = new();
    private readonly Button _checkBtn = new();
    private readonly List<(WinRepair r, Button b, Border row)> _rows = new();
    private readonly ProgressBar _bar = new() { Height = 6, Margin = new Thickness(0, 10, 0, 0), Maximum = 100 };
    private readonly TextBlock _state = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _log = new()
    {
        IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Height = 220, Margin = new Thickness(0, 10, 0, 0),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap
    };
    private readonly Border _outCard;
    private string? _highlight;

    private static Brush B(string k) => Ui.Br(k);

    public WinRepairPage()
    {
        _checkBtn.Content = Tr("Kontrol et");
        _checkBtn.Style = Ui.St("AccentBtn");
        _checkBtn.Click += async (_, _) => await Check();
        var root = Ui.Page(Tr("Windows Onarımı"),
            Tr("Windows'ta garip hatalar, açılmayan ayarlar, takılan güncellemeler ya da kaybolan simgeler mi var? Önce kontrol et; hangi onarımın gerektiğini söyler. Onarımlar Windows'un kendi araçlarıyla, tek tıkla ve canlı çıktıyla çalışır."),
            out var scroll, _checkBtn);

        if (!Sys.IsAdmin)
        {
            var warn = new Border { Style = Ui.St("Card"), Child = new DockPanel
            {
                Children =
                {
                    Docked(Ui.Btn(Tr("Yönetici olarak başlat"), (_, _) => Sys.RestartAsAdmin(), accent: true, right: 0), System.Windows.Controls.Dock.Right),
                    new TextBlock { Text = Tr("Onarımların çoğu yönetici izni ister. Şu an yalnızca simge önbelleği ve Store sıfırlama çalışır."), Foreground = B("Warn"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }
                }
            } };
            root.Children.Add(warn);
        }

        _checks.Children.Add(Ui.Muted(Tr("“Kontrol et”e bas: bileşen deposu, disk, güncelleme hizmetleri ve saat yaklaşık 30 saniyede denetlenir.")));
        root.Children.Add(Ui.Card(Tr("SAĞLIK KONTROLÜ"), _checks));

        var reps = new StackPanel();
        for (int i = 0; i < RepairService.Repairs.Length; i++) reps.Children.Add(RepairRow(RepairService.Repairs[i], i < RepairService.Repairs.Length - 1));
        root.Children.Add(Ui.Card(Tr("ONARIMLAR"), reps));

        var outBox = new StackPanel { Children = { _state, _bar, _log } };
        _outCard = Ui.Card(Tr("ÇIKTI"), outBox, Ui.Btn(Tr("Kopyala"), (_, _) => { try { Clipboard.SetText(_log.Text); } catch { } }, right: 0));
        root.Children.Add(_outCard);

        Content = scroll;
        void OnOut(string? line) => Dispatcher.BeginInvoke(() => Update(line));
        Loaded += (_, _) => { RepairService.Output += OnOut; _log.Text = RepairService.Log; Update(null); _log.ScrollToEnd(); };
        Unloaded += (_, _) => RepairService.Output -= OnOut;
    }

    private static UIElement Docked(UIElement e, Dock d) { DockPanel.SetDock(e, d); return e; }

    private UIElement RepairRow(WinRepair r, bool sep)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 10) };
        var b = new Button { Content = Tr("Çalıştır"), MinWidth = 100, VerticalAlignment = VerticalAlignment.Center };
        if (r.Key == "full") b.Style = Ui.St("AccentBtn");
        b.Click += async (_, _) => await Run(r);
        DockPanel.SetDock(b, System.Windows.Controls.Dock.Right);
        row.Children.Add(b);
        var dur = new Border
        {
            CornerRadius = new CornerRadius(9), Background = B("Track"), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = r.Duration, FontSize = 11, Foreground = B("TextSecondary") }
        };
        DockPanel.SetDock(dur, System.Windows.Controls.Dock.Right);
        row.Children.Add(dur);
        row.Children.Add(new TextBlock { Text = r.Icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = B("Accent"), Width = 36, VerticalAlignment = VerticalAlignment.Center });
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = r.Title, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
        sp.Children.Add(Ui.Muted(r.Text + (r.Admin && !Sys.IsAdmin ? " " + Tr("(Yönetici modu gerekir.)") : "")));
        row.Children.Add(sp);
        var holder = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 0, 8, 0), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Child = row };
        _rows.Add((r, b, holder));
        if (!sep) return holder;
        return new StackPanel { Children = { holder, new Rectangle { Height = 1, Fill = B("CardBorder") } } };
    }

    private void Update(string? line)
    {
        if (line != null)
        {
            _log.AppendText(line + Environment.NewLine);
            _log.ScrollToEnd();
        }
        var running = RepairService.Running;
        foreach (var (r, b, row) in _rows)
        {
            b.IsEnabled = running == null && (!r.Admin || Sys.IsAdmin);
            b.Content = running == r.Key ? Tr("Çalışıyor…") : Tr("Çalıştır");
            row.BorderBrush = r.Key == _highlight ? B("Warn") : Brushes.Transparent;
        }
        _checkBtn.IsEnabled = running == null;
        if (running != null)
        {
            var r = RepairService.Repairs.First(x => x.Key == running);
            _state.Text = RepairService.Percent is double p ? Trf("{0} · %{1:0}", r.Title, p) : Trf("{0} çalışıyor…", r.Title);
            _state.Foreground = B("Accent");
            _bar.IsIndeterminate = RepairService.Percent == null;
            _bar.Value = RepairService.Percent ?? 0;
            _bar.Visibility = Visibility.Visible;
        }
        else
        {
            _bar.Visibility = Visibility.Collapsed;
            if (_log.Text.Length == 0) { _state.Text = Tr("Henüz bir onarım çalıştırılmadı."); _state.Foreground = B("TextSecondary"); }
        }
    }

    private async Task Run(WinRepair r)
    {
        if (r.Admin && !Sys.IsAdmin) return;
        var warn = r.Key switch
        {
            "icons" => Tr("\n\nGörev çubuğu ve açık klasör pencereleri birkaç saniye kapanır."),
            "spool" => Tr("\n\nYazdırılmayı bekleyen tüm belgeler silinir."),
            "wu" => Tr("\n\nİndirilmiş ama kurulmamış güncellemeler yeniden indirilir."),
            "full" or "sfc" or "dism" => Tr("\n\nBu sırada bilgisayarı kullanabilirsin; kapatma ya da yeniden başlatma."),
            _ => ""
        };
        if (!Sys.Confirm(Trf("“{0}” çalıştırılsın mı? ({1})", r.Title, r.Duration) + warn)) return;
        _highlight = null;
        _log.Clear();
        _outCard.BringIntoView();
        var result = await RepairService.Run(r);
        _state.Text = result;
        _state.Foreground = B(result.StartsWith("✓") ? "Good" : result.StartsWith("✗") ? "Bad" : "TextPrimary");
        Update(null);
    }

    private async Task Check()
    {
        _checkBtn.IsEnabled = false;
        _checks.Children.Clear();
        _checks.Children.Add(Ui.Muted(Tr("Denetleniyor… (yaklaşık 30 saniye)")));
        List<RepairCheck> list;
        try { list = await Task.Run(RepairService.Check); }
        finally { _checkBtn.IsEnabled = RepairService.Running == null; }
        _checks.Children.Clear();
        foreach (var c in list)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var br = c.State switch { HopState.Bad => B("Bad"), HopState.Warn => B("Warn"), HopState.Ok => B("Good"), _ => B("TextSecondary") };
            row.Children.Add(new TextBlock
            {
                Text = c.State switch { HopState.Ok => "", HopState.Skipped => "", HopState.Bad => "", _ => "" },
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = br, FontSize = 16, Width = 30, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0)
            });
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = B("TextSecondary") };
            t.Inlines.Add(new System.Windows.Documents.Run(c.Title + ": ") { Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new System.Windows.Documents.Run(c.Detail));
            row.Children.Add(t);
            _checks.Children.Add(row);
        }
        var sugg = list.Where(c => c.Suggest != null && c.State is HopState.Bad or HopState.Warn).OrderByDescending(c => c.State).FirstOrDefault();
        _highlight = sugg?.Suggest;
        var verdict = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) };
        if (sugg != null)
        {
            var rep = RepairService.Repairs.First(r => r.Key == sugg.Suggest);
            verdict.Text = Trf("Önerilen: “{0}” (aşağıda sarı çerçeveli).", rep.Title);
            verdict.Foreground = B("Warn");
        }
        else if (list.All(c => c.State is HopState.Ok or HopState.Skipped))
        {
            verdict.Text = Tr("✓ Belirgin bir sorun yok. Yine de bir şey bozuk davranıyorsa “Tam sistem onarımı” en kapsamlı denetimdir.");
            verdict.Foreground = B("Good");
        }
        if (verdict.Text.Length > 0) _checks.Children.Add(verdict);
        Update(null);
    }
}
