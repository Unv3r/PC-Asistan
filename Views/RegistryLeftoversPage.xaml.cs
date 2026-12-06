using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class RegistryLeftoversPage : UserControl
{
    private List<LeftoverItem> _items = new();
    private bool _busy;

    public RegistryLeftoversPage()
    {
        InitializeComponent();
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        ScanBtn.IsEnabled = DeleteBtn.IsEnabled = false;
        Summary.Text = Tr("Taranıyor…");
        var progress = new Progress<string>(s => Status.Text = s);
        try
        {
            _items = await Task.Run(() => RegistryLeftovers.Scan(((IProgress<string>)progress).Report));
            Grid.ItemsSource = _items.OrderBy(i => i.Kind == LeftoverKind.SoftwareKey ? 1 : 0).ThenBy(i => i.Name).ToList();
            Status.Text = "";
            AdminNote.Visibility = !Sys.IsAdmin && _items.Any(i => i.NeedsAdmin) ? Visibility.Visible : Visibility.Collapsed;
            UpdateSummary();
        }
        catch (Exception ex)
        {
            Summary.Text = Tr("Taranamadı: ") + ex.Message;
        }
        finally
        {
            _busy = false;
            ScanBtn.IsEnabled = true;
        }
    }

    private void UpdateSummary()
    {
        int sel = _items.Count(i => i.Selected);
        Summary.Text = _items.Count == 0
            ? Tr("✓ Kalıntı bulunamadı.")
            : Trf("{0} olası kalıntı · {1} seçili", _items.Count, sel);
        DeleteBtn.IsEnabled = sel > 0 && !_busy;
    }

    private void Check_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items) i.Selected = true;
        UpdateSummary();
    }

    private void ClearSel_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items) i.Selected = false;
        UpdateSummary();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = _items.Where(i => i.Selected).ToList();
        if (sel.Count == 0 || _busy) return;
        var names = string.Join("\n", sel.Take(12).Select(i => "•  " + i.Name)) + (sel.Count > 12 ? "\n…" : "");
        if (!Sys.Confirm(Trf("{0} kayıt defteri anahtarı silinecek:\n\n{1}\n\nHer biri önce .reg dosyasına yedeklenir; İşlem Geçmişi'nden geri yüklenebilir. Devam edilsin mi?", sel.Count, names),
                Tr("Kayıt Defteri Kalıntıları")))
            return;

        _busy = true;
        ScanBtn.IsEnabled = DeleteBtn.IsEnabled = false;
        Status.Text = Tr("Yedekleniyor ve siliniyor…");
        var (deleted, errors) = await Task.Run(() => RegistryLeftovers.Delete(sel));
        _busy = false;
        ScanBtn.IsEnabled = true;

        var failed = new HashSet<string>(errors.Select(x => x.Split(':')[0]));
        _items = _items.Where(i => !i.Selected || failed.Any(f => i.FullPath.StartsWith(f))).ToList();
        Grid.ItemsSource = _items.OrderBy(i => i.Kind == LeftoverKind.SoftwareKey ? 1 : 0).ThenBy(i => i.Name).ToList();
        UpdateSummary();
        Status.Text = Trf("✓ {0} anahtar silindi. İşlem Geçmişi'nden geri alınabilir.", deleted);
        if (errors.Count > 0) Sys.Info(string.Join("\n", errors.Take(15)), Tr("Kayıt Defteri Kalıntıları"));
    }
}
