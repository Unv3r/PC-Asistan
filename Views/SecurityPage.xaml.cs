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
        SecSummary.Text = "Denetleniyor…";
        var checks = await Task.Run(SecurityService.Checks);
        Checks.ItemsSource = checks;
        int bad = checks.Count(c => c.Level == 2), warn = checks.Count(c => c.Level == 1);
        SecSummary.Text = bad > 0 ? $"{bad} önemli sorun var" : warn > 0 ? $"Genel olarak iyi · {warn} öneri" : "✓ Her şey yolunda";

        if (!Sys.IsAdmin)
        {
            RpStatus.Text = "Geri yükleme noktalarını görmek ve oluşturmak için yönetici olarak başlat.";
            CreateRpBtn.Content = "Yönetici olarak başlat";
            RpGrid.Visibility = Visibility.Collapsed;
            return;
        }
        var rps = await Task.Run(SecurityService.RestorePoints);
        RpGrid.ItemsSource = rps;
        RpStatus.Text = rps.Count == 0 ? "Hiç geri yükleme noktası yok." : $"{rps.Count} geri yükleme noktası · en yenisi {rps[0].AgoText}";
    }

    private async Task LoadDriversAsync()
    {
        var tools = DriversService.VendorTools();
        Tools.ItemsSource = tools;
        NoTools.Visibility = tools.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var drv = await Task.Run(DriversService.Installed);
        DrvGrid.ItemsSource = drv;
        int old = drv.Count(d => d.Date is DateTime x && (DateTime.Now - x).TotalDays > 730);
        DrvSummary.Text = $"KURULU SÜRÜCÜLER ({drv.Count})" + (old > 0 ? $" · {old} tanesi 2 yıldan eski" : "");
    }

    private async void RefreshSec_Click(object sender, RoutedEventArgs e) => await LoadSecurityAsync();

    private void CheckAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string a }) Open(a);
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Sys.Info("Açılamadı: " + ex.Message); }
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
        RpStatus.Text = "Geri yükleme noktası oluşturuluyor (bir dakika kadar sürebilir)…";
        var err = await Task.Run(() => SecurityService.CreateRestorePoint("PC Asistan ile elle oluşturuldu"));
        CreateRpBtn.IsEnabled = true;
        if (err != null) { RpStatus.Text = "Oluşturulamadı."; Sys.Info(err); }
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
        WuStatus.Text = "Windows Update'te sürücü güncellemeleri aranıyor…";
        string? err = null;
        var list = await Task.Run(() => DriversService.AvailableUpdates(out err));
        WuBtn.IsEnabled = true;
        WuGrid.ItemsSource = list;
        WuGrid.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WuStatus.Text = err ?? (list.Count == 0
            ? "✓ Windows Update'te bekleyen sürücü güncellemesi yok."
            : $"{list.Count} sürücü güncellemesi var. Kurmak için “İsteğe bağlı güncellemeler”e bas. Sorunsuz çalışan bir aygıtın sürücüsünü güncellemek zorunlu değildir.");
    }

    private void Optional_Click(object sender, RoutedEventArgs e) => Open("ms-settings:windowsupdate-optionalupdates");
}
