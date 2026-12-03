using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PCAsistan.Core;

namespace PCAsistan.Views;

public class FolderRow
{
    public DirNode Node { get; init; } = new();
    public string Name { get; init; } = "";
    public long Size { get; init; }
    public double Percent { get; init; }
    public string SizeText => Fmt.Bytes(Size);
    public string Color => Percent >= 40 ? "#FF6B8B" : Percent >= 15 ? "#F5B83D" : "#4F8CFF";
}

public partial class StoragePage : UserControl
{
    private DirNode? _current;
    private string? _catFilter;

    public StoragePage()
    {
        InitializeComponent();
        Map.NodeClicked += Navigate;
        Loaded += (_, _) => { ScanStore.Changed += OnScan; if (ScanStore.Last != null) Show(ScanStore.Last); };
        Unloaded += (_, _) => ScanStore.Changed -= OnScan;
    }

    private void OnScan() => Dispatcher.Invoke(() => { _catFilter = null; Show(ScanStore.Last!); });

    private void Show(ScanResult r)
    {
        Empty.Visibility = Visibility.Collapsed;
        SummaryCard.Visibility = Visibility.Visible;
        Body.Visibility = Visibility.Visible;

        SumText.Text = Trf("{0} · {1:N0} dosya · {2:N0} klasör", Fmt.Bytes(r.TotalSize), r.FileCount, r.FolderCount);
        CatList.ItemsSource = r.Categories;
        ExtGrid.ItemsSource = r.Extensions;

        // Yığılmış renk çubuğu
        StackBar.Children.Clear();
        StackBar.ColumnDefinitions.Clear();
        int col = 0;
        foreach (var c in r.Categories.Where(c => c.Percent > 0.3))
        {
            StackBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Percent, GridUnitType.Star) });
            var rect = new Rectangle
            {
                Fill = (Brush)new BrushConverter().ConvertFromString(c.Color)!,
                Margin = new Thickness(0, 0, 2, 0),
                ToolTip = $"{c.Name}: {c.SizeText} (%{c.Percent:0.#})"
            };
            Grid.SetColumn(rect, col++);
            StackBar.Children.Add(rect);
        }

        Navigate(r.Tree);
        ApplyFilter();
    }

    private void Navigate(DirNode node)
    {
        _current = node;
        CurPath.Text = $"{node.FullPath}   ({Fmt.Bytes(node.Size)})";
        UpBtn.IsEnabled = node.Parent != null;
        var rows = node.Children.Select(c => new FolderRow
        {
            Node = c, Name = c.Name, Size = c.Size,
            Percent = node.Size == 0 ? 0 : c.Size * 100.0 / node.Size
        }).ToList();
        if (node.OwnFilesSize > 0)
            rows.Add(new FolderRow
            {
                Node = node, Name = Tr("(bu klasördeki dosyalar)"), Size = node.OwnFilesSize,
                Percent = node.Size == 0 ? 0 : node.OwnFilesSize * 100.0 / node.Size
            });
        FolderList.ItemsSource = rows.OrderByDescending(r => r.Size).ToList();
        Map.Node = node;
    }

    private void ViewMode_Click(object sender, RoutedEventArgs e)
    {
        if (Map == null || FolderList == null) return;
        bool map = MapMode.IsChecked == true;
        Map.Visibility = map ? Visibility.Visible : Visibility.Collapsed;
        FolderList.Visibility = map ? Visibility.Collapsed : Visibility.Visible;
        ViewHint.Text = map ? Tr("Kutunun büyüklüğü kapladığı alanla orantılı · içine girmek için tıkla") : Tr("Klasöre girmek için çift tıkla");
    }

    private void ApplyFilter()
    {
        var r = ScanStore.Last;
        if (r == null) return;
        IEnumerable<FileEntry> files = r.BigFiles;
        if (_catFilter != null) files = files.Where(f => f.Category == _catFilter);
        FileGrid.ItemsSource = files.Take(500).ToList();
        FilterText.Text = _catFilter == null ? Tr("En büyük 500 dosya") : Trf("Filtre: {0} (kaldırmak için tekrar tıkla)", _catFilter);
    }

    private void Cat_Click(object sender, RoutedEventArgs e)
    {
        var cat = (string)((Button)sender).Tag;
        _catFilter = _catFilter == cat ? null : cat;
        ApplyFilter();
    }

    private void Folder_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FolderList.SelectedItem is FolderRow row && row.Node != _current && row.Node.Children.Count + row.Node.OwnFilesSize > 0)
            Navigate(row.Node);
    }

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        if (_current?.Parent != null) Navigate(_current.Parent);
    }

    private void OpenCurrent_Click(object sender, RoutedEventArgs e)
    {
        var path = (FolderList.SelectedItem as FolderRow)?.Node.FullPath ?? _current?.FullPath;
        if (path != null) Sys.OpenInExplorer(path);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (FileGrid.SelectedItem is FileEntry f) Sys.OpenInExplorer(f.Path);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = FileGrid.SelectedItems.Cast<FileEntry>().ToList();
        if (sel.Count == 0) { Sys.Info(Tr("Önce listeden silinecek dosyaları seç.")); return; }
        if (!Sys.Confirm(Trf("{0} dosya ({1}) Geri Dönüşüm Kutusu'na taşınsın mı?\n\nGerekirse oradan geri alabilirsin.", sel.Count, Fmt.Bytes(sel.Sum(f => f.Size))))) return;
        RecycleBin.Send(sel.Select(f => f.Path));
        var deleted = sel.Where(f => !System.IO.File.Exists(f.Path)).ToHashSet();
        ActionLog.Recycled(deleted.Select(f => f.Path), deleted.Sum(f => f.Size), Tr("Depolama Analizi"));
        ScanStore.Last?.BigFiles.RemoveAll(deleted.Contains);
        ApplyFilter();
        Sys.Info(Trf("{0} dosya Geri Dönüşüm Kutusu'na taşındı.", deleted.Count));
    }
}
