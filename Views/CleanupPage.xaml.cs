using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class CleanupPage : UserControl
{
    private List<CleanItem> _items = new();
    private bool _loaded;

    public CleanupPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await AnalyzeAsync(); } };
    }

    private void SetBusy(bool busy, string status)
    {
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CleanBtn.IsEnabled = RefreshBtn.IsEnabled = !busy;
        Status.Text = status;
    }

    private async Task AnalyzeAsync()
    {
        SetBusy(true, Tr("Gereksiz dosyalar aranıyor…"));
        Total.Text = Tr("Hesaplanıyor…");
        _items = await Task.Run(CleanupService.Analyze);
        Items.ItemsSource = _items;
        UpdateTotal();
        long all = _items.Sum(i => i.Size);
        SetBusy(false, Trf("Toplam {0} temizlenebilir alan bulundu.", Fmt.Bytes(all))
                        + (Sys.IsAdmin ? "" : Tr(" Sistem klasörleri için sol alttan yönetici modunu açabilirsin.")));
    }

    private void UpdateTotal() => Total.Text = Fmt.Bytes(_items.Where(i => i.Selected).Sum(i => i.Size));

    private void Sel_Changed(object sender, RoutedEventArgs e) => UpdateTotal();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await AnalyzeAsync();

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var sel = _items.Where(i => i.Selected && i.Size > 0).ToList();
        if (sel.Count == 0) { Sys.Info(Tr("Temizlenecek bir şey seçilmedi.")); return; }
        var list = string.Join("\n", sel.Select(i => $"•  {i.Name} — {i.SizeText}"));
        if (!Sys.Confirm(Trf("Aşağıdakiler kalıcı olarak silinecek:\n\n{0}\n\nDevam edilsin mi?", list), Tr("Temizlik onayı"))) return;

        SetBusy(true, Tr("Temizleniyor…"));
        long freed = 0;
        foreach (var item in sel)
        {
            Status.Text = Trf("Temizleniyor: {0}…", item.Name);
            freed += await Task.Run(() => CleanupService.Clean(item));
        }
        ActionLog.Add(ActionKind.Cleanup, Trf("Temizlik: {0} boşaltıldı", Fmt.Bytes(freed)), string.Join(", ", sel.Select(i => i.Name)));
        await Task.Run(() => Parallel.ForEach(_items, CleanupService.Measure));
        UpdateTotal();
        long left = sel.Sum(i => i.Size);
        SetBusy(false, Trf("✓ {0} alan boşaltıldı.", Fmt.Bytes(freed))
                        + (left > 0 ? Trf(" {0} kullanımda olduğu için atlandı (açık programlar kapatılınca silinebilir).", Fmt.Bytes(left)) : ""));
    }
}
