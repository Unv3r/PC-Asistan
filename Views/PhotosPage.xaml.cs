using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class PhotosPage : UserControl
{
    private string _folder = PhotoService.DefaultFolder;
    private List<PhotoGroup> _groups = new();
    private readonly ObservableCollection<PhotoGroup> _shown = new();
    private CancellationTokenSource? _cts;
    private const int PageSize = 40;

    public PhotosPage()
    {
        InitializeComponent();
        FolderText.Text = _folder;
        Groups.ItemsSource = _shown;
    }

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Tr("Fotoğraf klasörünü seç"), InitialDirectory = _folder };
        if (dlg.ShowDialog() == true) { _folder = dlg.FolderName; FolderText.Text = _folder; }
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        int dist = int.Parse((string)((ComboBoxItem)Level.SelectedItem).Tag);
        ScanBtn.Content = Tr("Durdur");
        Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;
        _shown.Clear();
        var sw = Stopwatch.StartNew();
        try
        {
            Summary.Text = Tr("Fotoğraflar aranıyor…");
            var files = await Task.Run(() => PhotoService.Collect(new[] { _folder }, ct), ct);
            Summary.Text = Trf("{0:N0} görsel inceleniyor…", files.Count);
            var photos = await Task.Factory.StartNew(() =>
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                return PhotoService.Hash(files, (d, t) => Dispatcher.BeginInvoke(() =>
                {
                    Progress.Value = d * 100.0 / Math.Max(1, t);
                    Status.Text = Trf("{0:N0} / {1:N0} görsel", d, t);
                }), ct);
            }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Summary.Text = Tr("Benzerler gruplanıyor…");
            _groups = await Task.Run(() => PhotoService.Group(photos, dist), ct);
            long wasted = _groups.Sum(g => g.Wasted);
            Summary.Text = _groups.Count == 0
                ? Trf("{0:N0} fotoğrafta benzer grup bulunamadı.", photos.Count)
                : Trf("{0} grup · {1} fazla kopya · {2} kazanılabilir", _groups.Count, _groups.Sum(g => g.Photos.Count - 1), Fmt.Bytes(wasted));
            Status.Text = Trf("{0:N0} fotoğraf {1:0} saniyede incelendi. Kırmızı çerçeveliler silinmek üzere işaretli; tıklayarak değiştirebilirsin.", photos.Count, sw.Elapsed.TotalSeconds);
            ShowMore();
        }
        catch (OperationCanceledException) { Summary.Text = Tr("Tarama durduruldu."); }
        catch (Exception ex) { Summary.Text = Tr("Hata: ") + ex.Message; }
        finally
        {
            _cts = null;
            ScanBtn.Content = Tr("Tara");
            Progress.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Grupları sayfa sayfa gösterir; küçük resimler arka planda yüklenir.</summary>
    private void ShowMore()
    {
        var next = _groups.Skip(_shown.Count).Take(PageSize).ToList();
        foreach (var g in next) _shown.Add(g);
        var photos = next.SelectMany(g => g.Photos).ToList();
        Task.Run(() =>
        {
            foreach (var p in photos)
            {
                var t = PhotoService.Thumbnail(p.Path);
                Dispatcher.BeginInvoke(() => p.Thumb = t);
            }
        });
    }

    private void Scroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_shown.Count < _groups.Count && Scroller.VerticalOffset + Scroller.ViewportHeight >= Scroller.ExtentHeight - 300)
            ShowMore();
    }

    private void Tile_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Photo p }) return;
        if (e.ClickCount >= 2) { try { Process.Start(new ProcessStartInfo(p.Path) { UseShellExecute = true }); } catch { } return; }
        p.Selected = !p.Selected;
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = _groups.SelectMany(g => g.Photos).Where(p => p.Selected).ToList();
        if (sel.Count == 0) { Sys.Info(Tr("İşaretli fotoğraf yok.")); return; }
        var allGone = _groups.Where(g => g.Photos.All(p => p.Selected)).ToList();
        if (allGone.Count > 0 &&
            !Sys.Confirm(Trf("{0} grupta tüm fotoğraflar işaretli; bu gruplardan hiç kopya kalmayacak.\n\nYine de devam edilsin mi?", allGone.Count), Tr("Dikkat")))
            return;
        long bytes = sel.Sum(p => p.Size);
        if (!Sys.Confirm(Trf("{0} fotoğraf ({1}) Geri Dönüşüm Kutusu'na gönderilecek.\n\nDevam edilsin mi?", sel.Count, Fmt.Bytes(bytes)), Tr("Benzer fotoğrafları sil"))) return;
        var paths = sel.Select(p => p.Path).ToList();
        await Task.Run(() => RecycleBin.Send(paths));
        ActionLog.Recycled(paths, bytes, Tr("Benzer fotoğraflar"));
        foreach (var g in _groups) g.Photos.RemoveAll(p => p.Selected);
        _groups = _groups.Where(g => g.Photos.Count > 1).ToList();
        _shown.Clear();
        ShowMore();
        Summary.Text = Trf("✓ {0} fotoğraf Geri Dönüşüm Kutusu'na gönderildi ({1}). İşlem Geçmişi'nden geri alınabilir.", sel.Count, Fmt.Bytes(bytes));
    }
}
