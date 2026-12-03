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
        Loaded += async (_, _) => { if (SleepGrid.ItemsSource == null) await LoadAsync(); };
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
