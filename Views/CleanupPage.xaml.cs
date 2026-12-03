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
        SetBusy(true, "Gereksiz dosyalar aranıyor…");
        Total.Text = "Hesaplanıyor…";
        _items = await Task.Run(CleanupService.Analyze);
        Items.ItemsSource = _items;
        UpdateTotal();
        long all = _items.Sum(i => i.Size);
        SetBusy(false, $"Toplam {Fmt.Bytes(all)} temizlenebilir alan bulundu."
                        + (Sys.IsAdmin ? "" : " Sistem klasörleri için sol alttan yönetici modunu açabilirsin."));
    }

    private void UpdateTotal() => Total.Text = Fmt.Bytes(_items.Where(i => i.Selected).Sum(i => i.Size));

    private void Sel_Changed(object sender, RoutedEventArgs e) => UpdateTotal();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await AnalyzeAsync();

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var sel = _items.Where(i => i.Selected && i.Size > 0).ToList();
        if (sel.Count == 0) { Sys.Info("Temizlenecek bir şey seçilmedi."); return; }
        var list = string.Join("\n", sel.Select(i => $"•  {i.Name} — {i.SizeText}"));
        if (!Sys.Confirm($"Aşağıdakiler kalıcı olarak silinecek:\n\n{list}\n\nDevam edilsin mi?", "Temizlik onayı")) return;

        SetBusy(true, "Temizleniyor…");
        long freed = 0;
        foreach (var item in sel)
        {
            Status.Text = $"Temizleniyor: {item.Name}…";
            freed += await Task.Run(() => CleanupService.Clean(item));
        }
        ActionLog.Add(ActionKind.Cleanup, $"Temizlik: {Fmt.Bytes(freed)} boşaltıldı", string.Join(", ", sel.Select(i => i.Name)));
        await Task.Run(() => Parallel.ForEach(_items, CleanupService.Measure));
        UpdateTotal();
        long left = sel.Sum(i => i.Size);
        SetBusy(false, $"✓ {Fmt.Bytes(freed)} alan boşaltıldı."
                        + (left > 0 ? $" {Fmt.Bytes(left)} kullanımda olduğu için atlandı (açık programlar kapatılınca silinebilir)." : ""));
    }
}
