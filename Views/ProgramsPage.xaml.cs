using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class ProgramsPage : UserControl
{
    private List<InstalledProgram> _all = new();
    private bool _loaded, _ready;

    public ProgramsPage()
    {
        InitializeComponent();
        _ready = true;
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        Status.Text = Tr("Programlar okunuyor…");
        _all = await Task.Run(ProgramsService.Load);
        Apply();
        Status.Text = Tr("Son kullanım tarihleri ve boyutlar hesaplanıyor…");
        await Task.Run(() => ProgramsService.FillUsage(_all));
        Apply();
        Status.Text = Sys.IsAdmin
            ? Tr("Son kullanım bilgisi Windows kayıtlarından alındı. Nokta renkleri: yeşil yakın zamanda, turuncu 6 aydan uzun.")
            : Tr("İpucu: Yönetici modunda daha doğru son kullanım bilgisi alınır (Prefetch). Noktanın üzerine gelince kaynağı görünür.");
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) { if (_ready) Apply(); }

    private string? _select;

    /// <summary>Shows one program (from another page), selected and ready to uninstall.</summary>
    public void Find(InstalledProgram p)
    {
        _select = p.Name;
        UsageBox.SelectedIndex = 0;
        Search.Text = p.Name;
        Apply();
    }

    private void Apply()
    {
        var q = Search.Text.Trim();
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        int days = int.Parse((string)((ComboBoxItem)UsageBox.SelectedItem).Tag);
        var cutoff = DateTime.Now.AddDays(-days);
        var list = _all
            .Where(p => q == "" || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Where(p => days == 0 || (p.LastUsed is DateTime t && t < cutoff))
            .ToList();
        if (days > 0) list = list.OrderByDescending(p => p.Size).ToList();
        Grid.ItemsSource = list;
        if (_select != null && list.FirstOrDefault(p => p.Name == _select) is InstalledProgram sel)
        {
            Grid.SelectedItem = sel;
            Grid.ScrollIntoView(sel);
            Grid.Focus();
        }
        Summary.Text = Trf("{0} program · {1}", list.Count, Fmt.Bytes(list.Sum(p => p.Size)));
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not InstalledProgram p) return;
        var dir = Directory.Exists(p.InstallLocation) ? p.InstallLocation : Path.GetDirectoryName(p.DisplayIcon);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) Sys.OpenInExplorer(dir);
        else Sys.Info(Tr("Bu programın kurulum klasörü bilinmiyor."));
    }

    private CancellationTokenSource? _wait;
    private UninstallLeftovers.Snapshot? _snap;
    private InstalledProgram? _uninstalling;

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not InstalledProgram p) { Sys.Info(Tr("Önce listeden bir program seç.")); return; }
        if (_wait != null) { Sys.Info(Tr("Önce süren kaldırmanın bitmesini bekle ya da Vazgeç'e bas.")); return; }
        if (!Sys.Confirm(Trf("“{0}” kaldırılsın mı?\n\nProgramın kendi kaldırma sihirbazı açılacak; adımları oradan tamamla. Bitince geride kalan klasörler, ayarlar ve kısayollar taranır ve silinmeden önce sana gösterilir.", p.Name), Tr("Program kaldır"))) return;
        await Task.Run(() => SecurityService.AutoRestorePoint(Trf("{0} kaldırılmadan önce", p.Name)));
        // Remember where the program lives before its files disappear
        var snap = await Task.Run(() => UninstallLeftovers.Capture(p));
        if (!ProgramsService.Uninstall(p)) { Sys.Info(Tr("Kaldırma programı başlatılamadı. Windows Ayarlar > Uygulamalar'dan kaldırmayı deneyebilirsin.")); return; }
        ActionLog.Add(ActionKind.Uninstall, Trf("“{0}” için kaldırma başlatıldı", p.Name), p.Publisher);

        _snap = snap;
        _uninstalling = p;
        _wait = new CancellationTokenSource();
        var token = _wait.Token;
        UninstTitle.Text = Trf("“{0}” kaldırılıyor…", p.Name);
        UninstText.Text = Tr("Kaldırma sihirbazını tamamla. Program listeden kalkınca geride kalan klasörler, ayarlar ve kısayollar taranacak.");
        UninstBar.Visibility = Visibility.Visible;
        var start = DateTime.Now;
        try
        {
            while (await Task.Run(() => ProgramsService.IsInstalled(p), token))
            {
                await Task.Delay(2000, token);
                if (DateTime.Now - start > TimeSpan.FromMinutes(30))
                {
                    UninstText.Text = Tr("Program hâlâ listede. Kaldırmayı iptal ettiysen Vazgeç'e bas; bitirdiysen kalıntıları şimdi tarayabilirsin.");
                    return;
                }
            }
            UninstText.Text = Tr("Kaldırıldı. Kaldırıcının işini bitirmesi bekleniyor…");
            await Task.Delay(4000, token);   // many uninstallers keep deleting files for a few seconds after the entry is gone
        }
        catch (OperationCanceledException) { return; }
        await ShowLeftoversAsync();
    }

    private async void UninstScanNow_Click(object sender, RoutedEventArgs e)
    {
        if (_uninstalling is InstalledProgram p && await Task.Run(() => ProgramsService.IsInstalled(p))
            && !Sys.Confirm(Trf("“{0}” hâlâ kurulu görünüyor. Kaldırma bitmeden taranırsa programın kendi dosyaları da kalıntı gibi listelenir. Yine de taransın mı?", p.Name), Tr("Kalıntıları tara")))
            return;
        await ShowLeftoversAsync();
    }

    private void UninstCancel_Click(object sender, RoutedEventArgs e) { EndWait(); _snap = null; }

    private void EndWait()
    {
        _wait?.Cancel();
        _wait = null;
        _uninstalling = null;
        UninstBar.Visibility = Visibility.Collapsed;
    }

    private async Task ShowLeftoversAsync()
    {
        var snap = _snap;
        EndWait();
        _snap = null;
        if (snap == null) return;
        Status.Text = Trf("“{0}” kalıntıları taranıyor…", snap.Name);
        List<UninstallLeftovers.Hit> hits;
        try
        {
            var progress = new Progress<string>(t => Status.Text = t);
            hits = await Task.Run(() => UninstallLeftovers.Scan(snap, ((IProgress<string>)progress).Report));
        }
        catch (Exception ex) { Status.Text = Tr("Taranamadı: ") + ex.Message; return; }
        _ = ReloadQuietAsync();
        if (hits.Count == 0) { Status.Text = Trf("✓ “{0}” temiz kaldırıldı; geride bir şey kalmadı.", snap.Name); return; }
        Status.Text = Trf("“{0}” için {1} kalıntı bulundu.", snap.Name, hits.Count);
        UninstallLeftoversWindow.Show(snap, hits, Window.GetWindow(this));
    }

    /// <summary>Refreshes the list without overwriting the status line.</summary>
    private async Task ReloadQuietAsync()
    {
        var list = await Task.Run(ProgramsService.Load);
        var usage = _all.ToDictionary(x => x.Name + "|" + x.Version, x => (x.LastUsed, x.UsageSource, x.Size));
        foreach (var x in list)
            if (usage.TryGetValue(x.Name + "|" + x.Version, out var u)) { x.LastUsed = u.LastUsed; x.UsageSource = u.UsageSource; if (u.Size > 0) x.Size = u.Size; }
        _all = list;
        Apply();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
}
