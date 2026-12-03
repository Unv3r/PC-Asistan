using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class GrowthPage : UserControl
{
    private List<FolderSnapshot> _snaps = new();

    public GrowthPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) LoadRoots(); };
        ScanStore.Changed += () => Dispatcher.BeginInvoke(async () => { await Task.Delay(1500); if (IsVisible) LoadRoots(); });
    }

    private void LoadRoots()
    {
        var roots = SnapshotService.Roots();
        var cur = RootBox.SelectedItem as string;
        RootBox.ItemsSource = roots;
        if (roots.Count == 0)
        {
            Summary.Text = Tr("Henüz kayıt yok. Yukarıdan bir sürücü taramayı başlat; ikinci taramadan sonra karşılaştırma yapılabilir.");
            Grid.ItemsSource = null;
            return;
        }
        RootBox.SelectedItem = cur != null && roots.Contains(cur) ? cur : roots.FirstOrDefault(r => r.StartsWith("C", StringComparison.OrdinalIgnoreCase)) ?? roots[0];
        Root_Changed(this, null!);
    }

    private void Root_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RootBox.SelectedItem is not string root) return;
        _snaps = SnapshotService.ForRoot(root);
        BeforeBox.ItemsSource = _snaps;
        AfterBox.ItemsSource = _snaps;
        if (_snaps.Count < 2)
        {
            AfterBox.SelectedIndex = 0;
            BeforeBox.SelectedIndex = -1;
            Summary.Text = Trf("{0} için tek kayıt var ({1:dd.MM.yyyy HH:mm}). Karşılaştırma için en az bir tarama daha gerekiyor.", root, _snaps[0].Time);
            Grid.ItemsSource = null;
            return;
        }
        AfterBox.SelectedIndex = 0;
        // Varsayılan: yaklaşık 1 hafta önceki kayıt, yoksa en eskisi
        var weekAgo = _snaps.FirstOrDefault(s => (_snaps[0].Time - s.Time).TotalDays >= 6) ?? _snaps[^1];
        BeforeBox.SelectedItem = weekAgo;
        Compare_Click(this, null!);
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (BeforeBox.SelectedItem is not FolderSnapshot a || AfterBox.SelectedItem is not FolderSnapshot b) return;
        if (a == b) { Summary.Text = Tr("İki farklı kayıt seç."); Grid.ItemsSource = null; return; }
        if (a.Time > b.Time) (a, b) = (b, a);
        var list = SnapshotService.Compare(a, b, Leaves.IsChecked == true);
        Grid.ItemsSource = list;
        long diff = b.Total - a.Total;
        var days = (b.Time - a.Time).TotalDays;
        Summary.Text = Trf("{0} toplam ", (days >= 1 ? Trf("{0:0} günde", days) : Trf("{0:0} saatte", (b.Time - a.Time).TotalHours))) +
                       (diff >= 0 ? Trf("+{0} büyüdü", Fmt.Bytes(diff)) : Trf("{0} küçüldü", Fmt.Bytes(-diff))) +
                       Trf(" · en çok değişen: {0}", (list.Count > 0 ? list[0].Path + " (" + list[0].DeltaText + ")" : "–"));
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is FolderDelta d && Directory.Exists(d.Path)) Sys.OpenInExplorer(d.Path);
    }

    private void Tab_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource is TabControl && LiveTab.IsSelected) Live_Refresh(sender, e);
    }

    private async void Live_Refresh(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || LiveRange.SelectedItem is not ComboBoxItem { Tag: string h }) return;
        if (!DiskWatchService.Running) { LiveNote.Text = Tr("Canlı izleme kapalı (Otomasyon ve Ayarlar > Ani disk dolması alarmı)."); return; }
        var since = DateTime.Now.AddHours(-int.Parse(h));
        var list = await Task.Run(() => DiskWatchService.TopWrites(since, null, 4, 60));
        LiveGrid.ItemsSource = list;
        LiveNote.Text = list.Count == 0 ? Tr("Bu sürede kayda değer bir yazma olmadı.")
            : Trf("En çok: {0} ({1}). Yazılan dosyaların şu anki boyutları toplanır; silinenler sayılmaz.", DiskWatchService.Shorten(list[0].Folder), list[0].SizeText);
    }

    private void LiveOpen_Click(object sender, RoutedEventArgs e)
    {
        if (LiveGrid.SelectedItem is FolderWrite f) Sys.OpenInExplorer(f.Folder);
    }
}
