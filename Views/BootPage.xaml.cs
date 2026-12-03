using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class BootPage : UserControl
{
    private bool _loaded;

    public BootPage()
    {
        InitializeComponent();
        Chart.BarColor = Color.FromRgb(0xB0, 0x7C, 0xFF);
        Chart.Format = v => Trf("{0:0} sn", v);
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        var (detailed, boots, slow, startup) = await Task.Run(() =>
        {
            bool d = BootService.DetailedAvailable;
            var b = BootService.Boots();
            var s = d ? BootService.SlowItems() : new List<SlowItem>();
            int st = 0;
            try { st = StartupService.Load().Count(x => x.Enabled); } catch { }
            return (d, b, s, st);
        });

        AdminCard.Visibility = detailed ? Visibility.Collapsed : Visibility.Visible;
        SlowCard.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        foreach (var c in new[] { ColBoot, ColMain, ColPost }) c.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        ColLogon.Visibility = detailed ? Visibility.Collapsed : Visibility.Visible;
        BootGrid.ItemsSource = boots;
        SlowGrid.ItemsSource = slow;
        StartupCount.Text = startup.ToString();

        Func<BootRecord, double?> metric = detailed ? b => b.MainPathSec : b => b.ToLogonSec;
        var measured = boots.Where(b => metric(b) != null).ToList();
        ChartTitle.Text = detailed ? Tr("SON AÇILIŞLAR · MASAÜSTÜ HAZIR OLANA KADAR (saniye)") : Tr("SON AÇILIŞLAR · OTURUM AÇMAYA KADAR (saniye, parola dahil)");
        Chart.Items = measured.Take(20).Reverse().Select(b => (b.Time.ToString("d MMM", Loc.Culture), metric(b)!.Value)).ToList();
        Chart.HighlightIndex = Chart.Items.Count - 1;
        Chart.Refresh();

        if (measured.Count == 0) { Last.Text = "–"; LastNote.Text = Tr("Kayıtlı açılış bulunamadı."); return; }
        var last = measured[0];
        double lv = metric(last)!.Value, avg = measured.Average(b => metric(b)!.Value);
        Last.Text = Trf("{0:0} sn", lv);
        Last.Foreground = (Brush)FindResource(lv <= avg * 1.15 ? "Good" : lv <= avg * 1.6 ? "Warn" : "Bad");
        LastNote.Text = $"{last.TimeText} · {last.Type}" + (detailed && last.PostBootSec is double p ? Trf(" · masaüstünden sonra {0:0} sn daha", p) : "");
        Avg.Text = Trf("{0:0} sn", avg);
        AvgNote.Text = Trf("Son {0} açılışın ortalaması", measured.Count) + (detailed ? "" : Tr(" (parola yazma süresi dahil)"));
        if (detailed)
            Subtitle.Text = avg < 30 ? Tr("Açılış süren iyi. SSD'li bir bilgisayarda 15–30 saniye normaldir.") :
                            avg < 60 ? Tr("Açılış biraz uzun. Aşağıdaki listede sık görünen programları ve Başlangıç sayfasını gözden geçir.") :
                                       Tr("Açılış yavaş. Başlangıç programlarını azaltmak genellikle en büyük farkı yaratır.");
    }

    private void Admin_Click(object sender, RoutedEventArgs e) => Sys.RestartAsAdmin();
}
