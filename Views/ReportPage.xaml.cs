using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class ReportPage : UserControl
{
    public ReportPage() => InitializeComponent();

    private async void Build_Click(object sender, RoutedEventArgs e)
    {
        var o = new ReportOptions
        {
            System = CSystem.IsChecked == true, Storage = CStorage.IsChecked == true, Cleanup = CCleanup.IsChecked == true,
            Programs = CPrograms.IsChecked == true, Startup = CStartup.IsChecked == true, Games = CGames.IsChecked == true,
            Ai = CAi.IsChecked == true, Battery = CBattery.IsChecked == true, History = CHistory.IsChecked == true
        };
        BuildBtn.IsEnabled = false;
        try
        {
            var path = await Task.Run(() => ReportService.Build(o, s => Dispatcher.Invoke(() => Status.Text = s)));
            Status.Text = Tr("✓ Rapor kaydedildi: ") + path;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Status.Text = Tr("Rapor oluşturulamadı: ") + ex.Message; }
        finally { BuildBtn.IsEnabled = true; }
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ReportService.Folder);
        Sys.OpenInExplorer(ReportService.Folder);
    }
}
