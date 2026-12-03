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
        TrackBtn.Content = t ? Tr("Bitir ve raporla") : Tr("İzlemeyi başlat");
        CancelBtn.Visibility = t ? Visibility.Visible : Visibility.Collapsed;
        NameBox.IsEnabled = !t;
        if (t && InstallTrackerService.Started is DateTime s)
            Status.Text = Trf("İzleniyor ({0:mm\\:ss}) — şimdi kurulumu yap. Kurulum bitince “Bitir ve raporla”ya bas. ", (DateTime.Now - s)) +
                          Tr("Bu sırada büyük indirmeler ya da derlemeler yapma; onlar da rapora karışır.");
    }

    private async void Track_Click(object sender, RoutedEventArgs e)
    {
        if (!InstallTrackerService.Tracking)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text)) { Sys.Info(Tr("Önce kuracağın programın adını yaz.")); return; }
            TrackBtn.IsEnabled = false; Progress.Visibility = Visibility.Visible;
            Status.Text = Tr("Mevcut durum kaydediliyor…");
            var name = NameBox.Text;
            await Task.Run(() => InstallTrackerService.Begin(name));
            TrackBtn.IsEnabled = true; Progress.Visibility = Visibility.Collapsed;
            _tick.Start();
            UpdateTracking();
            return;
        }
        _tick.Stop();
        TrackBtn.IsEnabled = false; Progress.Visibility = Visibility.Visible;
        Status.Text = Tr("Değişiklikler karşılaştırılıyor…");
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
        Status.Text = Tr("İzleme iptal edildi.");
    }

    private void Records_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) { Detail.Visibility = Visibility.Collapsed; return; }
        Detail.Visibility = Visibility.Visible;
        DTitle.Text = r.Name;
        DSummary.Text = $"{r.Start:dd.MM.yyyy HH:mm} – {r.End:HH:mm} · {r.Summary}" + (r.Programs.Count > 0 ? Trf("\nProgramlar listesine eklenen: {0}", string.Join(", ", r.Programs)) : "");
        var lines = new List<string>();
        if (r.Services.Count > 0) lines.Add(Trf("⚙ Yeni hizmet: {0}", string.Join(", ", r.Services)));
        if (r.Tasks.Count > 0) lines.Add(Trf("⏱ Yeni zamanlanmış görev: {0}", string.Join(", ", r.Tasks)));
        if (r.Startup.Count > 0) lines.Add(Trf("🚀 Windows ile başlayan: {0}", string.Join(", ", r.Startup)));
        if (r.PathAdded.Count > 0) lines.Add(Trf("PATH'e eklenen: {0}", string.Join("; ", r.PathAdded)));
        DBackground.Text = lines.Count == 0 ? Tr("Arka planda çalışan bir şey (hizmet, görev, başlangıç öğesi) eklemedi. 👍") : string.Join("\n", lines);
        FolderGrid.ItemsSource = r.Folders;
        LeftGrid.Visibility = Visibility.Collapsed;
        LeftNote.Text = Tr("Programı kaldırdıktan sonra “Geride kalanları bul”a bas: kurulumun oluşturduğu ama kaldırıcının silmediği klasörler ve arka plan öğeleri listelenir.");
    }

    private void Folder_Open(object sender, RoutedEventArgs e)
    {
        if (FolderGrid.SelectedItem is TrackedFolder f) Sys.OpenInExplorer(f.Path);
    }

    private async void Leftovers_Click(object sender, RoutedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) return;
        LeftNote.Text = Tr("Aranıyor…");
        var (uninstalled, items) = await Task.Run(() => InstallTrackerService.Leftovers(r));
        _left = items;
        LeftGrid.ItemsSource = items;
        LeftGrid.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LeftNote.Text = items.Count == 0 ? Tr("✓ Bu kurulumdan geride bir şey kalmamış.")
            : uninstalled ? Trf("Program kaldırılmış ama {0} öğe geride kalmış. Klasörler işaretlendi; silinince Geri Dönüşüm Kutusu'na gider.", items.Count)
            : Trf("Program hâlâ kurulu görünüyor; bunlar onun dosyaları. Kaldırmadan silme.");
    }

    private void RemoveLeft_Click(object sender, RoutedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) return;
        var sel = _left.Where(l => l.Selected && l.CanRemove).ToList();
        if (sel.Count == 0) { Sys.Info(Tr("Silinecek klasör seçilmedi. (Hizmet, görev ve başlangıç öğeleri ilgili sayfalardan kapatılır.)")); return; }
        if (!Sys.Confirm(Trf("{0} klasör Geri Dönüşüm Kutusu'na gönderilecek:\n\n{1}\n\nDevam edilsin mi?", sel.Count, string.Join("\n", sel.Select(s => s.Name).Take(10))), Tr("Artıkları sil"))) return;
        int n = InstallTrackerService.RemoveFolders(sel, r.Name);
        LeftNote.Text = n < 0 ? Tr("Bazı klasörler silinemedi (kullanımda olabilir).") : Trf("✓ {0} klasör Geri Dönüşüm Kutusu'na gönderildi. İşlem Geçmişi'nden geri alınabilir.", n);
        Leftovers_Click(sender, e);
    }

    private void DeleteRecord_Click(object sender, RoutedEventArgs e)
    {
        if (Records.SelectedItem is not InstallRecord r) return;
        if (!Sys.Confirm(Trf("“{0}” kaydı silinsin mi? (Programa ya da dosyalarına dokunulmaz.)", r.Name), Tr("Kaydı sil"))) return;
        InstallTrackerService.Delete(r);
        LoadRecords();
    }
}
