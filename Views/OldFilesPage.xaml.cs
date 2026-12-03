using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class OldFilesPage : UserControl
{
    private bool _ready;

    public OldFilesPage()
    {
        InitializeComponent();
        CatBox.ItemsSource = new[] { Tr("Tümü") }.Concat(FileCategories.Order).ToList();
        CatBox.SelectedIndex = 0;
        _ready = true;
        Loaded += (_, _) => { ScanStore.Changed += OnScan; Apply(); };
        Unloaded += (_, _) => ScanStore.Changed -= OnScan;
    }

    private void OnScan() => Dispatcher.Invoke(Apply);
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (_ready) Apply(); }

    private void Apply()
    {
        var r = ScanStore.Last;
        if (r == null) return;
        int days = int.Parse((string)((ComboBoxItem)AgeBox.SelectedItem).Tag);
        long min = long.Parse((string)((ComboBoxItem)SizeBox.SelectedItem).Tag) << 20;
        string cat = (string)CatBox.SelectedItem;
        bool excl = ExcludeSys.IsChecked == true;
        var cutoff = DateTime.Now.AddDays(-days);

        var list = r.BigFiles
            .Where(f => f.Size >= min && f.LastUsed < cutoff)
            .Where(f => cat == Tr("Tümü") || f.Category == cat)
            .Where(f => !excl || !PathFilters.IsSystem(f.Path))
            .OrderByDescending(f => f.Size)
            .ToList();
        Grid.ItemsSource = list;
        Summary.Text = list.Count == 0
            ? Tr("Bu ölçütlere uyan dosya bulunamadı.")
            : Trf("{0:N0} dosya · toplam {1} uzun süredir kullanılmıyor", list.Count, Fmt.Bytes(list.Sum(f => f.Size)));
    }

    private List<FileEntry> Selected() => Grid.SelectedItems.Cast<FileEntry>().ToList();

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is FileEntry f) Sys.OpenInExplorer(f.Path);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = Selected();
        if (sel.Count == 0) { Sys.Info(Tr("Önce listeden dosya seç (Ctrl / Shift ile birden fazla).")); return; }
        if (!Sys.Confirm(Trf("{0} dosya ({1}) Geri Dönüşüm Kutusu'na taşınsın mı?\n\nGeri Dönüşüm Kutusu'nu boşaltınca alan açılır.", sel.Count, Fmt.Bytes(sel.Sum(f => f.Size))))) return;
        RecycleBin.Send(sel.Select(f => f.Path));
        var gone = sel.Where(f => !File.Exists(f.Path)).ToList();
        ActionLog.Recycled(gone.Select(f => f.Path), gone.Sum(f => f.Size), Tr("Kullanılmayan Dosyalar"));
        Remove(gone);
    }

    private async void Move_Click(object sender, RoutedEventArgs e)
    {
        var sel = Selected();
        if (sel.Count == 0) { Sys.Info(Tr("Önce listeden dosya seç.")); return; }
        var dlg = new OpenFolderDialog { Title = Tr("Dosyalar nereye taşınsın? (örn. harici disk)") };
        if (dlg.ShowDialog() != true) return;
        var dest = dlg.FolderName;
        if (!Sys.Confirm(Trf("{0} dosya ({1}) şuraya taşınacak:\n{2}\n\nDevam edilsin mi?", sel.Count, Fmt.Bytes(sel.Sum(f => f.Size)), dest))) return;

        Summary.Text = Tr("Taşınıyor…");
        var pairs = new List<string>();
        var moved = await Task.Run(() =>
        {
            var ok = new List<FileEntry>();
            foreach (var f in sel)
            {
                try
                {
                    var target = Path.Combine(dest, f.Name);
                    int n = 1;
                    while (File.Exists(target))
                        target = Path.Combine(dest, $"{Path.GetFileNameWithoutExtension(f.Name)} ({n++}){f.Ext}");
                    File.Move(f.Path, target);
                    ok.Add(f);
                    pairs.Add(f.Path); pairs.Add(target);
                }
                catch { }
            }
            return ok;
        });
        if (moved.Count > 0)
            ActionLog.Add(ActionKind.Moved, Trf("{0} dosya taşındı ({1})", moved.Count, Fmt.Bytes(moved.Sum(f => f.Size))), Tr("Hedef: ") + dest, pairs);
        Remove(moved);
        Sys.Info(Trf("{0} / {1} dosya taşındı.", moved.Count, sel.Count));
    }

    private void Remove(IEnumerable<FileEntry> gone)
    {
        var set = gone.ToHashSet();
        ScanStore.Last?.BigFiles.RemoveAll(set.Contains);
        Apply();
    }
}
