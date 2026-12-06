using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class EnergyPage : UserControl
{
    public double MaxShare { get; set; } = 100;
    private bool _loading;

    public EnergyPage()
    {
        InitializeComponent();
        AdminCard.Visibility = Sys.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
        DisableWakeBtn.Visibility = Sys.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        if (!Sys.IsAdmin) WakeDevNote.Text = Tr(WakeDevNote.Text) + Tr(" Buradan kapatmak için yönetici olarak başlat ya da Aygıt Yöneticisi'nde aygıtın Güç Yönetimi sekmesindeki kutuyu kaldır.");
        Loaded += async (_, _) => { ShowShutdown(); if (SleepGrid.ItemsSource == null) await LoadAsync(); };
    }

    // ---- Full shutdown (Fast Startup off) ----
    // Uses the same switch as Tweaks, so it is backed up and undoable from Action History.

    private static Tweak FastStartupOff => TweakService.All().First(t => t.Id == "faststartup");

    private static bool HibernationOn()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            return k?.GetValue("HibernateEnabled") is not int v || v != 0;
        }
        catch { return true; }
    }

    private void ShowShutdown()
    {
        bool full = TweakService.IsOn(FastStartupOff);
        bool hib = HibernationOn();
        if (full || !hib)
        {
            ShutdownState.Text = Tr("✓ Açık: “Kapat” deyince bilgisayar tamamen kapanıyor.");
            ShutdownNote.Text = !hib && !full
                ? Tr("Hazırda bekletme kapalı olduğu için hızlı başlatma zaten çalışmıyor.")
                : Tr("Hızlı başlatma kapalı. Her açılış temiz bir başlangıçtır; açılış birkaç saniye uzun sürebilir.");
            ShutdownBtn.Content = Tr("Hızlı başlatmayı geri aç");
            ShutdownBtn.Style = (Style)FindResource("PlainBtn");
            ShutdownBtn.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            ShutdownState.Text = Tr("Kapalı: “Kapat” deyince Windows tam kapanmıyor (hızlı başlatma açık).");
            ShutdownNote.Text = Tr("Windows kapanırken sistemi hazırda bekletmeye benzer şekilde kaydeder, böylece daha hızlı açılır. Ama sürücü ve güncelleme sorunları kapatıp açmakla düzelmez, açık kalma süresi hiç sıfırlanmaz. Yeniden Başlat her zaman tam kapatır.");
            ShutdownBtn.Content = Tr("Tam kapatmayı aç");
            ShutdownBtn.Style = (Style)FindResource("AccentBtn");
            ShutdownBtn.Visibility = Visibility.Visible;
        }
        if (!Sys.IsAdmin) ShutdownNote.Text += " " + Tr("Değiştirmek için yönetici modu gerekir.");
    }

    private void Shutdown_Click(object sender, RoutedEventArgs e)
    {
        bool turnOn = !TweakService.IsOn(FastStartupOff);
        if (!Sys.IsAdmin)
        {
            if (Sys.Confirm(Tr("Bu ayar için yönetici modu gerekir. PC Asistan yönetici olarak yeniden açılsın mı?"), Tr("Tam kapatma"))) Sys.RestartAsAdmin();
            return;
        }
        var err = TweakService.Set(FastStartupOff, turnOn);
        if (err != null) Sys.Info(err, Tr("Tam kapatma"));
        else Sys.Info(turnOn
            ? Tr("✓ Tam kapatma açıldı. Bir dahaki “Kapat”tan itibaren bilgisayar tamamen kapanacak. İşlem Geçmişi'nden geri alınabilir.")
            : Tr("✓ Hızlı başlatma geri açıldı."), Tr("Tam kapatma"));
        ShowShutdown();
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            AppsNote.Text = Tr("Yükleniyor…");
            var gpuTask = Task.Run(EnergyService.GpuHolders);
            var wakeTask = Task.Run(EnergyService.Wakes);
            var devTask = Task.Run(EnergyService.WakeDevices);
            var timerTask = Task.Run(EnergyService.WakeTimers);
            var batTask = Task.Run(BatteryService.Load);

            var gpu = await gpuTask;
            if (gpu == null) { GpuCount.Text = "–"; GpuNote.Text = Tr("NVIDIA ekran kartı bulunamadı."); GpuCard.Visibility = Visibility.Collapsed; }
            else
            {
                GpuCount.Text = gpu.Count.ToString();
                GpuNote.Text = gpu.Count == 0 ? Tr("Harici ekran kartı şu an boşta; pil için ideal.") : string.Join(", ", gpu.Select(g => g.Name).Distinct().Take(4));
                GpuGrid.ItemsSource = gpu;
                GpuCard.Visibility = gpu.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            var wakes = await wakeTask;
            WakeGrid.ItemsSource = wakes;
            if (wakes.Count > 0)
            {
                LastWake.Text = Fmt.Ago(wakes[0].Wake) == Tr("Bugün") ? wakes[0].Wake.ToString("HH:mm") : wakes[0].Wake.ToString("dd.MM HH:mm");
                LastWakeNote.Text = Trf("{0}, {1} sürdü · {2}", wakes[0].Kind, wakes[0].DurationText, wakes[0].Source);
            }
            else { LastWake.Text = "–"; LastWakeNote.Text = Tr("Son 30 günde uyku kaydı yok."); }

            WakeDevs.ItemsSource = await devTask;
            var timers = await timerTask;
            Timers.Visibility = string.IsNullOrWhiteSpace(timers) ? Visibility.Collapsed : Visibility.Visible;
            Timers.Text = Tr("Uyandırma zamanlayıcıları: ") + timers;

            var bat = await batTask;
            var sleeps = EnergyService.Sleeps(bat);
            SleepGrid.ItemsSource = sleeps;
            var onBat = sleeps.Where(s => s.OnBattery && s.Hours >= 0.5).ToList();
            NoSleeps.Visibility = onBat.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (onBat.Count > 0)
            {
                double rate = onBat.Sum(s => s.Drop) / onBat.Sum(s => s.Hours);
                Drain.Text = Trf("%{0:0.0}/sa", rate);
                Drain.Foreground = (System.Windows.Media.Brush)FindResource(rate >= 3 ? "Bad" : rate >= 1.5 ? "Warn" : "Good");
                DrainNote.Text = rate >= 3 ? Tr("Yüksek: bilgisayar uykudayken uyanık kalıyor olabilir.")
                               : rate >= 1.5 ? Tr("Biraz yüksek. Uyandıran aygıtlara göz at.")
                               : Trf("Normal. {0} uyku oturumunun ortalaması.", onBat.Count);
            }
            else { Drain.Text = "–"; DrainNote.Text = bat.HasBattery ? Tr("Pille geçen uyku kaydı yok (çoğunlukla prizde kullanılıyor).") : Tr("Pil bulunamadı."); }

            if (Sys.IsAdmin)
            {
                AppsTitle.Text = Tr("PİLİ EN ÇOK TÜKETENLER (son 7 gün)");
                var apps = await Task.Run(() => EnergyService.EnergyApps(out var err) is { } l ? (l, err) : (new List<EnergyApp>(), err));
                ShowApps(apps.Item1);
                AppsNote.Text = apps.Item2 ?? Tr("Windows'un uygulama başına ölçtüğü enerji kullanımı (işlemci, ekran, disk, ağ) toplam içindeki payıyla.");
            }
            else
            {
                AppsTitle.Text = Tr("EN ÇOK İŞLEMCİ HARCAYANLAR (açık programlar)");
                ShowApps(await Task.Run(EnergyService.CpuHogs));
                AppsNote.Text = Tr("Programlar açıldığından beri harcadıkları işlemci süresi. İşlemci pil tüketiminin en büyük kaynağıdır; listenin başında beklemediğin bir program varsa arka planda boşuna çalışıyor olabilir.");
            }
        }
        catch (Exception ex) { AppsNote.Text = Tr("Hata: ") + ex.Message; }
        finally { _loading = false; }
    }

    private void ShowApps(List<EnergyApp> apps)
    {
        MaxShare = Math.Max(1, apps.FirstOrDefault()?.Share ?? 1);
        AppsList.DataContext = this;
        AppsList.ItemsSource = apps;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
    private void Admin_Click(object sender, RoutedEventArgs e) => Sys.RestartAsAdmin();
    private void DevMgr_Click(object sender, RoutedEventArgs e) { try { Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true }); } catch { } }

    private async void DisableWake_Click(object sender, RoutedEventArgs e)
    {
        if (WakeDevs.SelectedItem is not string dev) { Sys.Info(Tr("Önce listeden bir aygıt seç.")); return; }
        if (!Sys.Confirm(Trf("“{0}” artık bilgisayarı uykudan uyandıramayacak.\n\nDevam edilsin mi?", dev), Tr("Uyandırmayı kapat"))) return;
        var err = await Task.Run(() => EnergyService.DisableWake(dev));
        if (err != null) Sys.Info(Tr("Kapatılamadı: ") + err);
        WakeDevs.ItemsSource = await Task.Run(EnergyService.WakeDevices);
    }

    private void KillGpu_Click(object sender, RoutedEventArgs e)
    {
        if (GpuGrid.SelectedItem is not GpuHolder g) { Sys.Info(Tr("Önce listeden bir program seç.")); return; }
        if (!Sys.Confirm(Trf("“{0}” kapatılsın mı? Kaydedilmemiş işler kaybolabilir.", g.Name), Tr("Programı kapat"))) return;
        try
        {
            using var p = Process.GetProcessById(g.Pid);
            if (!p.CloseMainWindow() || !p.WaitForExit(4000)) p.Kill(true);
            ActionLog.Add(ActionKind.ProcessKill, Trf("“{0}” kapatıldı", g.Name), Tr("Ekran kartını uyanık tutuyordu"));
        }
        catch (Exception ex) { Sys.Info(Tr("Kapatılamadı: ") + ex.Message); }
        _ = LoadAsync();
    }
}
