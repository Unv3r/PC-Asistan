using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class InstallsPage : UserControl
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private List<Leftover> _left = new();

    public InstallsPage()
    {
        InitializeComponent();
        _tick.Tick += (_, _) => UpdateTracking();
        Loaded += (_, _) => { LoadRecords(); UpdateTracking(); if (InstallTrackerService.Tracking) _tick.Start(); };
        Unloaded += (_, _) => _tick.Stop();
    }

    private void LoadRecords()
    {
        var all = InstallTrackerService.All();
        Records.ItemsSource = all;
        NoRecords.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTracking()
    {
        bool t = InstallTrackerService.Tracking;
        TrackBtn.Content = t ? "Bitir ve raporla" : "İzlemeyi başlat";
        CancelBtn.Visibility = t ? Visibility.Visible : Visibility.Collapsed;
        NameBox.IsEnabled = !t;
        if (t && InstallTrackerService.Started is DateTime s)
            Status.Text = $"İzleniyor ({(DateTime.Now - s):mm\\:ss}) — şimdi kurulumu yap. Kurulum bitince “Bitir ve raporla”ya bas. " +
                          "Bu sırada büyük indirmeler ya da derlemeler yapma; onlar da rapora karışır.";
    }

    private async void Track_Click(object sender, RoutedEventArgs e)
    {
        if (!InstallTrackerService.Tracking)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text)) { Sys.Info("Önce kuracağın programın adını yaz."); return; }
            TrackBtn.IsEnabled = false; Progress.Visibility = Visibility.Visible;
            Status.Text = "Mevcut durum kaydediliyor…";
            var name = NameBox.Text;
            await Task.Run(() => InstallTrackerService.Begin(name));
            TrackBtn.IsEnabled = true; Progress.Visibility = Visibility.Collapsed;
            _tick.Start();
            UpdateTracking();
            return;
        }
        _tick.Stop();
        TrackBtn.IsEnabled = false; Progress.Visibility = Visibility.Visible;
        Status.Text = "Değişiklikler karşılaştırılıyor…";
        await Task.Delay(1500); // son yazmaların gelmesi için
        var rec = await Task.Run(InstallTrackerService.Finish);
        TrackBtn.IsEnabled = true; Progress.Visibility = Visibility.Collapsed;
        NameBox.Text = "";
        UpdateTracking();
        Status.Text = $"✓ {rec.Name}: {rec.Summary}.";
        LoadRecords();
        Records.SelectedItem = ((List<InstallRecord>)Records.ItemsSource).FirstOrDefault(r => r.Id == rec.Id);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        InstallTrackerService.Cancel();
        _tick.Stop();
        UpdateTracking();
        Status.Text = "İzleme iptal edildi.";
    }

    private void Records_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) { Detail.Visibility = Visibility.Collapsed; return; }
        Detail.Visibility = Visibility.Visible;
        DTitle.Text = r.Name;
        DSummary.Text = $"{r.Start:dd.MM.yyyy HH:mm} – {r.End:HH:mm} · {r.Summary}" + (r.Programs.Count > 0 ? $"\nProgramlar listesine eklenen: {string.Join(", ", r.Programs)}" : "");
        var lines = new List<string>();
        if (r.Services.Count > 0) lines.Add($"⚙ Yeni hizmet: {string.Join(", ", r.Services)}");
        if (r.Tasks.Count > 0) lines.Add($"⏱ Yeni zamanlanmış görev: {string.Join(", ", r.Tasks)}");
        if (r.Startup.Count > 0) lines.Add($"🚀 Windows ile başlayan: {string.Join(", ", r.Startup)}");
        if (r.PathAdded.Count > 0) lines.Add($"PATH'e eklenen: {string.Join("; ", r.PathAdded)}");
        DBackground.Text = lines.Count == 0 ? "Arka planda çalışan bir şey (hizmet, görev, başlangıç öğesi) eklemedi. 👍" : string.Join("\n", lines);
        FolderGrid.ItemsSource = r.Folders;
        LeftGrid.Visibility = Visibility.Collapsed;
        LeftNote.Text = "Programı kaldırdıktan sonra “Geride kalanları bul”a bas: kurulumun oluşturduğu ama kaldırıcının silmediği klasörler ve arka plan öğeleri listelenir.";
    }

    private void Folder_Open(object sender, RoutedEventArgs e)
    {
        if (FolderGrid.SelectedItem is TrackedFolder f) Sys.OpenInExplorer(f.Path);
    }

    private async void Leftovers_Click(object sender, RoutedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) return;
        LeftNote.Text = "Aranıyor…";
        var (uninstalled, items) = await Task.Run(() => InstallTrackerService.Leftovers(r));
        _left = items;
        LeftGrid.ItemsSource = items;
        LeftGrid.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LeftNote.Text = items.Count == 0 ? "✓ Bu kurulumdan geride bir şey kalmamış."
            : uninstalled ? $"Program kaldırılmış ama {items.Count} öğe geride kalmış. Klasörler işaretlendi; silinince Geri Dönüşüm Kutusu'na gider."
            : $"Program hâlâ kurulu görünüyor; bunlar onun dosyaları. Kaldırmadan silme.";
    }

    private void RemoveLeft_Click(object sender, RoutedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) return;
        var sel = _left.Where(l => l.Selected && l.CanRemove).ToList();
        if (sel.Count == 0) { Sys.Info("Silinecek klasör seçilmedi. (Hizmet, görev ve başlangıç öğeleri ilgili sayfalardan kapatılır.)"); return; }
        if (!Sys.Confirm($"{sel.Count} klasör Geri Dönüşüm Kutusu'na gönderilecek:\n\n{string.Join("\n", sel.Select(s => s.Name).Take(10))}\n\nDevam edilsin mi?", "Artıkları sil")) return;
        int n = InstallTrackerService.RemoveFolders(sel, r.Name);
        LeftNote.Text = n < 0 ? "Bazı klasörler silinemedi (kullanımda olabilir)." : $"✓ {n} klasör Geri Dönüşüm Kutusu'na gönderildi. İşlem Geçmişi'nden geri alınabilir.";
        Leftovers_Click(sender, e);
    }

    private void DeleteRecord_Click(object sender, RoutedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) return;
        if (!Sys.Confirm($"“{r.Name}” kaydı silinsin mi? (Programa ya da dosyalarına dokunulmaz.)", "Kaydı sil")) return;
        InstallTrackerService.Delete(r);
        LoadRecords();
    }
}
