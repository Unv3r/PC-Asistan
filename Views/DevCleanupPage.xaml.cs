using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class DevCleanupPage : UserControl
{
    private List<DevItem> _projects = new(), _caches = new();
    private CancellationTokenSource? _cts;
    private bool _loaded, _ready;

    public DevCleanupPage()
    {
        InitializeComponent();
        _ready = true;
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await ScanAsync(); } };
        Unloaded += (_, _) => { };
    }

    private async Task ScanAsync()
    {
        if (_cts != null) { _cts.Cancel(); return; }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        ScanBtn.Content = Tr("Durdur"); DeleteBtn.IsEnabled = false;
        string current = "";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) => Status.Text = current;
        timer.Start();
        try
        {
            Summary.Text = Tr("Projeler ve önbellekler aranıyor…");
            _caches = await Task.Run(DevCleanupService.FindCaches, ct);
            CacheGrid.ItemsSource = _caches;
            _projects = await Task.Run(() => DevCleanupService.FindProjects(DevCleanupService.DefaultRoots(), p => current = Tr("Aranıyor: ") + p, ct), ct);
            ApplyFilter();

            Summary.Text = Trf("{0} proje bulundu, boyutlar hesaplanıyor…", _projects.Count);
            var all = _caches.Concat(_projects).ToList();
            await Task.Run(() => Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i =>
            {
                current = Tr("Ölçülüyor: ") + i.Location;
                i.Size = DevCleanupService.Measure(i, ct);
            }), ct);
            _projects = _projects.Where(p => p.Size > 0).OrderByDescending(p => p.Size).ToList();
            _caches = _caches.Where(c => c.Size > 0).OrderByDescending(c => c.Size).ToList();
            CacheGrid.ItemsSource = _caches;
            ApplyFilter();
            UpdateSummary();
            Status.Text = Tr("Varsayılan olarak yalnızca güvenle yeniden indirilebilen önbellekler seçili. Projeleri kendin seç.");
        }
        catch (OperationCanceledException) { Summary.Text = Tr("Tarama durduruldu."); }
        finally
        {
            timer.Stop();
            _cts = null;
            ScanBtn.Content = Tr("Tara"); DeleteBtn.IsEnabled = true;
        }
    }

    private void UpdateSummary()
    {
        long projTotal = _projects.Sum(p => p.Size), cacheTotal = _caches.Sum(c => c.Size);
        var sel = _projects.Concat(_caches).Where(i => i.Selected).ToList();
        Summary.Text = Trf("Projelerde {0} · önbelleklerde {1} temizlenebilir", Fmt.Bytes(projTotal), Fmt.Bytes(cacheTotal))
                       + (sel.Count > 0 ? Trf("   —   seçili: {0}", Fmt.Bytes(sel.Sum(i => i.Size))) : "");
    }

    private void ApplyFilter()
    {
        if (!_ready) return;
        int days = int.Parse((string)((ComboBoxItem)AgeBox.SelectedItem).Tag);
        var cutoff = DateTime.Now.AddDays(-days);
        ProjGrid.ItemsSource = _projects.Where(p => days == 0 || (p.LastActivity ?? DateTime.MinValue) < cutoff).ToList();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void Check_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    private void SelectVisible_Click(object sender, RoutedEventArgs e)
    {
        foreach (DevItem p in ProjGrid.Items) p.Selected = true;
        UpdateSummary();
    }

    private void ClearSel_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _projects) p.Selected = false;
        UpdateSummary();
    }

    private void OpenProj_Click(object sender, RoutedEventArgs e)
    {
        if (ProjGrid.SelectedItem is DevItem d) Sys.OpenInExplorer(d.Location);
    }

    private void OpenCache_Click(object sender, RoutedEventArgs e)
    {
        if (CacheGrid.SelectedItem is DevItem d) Sys.OpenInExplorer(d.Location);
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = _projects.Concat(_caches).Where(i => i.Selected && i.Size > 0).ToList();
        if (sel.Count == 0) { Sys.Info(Tr("Silinecek bir şey seçilmedi.")); return; }
        var lines = sel.Take(15).Select(i => $"•  {i.Name} ({i.TargetsText}) — {i.SizeText}").ToList();
        if (sel.Count > 15) lines.Add(Trf("… ve {0} öğe daha", sel.Count - 15));
        if (!Sys.Confirm(Trf("Aşağıdakiler KALICI olarak silinecek (Geri Dönüşüm Kutusu'na gitmez):\n\n{0}\n\n", string.Join("\n", lines)) +
                         Trf("Toplam {0}. Bunlar yeniden oluşturulabilir klasörlerdir; kaynak kodun silinmez.\n\nDevam edilsin mi?", Fmt.Bytes(sel.Sum(i => i.Size))),
                         Tr("Geliştirici temizliği"))) return;

        DeleteBtn.IsEnabled = ScanBtn.IsEnabled = false;
        long freed = 0; int fails = 0;
        foreach (var item in sel)
        {
            Status.Text = Tr("Siliniyor: ") + item.Location;
            var (f, fl) = await Task.Run(() => DevCleanupService.Delete(item));
            freed += f; fails += fl;
            item.Selected = false;
        }
        ActionLog.Add(ActionKind.Deleted, Trf("Geliştirici temizliği: {0} boşaltıldı", Fmt.Bytes(freed)),
                      string.Join(", ", sel.Select(i => i.Name)));
        _projects = _projects.Where(p => p.Size > 0).ToList();
        _caches = _caches.Where(c => c.Size > 0).ToList();
        CacheGrid.ItemsSource = _caches;
        ApplyFilter(); UpdateSummary();
        Status.Text = Trf("✓ {0} boşaltıldı.", Fmt.Bytes(freed)) + (fails > 0 ? Trf(" {0} dosya kullanımda olduğu için silinemedi (ilgili program/IDE açık olabilir).", fails) : "");
        DeleteBtn.IsEnabled = ScanBtn.IsEnabled = true;
    }
}
