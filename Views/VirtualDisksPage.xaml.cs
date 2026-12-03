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
        Summary.Text = Tr("Sanal diskler aranıyor…");
        _disks = await Task.Run(VirtualDiskService.Find);
        List.ItemsSource = _disks;
        Summary.Text = _disks.Count == 0
            ? Tr("WSL veya Docker sanal diski bulunamadı.")
            : Trf("{0} sanal disk · toplam {1}", _disks.Count, Fmt.Bytes(_disks.Sum(d => d.Size)));
        Note.Text = Sys.IsAdmin
            ? Tr("Küçültme sırasında WSL kapatılır. Docker Desktop açıksa önce kapatman gerekir.")
            : Tr("Küçültmek için yönetici modu gerekir (sol alttaki düğme). Küçültme sırasında WSL kapatılır.");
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
            if (Sys.Confirm(Tr("Sanal diskleri küçültmek için yönetici izni gerekiyor. Program yönetici olarak yeniden açılsın mı?")))
                Sys.RestartAsAdmin();
            return;
        }
        if (disks.Any(d => d.Owner.StartsWith("Docker")) && VirtualDiskService.DockerRunning())
        {
            Sys.Info(Tr("Docker Desktop şu an açık. Lütfen önce Docker Desktop'ı kapat (saatin yanındaki balina simgesi > Quit Docker Desktop), sonra tekrar dene."));
            return;
        }
        var list = string.Join("\n", disks.Select(d => $"•  {d.Owner} — {d.SizeText}"));
        if (!Sys.Confirm(Trf("Şu sanal diskler küçültülecek:\n\n{0}\n\nBu sırada tüm WSL dağıtımları kapatılacak (açık Linux terminallerin kapanır). Devam edilsin mi?", list), Tr("Sanal disk küçült")))
            return;

        _busy = true; AllBtn.IsEnabled = false;
        long total = 0;
        foreach (var d in disks)
        {
            d.Status = Tr("Küçültülüyor…");
            try
            {
                long g = await Task.Run(() => VirtualDiskService.Compact(d, Append));
                total += g;
                d.Status = Trf("✓ {0} kazanıldı", Fmt.Bytes(g));
            }
            catch (Exception ex)
            {
                d.Status = Tr("Hata");
                Append("✗ " + ex.Message);
            }
        }
        Append(Trf("Bitti. Toplam {0} alan geri kazanıldı.", Fmt.Bytes(total)));
        Summary.Text = Trf("{0} sanal disk · toplam {1}  (✓ {2} kazanıldı)", _disks.Count, Fmt.Bytes(_disks.Sum(d => d.Size)), Fmt.Bytes(total));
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
