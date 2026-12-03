using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class DownloadsPage : UserControl
{
    private List<DlFile> _files = new();
    private bool _loaded, _busy;

    public DownloadsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        _busy = true;
        Summary.Text = Tr("İndirilenler inceleniyor…");
        try
        {
            _files = await Task.Run(() => DownloadsService.Analyze(CancellationToken.None, s => Dispatcher.Invoke(() => Status.Text = s)));
            Apply();
            var sug = _files.Where(f => f.Priority > 0).ToList();
            Summary.Text = Trf("İndirilenler: {0} ({1} dosya) · ", Fmt.Bytes(_files.Sum(f => f.Size)), _files.Count) +
                           (sug.Count == 0 ? Tr("gereksiz görünen dosya yok") : Trf("{0} dosyada {1} silinebilir", sug.Count, Fmt.Bytes(sug.Sum(f => f.Size))));
            Status.Text = Tr("Önerilen dosyalar işaretlendi; listeden işaretleri değiştirebilirsin. Çift tıklayınca dosyanın yeri açılır.");
        }
        catch (Exception ex) { Summary.Text = Tr("İncelenemedi: ") + ex.Message; }
        finally { _busy = false; }
    }

    private void Apply() => Grid.ItemsSource = OnlySuggested.IsChecked == true ? _files.Where(f => f.Priority > 0).ToList() : _files;

    private void Filter_Click(object sender, RoutedEventArgs e) => Apply();

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => Sys.OpenInExplorer(DownloadsService.Folder);

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is DlFile f) Sys.OpenInExplorer(f.Path);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var sel = _files.Where(f => f.Selected).ToList();
        if (sel.Count == 0) { Sys.Info(Tr("İşaretli dosya yok.")); return; }
        long bytes = sel.Sum(f => f.Size);
        if (!Sys.Confirm(Trf("{0} dosya ({1}) Geri Dönüşüm Kutusu'na gönderilecek.\n\nDevam edilsin mi?", sel.Count, Fmt.Bytes(bytes)), Tr("İndirilenleri temizle"))) return;
        _busy = true;
        var paths = sel.Select(f => f.Path).ToList();
        await Task.Run(() => RecycleBin.Send(paths));
        ActionLog.Recycled(paths, bytes, Tr("İndirilenler"));
        _busy = false;
        Status.Text = Trf("✓ {0} dosya Geri Dönüşüm Kutusu'na gönderildi ({1}).", sel.Count, Fmt.Bytes(bytes));
        await LoadAsync();
    }

    private async void Organize_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var topLevel = _files.Where(f => DownloadsService.FolderFor(f.Type) != "" &&
                                         string.Equals(System.IO.Path.GetDirectoryName(f.Path), DownloadsService.Folder, StringComparison.OrdinalIgnoreCase)).ToList();
        if (topLevel.Count == 0) { Sys.Info(Tr("Klasörlenecek dosya yok; İndirilenler zaten düzenli.")); return; }
        var groups = string.Join("\n", topLevel.GroupBy(f => DownloadsService.FolderFor(f.Type)).Select(g => Trf("•  {0}: {1} dosya", g.Key, g.Count())));
        if (!Sys.Confirm(Trf("İndirilenler'in ana klasöründeki {0} dosya şu alt klasörlere taşınacak:\n\n{1}\n\nİşlem Geçmişi'nden geri alınabilir. Devam edilsin mi?", topLevel.Count, groups), Tr("Türlere göre klasörle")))
            return;
        _busy = true;
        var moved = await Task.Run(() => DownloadsService.Organize(topLevel));
        if (moved.Count > 0)
            ActionLog.Add(ActionKind.Moved, Trf("İndirilenler düzenlendi: {0} dosya alt klasörlere taşındı", moved.Count), DownloadsService.Folder,
                          moved.SelectMany(m => new[] { m.from, m.to }));
        _busy = false;
        Status.Text = Trf("✓ {0} dosya klasörlendi.", moved.Count);
        await LoadAsync();
    }
}
