using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class VirtualDisksPage : UserControl
{
    private List<VirtualDisk> _disks = new();
    private bool _busy, _loaded;

    public VirtualDisksPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        Summary.Text = "Sanal diskler aranıyor…";
        _disks = await Task.Run(VirtualDiskService.Find);
        List.ItemsSource = _disks;
        Summary.Text = _disks.Count == 0
            ? "WSL veya Docker sanal diski bulunamadı."
            : $"{_disks.Count} sanal disk · toplam {Fmt.Bytes(_disks.Sum(d => d.Size))}";
        Note.Text = Sys.IsAdmin
            ? "Küçültme sırasında WSL kapatılır. Docker Desktop açıksa önce kapatman gerekir."
            : "Küçültmek için yönetici modu gerekir (sol alttaki düğme). Küçültme sırasında WSL kapatılır.";
    }

    private void Append(string line) => Dispatcher.Invoke(() =>
    {
        Log.AppendText($"{DateTime.Now:HH:mm:ss}  {line}\n");
        Log.ScrollToEnd();
    });

    private async Task CompactAsync(List<VirtualDisk> disks)
    {
        if (_busy || disks.Count == 0) return;
        if (!Sys.IsAdmin)
        {
            if (Sys.Confirm("Sanal diskleri küçültmek için yönetici izni gerekiyor. Program yönetici olarak yeniden açılsın mı?"))
                Sys.RestartAsAdmin();
            return;
        }
        if (disks.Any(d => d.Owner.StartsWith("Docker")) && VirtualDiskService.DockerRunning())
        {
            Sys.Info("Docker Desktop şu an açık. Lütfen önce Docker Desktop'ı kapat (saatin yanındaki balina simgesi > Quit Docker Desktop), sonra tekrar dene.");
            return;
        }
        var list = string.Join("\n", disks.Select(d => $"•  {d.Owner} — {d.SizeText}"));
        if (!Sys.Confirm($"Şu sanal diskler küçültülecek:\n\n{list}\n\nBu sırada tüm WSL dağıtımları kapatılacak (açık Linux terminallerin kapanır). Devam edilsin mi?", "Sanal disk küçült"))
            return;

        _busy = true; AllBtn.IsEnabled = false;
        long total = 0;
        foreach (var d in disks)
        {
            d.Status = "Küçültülüyor…";
            try
            {
                long g = await Task.Run(() => VirtualDiskService.Compact(d, Append));
                total += g;
                d.Status = $"✓ {Fmt.Bytes(g)} kazanıldı";
            }
            catch (Exception ex)
            {
                d.Status = "Hata";
                Append("✗ " + ex.Message);
            }
        }
        Append($"Bitti. Toplam {Fmt.Bytes(total)} alan geri kazanıldı.");
        Summary.Text = $"{_disks.Count} sanal disk · toplam {Fmt.Bytes(_disks.Sum(d => d.Size))}  (✓ {Fmt.Bytes(total)} kazanıldı)";
        _busy = false; AllBtn.IsEnabled = true;
    }

    private async void All_Click(object sender, RoutedEventArgs e) => await CompactAsync(_disks.ToList());
    private async void One_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is VirtualDisk d) await CompactAsync(new() { d });
    }
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is VirtualDisk d) Sys.OpenInExplorer(d.Path);
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) { if (!_busy) await LoadAsync(); }
}
