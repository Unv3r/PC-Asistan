using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class SecurityPage : UserControl
{
    private bool _loaded;

    public SecurityPage()
    {
        InitializeComponent();
        AutoRp.IsChecked = AppSettings.Current.AutoRestorePoint;
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            await Task.WhenAll(LoadSecurityAsync(), LoadDriversAsync());
        };
    }

    private async Task LoadSecurityAsync()
    {
        SecSummary.Text = Tr("Denetleniyor…");
        var checks = await Task.Run(SecurityService.Checks);
        Checks.ItemsSource = checks;
        int bad = checks.Count(c => c.Level == 2), warn = checks.Count(c => c.Level == 1);
        SecSummary.Text = bad > 0 ? Trf("{0} önemli sorun var", bad) : warn > 0 ? Trf("Genel olarak iyi · {0} öneri", warn) : Tr("✓ Her şey yolunda");

        if (!Sys.IsAdmin)
        {
            RpStatus.Text = Tr("Geri yükleme noktalarını görmek ve oluşturmak için yönetici olarak başlat.");
            CreateRpBtn.Content = Tr("Yönetici olarak başlat");
            RpGrid.Visibility = Visibility.Collapsed;
            return;
        }
        var rps = await Task.Run(SecurityService.RestorePoints);
        RpGrid.ItemsSource = rps;
        RpStatus.Text = rps.Count == 0 ? Tr("Hiç geri yükleme noktası yok.") : Trf("{0} geri yükleme noktası · en yenisi {1}", rps.Count, rps[0].AgoText);
    }

    private async Task LoadDriversAsync()
    {
        var tools = DriversService.VendorTools();
        Tools.ItemsSource = tools;
        NoTools.Visibility = tools.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var drv = await Task.Run(DriversService.Installed);
        DrvGrid.ItemsSource = drv;
        int old = drv.Count(d => d.Date is DateTime x && (DateTime.Now - x).TotalDays > 730);
        DrvSummary.Text = Trf("KURULU SÜRÜCÜLER ({0})", drv.Count) + (old > 0 ? Trf(" · {0} tanesi 2 yıldan eski", old) : "");
    }

    private async void RefreshSec_Click(object sender, RoutedEventArgs e) => await LoadSecurityAsync();

    private void CheckAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string a }) Open(a);
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Sys.Info(Tr("Açılamadı: ") + ex.Message); }
    }

    private void AutoRp_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.AutoRestorePoint = AutoRp.IsChecked == true;
        AppSettings.Current.Save();
    }

    private async void CreateRp_Click(object sender, RoutedEventArgs e)
    {
        if (!Sys.IsAdmin) { Sys.RestartAsAdmin(); return; }
        CreateRpBtn.IsEnabled = false;
        RpStatus.Text = Tr("Geri yükleme noktası oluşturuluyor (bir dakika kadar sürebilir)…");
        var err = await Task.Run(() => SecurityService.CreateRestorePoint(Tr("PC Asistan ile elle oluşturuldu")));
        CreateRpBtn.IsEnabled = true;
        if (err != null) { RpStatus.Text = Tr("Oluşturulamadı."); Sys.Info(err); }
        await LoadSecurityAsync();
    }

    private void Rstrui_Click(object sender, RoutedEventArgs e) => Open("rstrui.exe");

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string p }) Open(p);
    }

    private async void Wu_Click(object sender, RoutedEventArgs e)
    {
        WuBtn.IsEnabled = false;
        WuStatus.Text = Tr("Windows Update'te sürücü güncellemeleri aranıyor…");
        string? err = null;
        var list = await Task.Run(() => DriversService.AvailableUpdates(out err));
        WuBtn.IsEnabled = true;
        WuGrid.ItemsSource = list;
        WuGrid.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WuStatus.Text = err ?? (list.Count == 0
            ? Tr("✓ Windows Update'te bekleyen sürücü güncellemesi yok.")
            : Trf("{0} sürücü güncellemesi var. Kurmak için “İsteğe bağlı güncellemeler”e bas. Sorunsuz çalışan bir aygıtın sürücüsünü güncellemek zorunlu değildir.", list.Count));
    }

    private void Optional_Click(object sender, RoutedEventArgs e) => Open("ms-settings:windowsupdate-optionalupdates");
}
