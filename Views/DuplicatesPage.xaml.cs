using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class DuplicatesPage : UserControl
{
    /// <summary>Listede gösterilecek en fazla grup (en çok yer israf edenler).</summary>
    private const int MaxGroups = 300;

    private List<DupFile> _rows = new();
    private CancellationTokenSource? _cts;

    public DuplicatesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => ScanStore.Changed += OnScan;
        Unloaded += (_, _) => ScanStore.Changed -= OnScan;
    }

    private void OnScan() => Dispatcher.Invoke(() =>
    {
        _rows.Clear(); Grid.ItemsSource = null; Selection.Text = "";
        Summary.Text = "Tarama tamamlandı. Şimdi “Kopyaları bul”a bas.";
    });

    private async void Find_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; }
        var r = ScanStore.Last;
        if (r == null) { Sys.Info("Önce yukarıdan bir sürücü veya klasör tara."); return; }

        _cts = new CancellationTokenSource();
        FindBtn.Content = "Durdur";
        ExcludeBox.IsEnabled = false;
        Grid.ItemsSource = null;
        var finder = new DuplicateFinder { Status = "Hazırlanıyor…" };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) => { if (finder.Status != "") Summary.Text = finder.Status; };
        timer.Start();
        try
        {
            bool exclude = ExcludeBox.IsChecked == true;
            var files = r.BigFiles.Where(f => !exclude || (!PathFilters.IsSystem(f.Path) && !PathFilters.IsDev(f.Path))).ToList();
            var token = _cts.Token;
            var groups = await Task.Factory.StartNew(() => finder.Find(files, token), token,
                                                     TaskCreationOptions.LongRunning, TaskScheduler.Default);
            long waste = groups.Sum(g => g[0].Size * (g.Count - 1));
            ShowGroups(groups.Take(MaxGroups).ToList());
            Summary.Text = groups.Count == 0
                ? "Kopya dosya bulunamadı."
                : $"{groups.Count:N0} kopya grubu · {Fmt.Bytes(waste)} boşa yer kaplıyor"
                  + (groups.Count > MaxGroups ? $"  (en çok yer kaplayan {MaxGroups} grup gösteriliyor)" : "");
        }
        catch (OperationCanceledException) { Summary.Text = "Arama durduruldu."; }
        finally
        {
            timer.Stop();
            _cts = null;
            FindBtn.Content = "Kopyaları bul";
            ExcludeBox.IsEnabled = true;
        }
    }

    private void ShowGroups(List<List<FileEntry>> groups)
    {
        _rows = new List<DupFile>();
        int gi = 0;
        foreach (var g in groups)
        {
            gi++;
            var key = $"Grup {gi:000} ·{g.Count} kopya · {Fmt.Bytes(g[0].Size)} her biri · {Fmt.Bytes(g[0].Size * (g.Count - 1))} israf";
            _rows.AddRange(g.OrderBy(f => f.Created).Select(f => new DupFile { File = f, GroupKey = key }));
        }
        Rebind();
    }

    private void Rebind()
    {
        var view = new ListCollectionView(_rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DupFile.GroupKey)));
        Grid.ItemsSource = view;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        long size = 0; int count = 0;
        foreach (var r in _rows) if (r.Selected) { count++; size += r.File.Size; }
        Selection.Text = count == 0 ? "Silmek istediklerini işaretle veya “Otomatik seç”i kullan."
                                    : $"{count} dosya işaretli · {Fmt.Bytes(size)}";
    }

    private void Check_Click(object sender, RoutedEventArgs e) => UpdateSelection();

    private void Auto_Click(object sender, RoutedEventArgs e)
    {
        string? last = null;
        foreach (var r in _rows)
        {
            r.Selected = r.GroupKey == last; // her grubun ilk (en eski) dosyası korunur
            last = r.GroupKey;
        }
        UpdateSelection();
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is DupFile f) Sys.OpenInExplorer(f.Path);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = _rows.Where(r => r.Selected).ToList();
        if (sel.Count == 0) { Sys.Info("Silinecek dosyaları “Sil” sütunundan işaretle."); return; }

        // Güvenlik: bir grubun tüm kopyaları silinmesin
        var totals = _rows.GroupBy(r => r.GroupKey).ToDictionary(g => g.Key, g => g.Count());
        int fullGroups = sel.GroupBy(r => r.GroupKey).Count(g => g.Count() == totals[g.Key]);
        if (fullGroups > 0)
        {
            Sys.Info($"{fullGroups} grupta tüm kopyalar işaretli. Her gruptan en az bir dosya kalmalı; lütfen işaretleri düzelt.");
            return;
        }
        if (!Sys.Confirm($"{sel.Count} kopya dosya ({Fmt.Bytes(sel.Sum(r => r.File.Size))}) Geri Dönüşüm Kutusu'na taşınsın mı?")) return;

        RecycleBin.Send(sel.Select(r => r.Path));
        var gone = sel.Where(r => !File.Exists(r.Path)).ToHashSet();
        var goneFiles = gone.Select(g => g.File).ToHashSet();
        ActionLog.Recycled(gone.Select(g => g.Path), goneFiles.Sum(f => f.Size), "Kopya Dosyalar");
        ScanStore.Last?.BigFiles.RemoveAll(goneFiles.Contains);

        // Silinenleri ve tek dosyası kalan grupları listeden çıkar
        _rows = _rows.Where(r => !gone.Contains(r)).ToList();
        var remaining = _rows.GroupBy(r => r.GroupKey).ToDictionary(g => g.Key, g => g.Count());
        _rows = _rows.Where(r => remaining[r.GroupKey] > 1).ToList();
        Rebind();
        Sys.Info($"{gone.Count} dosya Geri Dönüşüm Kutusu'na taşındı.");
    }
}
