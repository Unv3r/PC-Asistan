using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class UpdatesPage : UserControl
{
    private List<UpdateItem> _items = new();
    private bool _loaded, _busy;

    public UpdatesPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true; RefreshBtn.IsEnabled = false;
        Summary.Text = "Güncellemeler denetleniyor…";
        Status.Text = "Bu işlem 10–60 saniye sürebilir.";
        try
        {
            string? err = null;
            _items = await Task.Run(() => UpdatesService.List(out err));
            Grid.ItemsSource = _items;
            if (err != null) { Summary.Text = "winget kullanılamıyor"; Status.Text = err; return; }
            Summary.Text = _items.Count == 0 ? "✓ Tüm programlar güncel görünüyor." : $"{_items.Count} programın güncellemesi var";
            Status.Text = "Ctrl/Shift ile birden fazla seçebilirsin. Güncelleme bittikten sonra “Yenile”ye bas.";
        }
        finally { _busy = false; RefreshBtn.IsEnabled = true; }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Selected_Click(object sender, RoutedEventArgs e)
    {
        var sel = Grid.SelectedItems.Cast<UpdateItem>().ToList();
        if (sel.Count == 0) { Sys.Info("Önce listeden program seç."); return; }
        UpdatesService.UpgradeInConsole(sel);
        foreach (var i in sel) i.State = "Konsolda başlatıldı";
        ActionLog.Add(ActionKind.Other, $"{sel.Count} program için güncelleme başlatıldı", string.Join(", ", sel.Select(i => $"{i.Name} → {i.Available}")));
    }

    private void All_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0) { Sys.Info("Güncellenecek program yok."); return; }
        if (!Sys.Confirm($"{_items.Count} programın tümü güncellenecek. Açık olan programları kapatman önerilir.\n\nDevam edilsin mi?", "Tümünü güncelle")) return;
        UpdatesService.UpgradeAllInConsole();
        foreach (var i in _items) i.State = "Konsolda başlatıldı";
        ActionLog.Add(ActionKind.Other, $"Tüm güncellemeler başlatıldı ({_items.Count} program)", string.Join(", ", _items.Select(i => i.Name)));
    }

    private async void Pack_Click(object sender, RoutedEventArgs e)
    {
        if (!Sys.Confirm("Kurulu programlarının listesi (winget), elle kurulması gerekenler ve VS Code eklentileri bir klasöre kaydedilecek. " +
                         "Yeni bilgisayarda o klasördeki kur.cmd'ye çift tıklayınca programlar tek seferde kurulur.\n\nPaket oluşturulsun mu?", "Yeni bilgisayar paketi")) return;
        PackBtn.IsEnabled = false;
        var folder = MigrationService.DefaultFolder();
        try
        {
            var r = await Task.Run(() => MigrationService.Create(folder, m => Dispatcher.BeginInvoke(() => Status.Text = m)));
            if (r.Error != null) { Sys.Info("Paket oluşturulamadı: " + r.Error); return; }
            Status.Text = $"✓ Paket hazır: {r.WingetCount} program otomatik, {r.Manual.Count} program elle kurulacak" + (r.VsCodeExtensions > 0 ? $", {r.VsCodeExtensions} VS Code eklentisi." : ".");
            Sys.OpenInExplorer(Path.Combine(r.Folder, "kur.cmd"));
        }
        finally { PackBtn.IsEnabled = true; }
    }
}
