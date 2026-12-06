using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public record Tip(string Title, string Detail, string Color);

public partial class DashboardPage : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Queue<double> _cpu = new(), _ram = new(), _net = new();
    private HardwareSnapshot? _hw;

    public DashboardPage()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Tick();
        Loaded += async (_, _) =>
        {
            SystemInfo.CpuPercent(); SystemInfo.Network();
            _timer.Start();
            if (_hw == null) await LoadAsync();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    private bool _reloading;

    /// <summary>Reads drives, health and suggestions again (after cleanup or maintenance).</summary>
    public async Task ReloadAsync()
    {
        if (_reloading) return;
        _reloading = true;
        try { await LoadAsync(); }
        finally { _reloading = false; }
    }

    private async Task LoadAsync()
    {
        var vols = SystemInfo.Volumes();
        History.Record(vols);
        foreach (var v in vols) v.Trend = History.Trend(v.Name, v.Used);
        VolumeList.ItemsSource = vols;

        _hw = await Task.Run(SystemInfo.Load);
        Subtitle.Text = $"{_hw.ComputerName}  ·  {_hw.Os}";
        CpuName.Text = Trf("{0} · {1} çekirdek", _hw.CpuName, _hw.Cores);
        HwList.ItemsSource = _hw.Rows;
        DiskList.ItemsSource = _hw.Disks;
        if (_hw.BootTime is DateTime bt) BootTime.Text = Tr("Son açılış: ") + bt.ToString("d MMM yyyy HH:mm", Loc.Culture);

        var tips = await Task.Run(() => BuildTips(vols, _hw));
        TipsLoading.Visibility = Visibility.Collapsed;
        TipList.ItemsSource = tips;
    }

    private static List<Tip> BuildTips(List<VolumeInfo> vols, HardwareSnapshot hw)
    {
        const string red = "#FF5D6C", yellow = "#F5B83D", green = "#3DD68C", blue = "#4F8CFF";
        var tips = new List<Tip>();

        foreach (var v in vols.Where(v => v.Percent >= 85))
            tips.Add(new(Trf("{0} neredeyse dolu (%{1:0})", v.Title, v.Percent), Tr("Depolama Analizi ile neyin yer kapladığına bak, Temizlik ile alan aç."), v.Percent >= 92 ? red : yellow));

        foreach (var d in hw.Disks.Where(d => d.Health == Tr("Uyarı") || d.Health == Tr("Sağlıksız")))
            tips.Add(new(Trf("{0} diskinde sağlık sorunu", d.Name), Tr("Önemli dosyalarını hemen yedekle; disk arızalanıyor olabilir."), red));

        var (rbSize, rbCount) = RecycleBin.Query();
        if (rbSize > 1L << 30)
            tips.Add(new(Trf("Geri Dönüşüm Kutusu {0} yer kaplıyor", Fmt.Bytes(rbSize)), Trf("{0:N0} öğe var. Temizlik sayfasından boşaltabilirsin.", rbCount), yellow));

        try
        {
            long junk = CleanupService.Analyze().Where(c => c.Safe).Sum(c => c.Size);
            if (junk > 500L << 20)
                tips.Add(new(Trf("{0} gereksiz dosya bulundu", Fmt.Bytes(junk)), Tr("Geçici dosyalar ve önbellekler güvenle silinebilir."), yellow));
        }
        catch { }

        try
        {
            int enabled = StartupService.Load().Count(s => s.Enabled);
            if (enabled > 10)
                tips.Add(new(Trf("Açılışta {0} program başlıyor", enabled), Tr("Gereksiz olanları Başlangıç sayfasından kapatırsan bilgisayar daha hızlı açılır."), yellow));
        }
        catch { }

        if (hw.BootTime is DateTime bt && (DateTime.Now - bt).TotalDays > 7)
            tips.Add(new(Trf("Bilgisayar {0} gündür yeniden başlatılmadı", (int)(DateTime.Now - bt).TotalDays), Tr("Yeniden başlatmak belleği temizler ve bekleyen güncellemeleri tamamlar."), blue));

        var (total, avail) = SystemInfo.Memory();
        if (total > 0 && (total - avail) * 100.0 / total > 85)
            tips.Add(new(Tr("Bellek kullanımı yüksek"), Tr("Çalışan İşlemler sayfasından en çok bellek kullanan programları görebilirsin."), yellow));
        if (total > 0 && total < 7.5 * (1L << 30))
            tips.Add(new(Trf("RAM miktarı düşük ({0})", Fmt.Bytes(total)), Tr("Günümüz programları için 16 GB önerilir; yükseltme belirgin hız kazandırır."), blue));

        if (hw.BatteryHealthPercent is int bh && bh < 70)
            tips.Add(new(Trf("Pil sağlığı %{0}", bh), Tr("Pil orijinal kapasitesinin önemli kısmını kaybetmiş; değişim düşünülebilir."), yellow));

        if (tips.Count == 0)
            tips.Add(new(Tr("Her şey yolunda görünüyor"), Tr("Belirgin bir sorun bulunamadı."), green));
        return tips;
    }

    private void Tick()
    {
        double cpu = SystemInfo.CpuPercent();
        var (total, avail) = SystemInfo.Memory();
        double ramPct = total == 0 ? 0 : (total - avail) * 100.0 / total;
        var (down, up) = SystemInfo.Network();

        CpuValue.Text = Trf("%{0:0}", cpu);
        RamValue.Text = Trf("%{0:0}", ramPct);
        RamDetail.Text = Trf("{0} / {1} kullanımda", Fmt.Bytes(total - avail), Fmt.Bytes(total));
        NetDown.Text = $"↓ {Fmt.Bytes((long)down)}/s";
        NetUp.Text = Trf("↑ {0}/s yükleme", Fmt.Bytes((long)up));

        var upt = TimeSpan.FromMilliseconds(Environment.TickCount64);
        Uptime.Text = Fmt.Duration(upt);
        if (DateTime.Now.Second % 5 == 0 || ProcCount.Text == " ")
            ProcCount.Text = Trf("{0} işlem çalışıyor", Process.GetProcesses().Length);

        Push(_cpu, cpu, CpuLine, 100);
        Push(_ram, ramPct, RamLine, 100);
        Push(_net, down, NetLine, Math.Max(1, _net.DefaultIfEmpty(0).Max()) * 1.15);
    }

    private static void Push(Queue<double> q, double v, System.Windows.Shapes.Polyline line, double max)
    {
        q.Enqueue(v);
        while (q.Count > 60) q.Dequeue();
        var pts = new PointCollection();
        int i = 0, offset = 60 - q.Count;
        foreach (var x in q)
            pts.Add(new Point((offset + i++) * 200.0 / 59, 50 - Math.Min(1, x / max) * 48));
        line.Points = pts;
    }

    private void Maintain_Click(object sender, RoutedEventArgs e) => MaintenanceWindow.Show(Window.GetWindow(this));

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_hw == null) return;
        var sb = new StringBuilder();
        foreach (var r in _hw.Rows) sb.AppendLine($"{r.Key}: {r.Value}");
        foreach (var d in _hw.Disks) sb.AppendLine($"Disk: {d.Name} ({d.Type}, {d.Size}) - {d.Health} {d.Details}");
        Clipboard.SetText(sb.ToString());
    }
}
