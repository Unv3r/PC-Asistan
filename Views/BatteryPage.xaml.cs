using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class BatteryPage : UserControl
{
    private BatteryReport? _r;
    private bool _loaded;

    public BatteryPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        _r = await Task.Run(BatteryService.Load);
        if (!_r.HasBattery)
        {
            Subtitle.Text = Tr("Bu bilgisayarda pil bulunamadı (masaüstü bilgisayar olabilir).");
            return;
        }
        Body.Visibility = Visibility.Visible;
        _ = LoadPowerAsync();
        Subtitle.Text = $"{_r.Manufacturer} {_r.Name} · {_r.Chemistry}";

        double hp = _r.HealthPercent;
        Health.Text = Trf("%{0:0}", hp);
        HealthBar.Value = hp;
        HealthBar.Foreground = (Brush)FindResource(hp >= 80 ? "Good" : hp >= 60 ? "Warn" : "Bad");
        HealthNote.Text = hp >= 80 ? Tr("Pil iyi durumda.") : hp >= 60 ? Tr("Pil yıpranmaya başlamış; normal kullanım için yeterli.") : Tr("Pil önemli ölçüde yıpranmış; değişim düşünülebilir.");

        Capacity.Text = $"{_r.Full / 1000.0:0.#} Wh";
        CapacityNote.Text = Trf("Orijinal: {0:0.#} Wh · Kayıp: {1:0.#} Wh", _r.Design / 1000.0, (_r.Design - _r.Full) / 1000.0);

        Cycles.Text = _r.Cycles > 0 ? _r.Cycles.ToString() : "–";
        CyclesNote.Text = _r.Cycles > 0 ? Tr("Lityum piller genelde 500–1000 döngüde %80 kapasiteye iner.") : Tr("Döngü sayısı pil tarafından bildirilmiyor.");

        Runtime.Text = _r.RuntimeFull is TimeSpan rt ? Trf("{0} sa {1} dk", (int)rt.TotalHours, rt.Minutes) : "–";
        RuntimeNote.Text = _r.RuntimeDesign is TimeSpan rd ? Trf("Yeniyken: {0} sa {1} dk (Windows tahmini)", (int)rd.TotalHours, rd.Minutes) : Tr("Windows tahmini");

        HealthChart.Points = _r.History.Select(h => (h.date, h.health)).ToList();
        double minH = _r.History.Count > 0 ? Math.Floor(Math.Min(_r.History.Min(h => h.health), 80) / 10) * 10 : 50;
        HealthChart.MinY = minH; HealthChart.MaxY = 100;
        HealthChart.LineColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
        HealthChart.Refresh();

        ChargeChart.Points = _r.Recent.Select(u => (u.time, u.charge)).ToList();
        ChargeChart.MinY = 0; ChargeChart.MaxY = 100; ChargeChart.StepLine = true;
        ChargeChart.DateFormat = "d MMM HH:mm";
        ChargeChart.Refresh();

        bool mostlyAc = _r.Recent.Count > 0 && _r.Recent.Count(u => u.ac) > _r.Recent.Count * 0.8;
        var tips = new List<string>
        {
            Tr("•  Pili sürekli %100'de tutmak yıpranmayı hızlandırır. Lenovo Vantage (veya Legion Toolkit) içindeki “Koruma Modu” (Conservation Mode) şarjı yaklaşık %60–80'de durdurur."),
            Tr("•  Yüksek sıcaklık pilin en büyük düşmanıdır; oyun oynarken havalandırmanın açık olduğundan emin ol."),
            Tr("•  Pili sık sık %0'a kadar boşaltmamak ömrünü uzatır."),
        };
        if (mostlyAc) tips.Insert(0, Tr("•  Bilgisayarın son 7 günde çoğunlukla prizde çalışmış. Bu durumda Koruma Modu'nu açmak pil ömrünü belirgin şekilde uzatır."));
        Tips.Text = string.Join("\n", tips);
    }

    private bool _pmLoading;

    private async Task LoadPowerAsync()
    {
        var (charge, mode, lenovoPresent, lenovoActive) = await Task.Run(() =>
            (PowerService.GetChargeMode(), PowerService.CurrentMode(), PowerService.LenovoPresent(), PowerService.LenovoAvailable));

        if (charge == PowerService.ChargeMode.Unavailable)
        {
            ConsState.Text = Tr("Bu bilgisayardan değiştirilemiyor");
            ConsNote.Text = lenovoPresent
                ? Tr("Bu bir Lenovo bilgisayar, ancak şarj sınırını değiştirmek için gereken “Lenovo Energy Management” sürücüsü kurulu değil. ") +
                  Tr("Lenovo Vantage'ı kurarsan sürücü de gelir; sonra bu ayarı buradan ya da Vantage'dan açabilirsin.")
                : Tr("Şarj sınırı üreticiye özel bir özelliktir; bilgisayarının kendi yazılımında (ör. MyASUS, Dell Power Manager) “pil koruma” ya da “şarj sınırı” ayarını ara.");
            VantageBtn.Visibility = lenovoPresent ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            ConsBox.IsEnabled = true;
            ConsBox.IsChecked = charge == PowerService.ChargeMode.Conservation;
            ConsState.Text = charge switch
            {
                PowerService.ChargeMode.Conservation => Tr("Koruma modu açık"),
                PowerService.ChargeMode.Rapid => Tr("Hızlı şarj açık"),
                _ => Tr("Normal şarj (%100'e kadar)")
            };
            bool travel = PowerService.TravelChargeActive;
            TravelPanel.Visibility = charge == PowerService.ChargeMode.Conservation || travel ? Visibility.Visible : Visibility.Collapsed;
            TravelBtn.Content = travel ? Tr("Yolculuk şarjını iptal et") : Tr("Yolculuk için bir kez %100 şarj et");
            TravelNote.Text = travel
                ? Tr("Pil %100'e kadar doluyor; fişi çekince koruma modu kendiliğinden yeniden açılır.")
                : Tr("Koruma modu bir kez kapanır, fişi çekince kendiliğinden geri açılır.");
            if (travel) ConsState.Text = Tr("Yolculuk şarjı: %100'e kadar");
        }

        _pmLoading = true;
        (mode switch { PowerMode.Quiet => PmQuiet, PowerMode.Performance => PmPerf, _ => PmBalanced }).IsChecked = true;
        _pmLoading = false;
        PmNote.Text = lenovoActive
            ? Tr("Windows güç modu ve Lenovo fan modu (Fn+Q ile aynı) birlikte değiştirilir.")
            : lenovoPresent && !Sys.IsAdmin
                ? Tr("Windows güç modu değiştirilir. Lenovo fan modunu (Fn+Q) da değiştirmek için yönetici olarak başlat.")
                : Tr("Windows güç modu değiştirilir (Ayarlar > Sistem > Güç).");
    }

    private async void Cons_Click(object sender, RoutedEventArgs e)
    {
        bool on = ConsBox.IsChecked == true;
        if (PowerService.TravelChargeActive) { var st = AppSettings.Current; st.TravelChargeSince = null; st.Save(); }
        var err = await Task.Run(() => PowerService.SetConservation(on));
        if (err != null) Sys.Info(Tr("Değiştirilemedi: ") + err);
        await LoadPowerAsync();
    }

    private async void Travel_Click(object sender, RoutedEventArgs e)
    {
        var err = await Task.Run(() => PowerService.TravelChargeActive ? PowerService.EndTravelCharge() : PowerService.StartTravelCharge());
        if (err != null) Sys.Info(err);
        await LoadPowerAsync();
    }

    private void Vantage_Click(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-windows-store://pdp/?productid=9WZDNCRFJ4MV") { UseShellExecute = true });

    private async void Pm_Checked(object sender, RoutedEventArgs e)
    {
        if (_pmLoading || !IsLoaded || sender is not RadioButton { Tag: string t }) return;
        var m = (PowerMode)int.Parse(t);
        var err = await Task.Run(() => PowerService.SetMode(m));
        if (err != null) Sys.Info(err);
    }

    private async void Html_Click(object sender, RoutedEventArgs e)
    {
        var r = _r ?? new BatteryReport { HtmlPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PCAsistan", "pil-raporu.html") };
        await Task.Run(() => BatteryService.OpenHtml(r));
    }
}
