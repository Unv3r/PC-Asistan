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
        Summary.Text = Tr("Güncellemeler denetleniyor…");
        Status.Text = Tr("Bu işlem 10–60 saniye sürebilir.");
        try
        {
            string? err = null;
            _items = await Task.Run(() => UpdatesService.List(out err));
            Grid.ItemsSource = _items;
            if (err != null) { Summary.Text = Tr("winget kullanılamıyor"); Status.Text = err; return; }
            Summary.Text = _items.Count == 0 ? Tr("✓ Tüm programlar güncel görünüyor.") : Trf("{0} programın güncellemesi var", _items.Count);
            Status.Text = Tr("Ctrl/Shift ile birden fazla seçebilirsin. Güncelleme bittikten sonra “Yenile”ye bas.");
        }
        finally { _busy = false; RefreshBtn.IsEnabled = true; }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Selected_Click(object sender, RoutedEventArgs e)
    {
        var sel = Grid.SelectedItems.Cast<UpdateItem>().ToList();
        if (sel.Count == 0) { Sys.Info(Tr("Önce listeden program seç.")); return; }
        UpdatesService.UpgradeInConsole(sel);
        foreach (var i in sel) i.State = Tr("Konsolda başlatıldı");
        ActionLog.Add(ActionKind.Other, Trf("{0} program için güncelleme başlatıldı", sel.Count), string.Join(", ", sel.Select(i => $"{i.Name} → {i.Available}")));
    }

    private void All_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0) { Sys.Info(Tr("Güncellenecek program yok.")); return; }
        if (!Sys.Confirm(Trf("{0} programın tümü güncellenecek. Açık olan programları kapatman önerilir.\n\nDevam edilsin mi?", _items.Count), Tr("Tümünü güncelle"))) return;
        UpdatesService.UpgradeAllInConsole();
        foreach (var i in _items) i.State = Tr("Konsolda başlatıldı");
        ActionLog.Add(ActionKind.Other, Trf("Tüm güncellemeler başlatıldı ({0} program)", _items.Count), string.Join(", ", _items.Select(i => i.Name)));
    }

    private async void Pack_Click(object sender, RoutedEventArgs e)
    {
        if (!Sys.Confirm(Tr("Kurulu programlarının listesi (winget), elle kurulması gerekenler ve VS Code eklentileri bir klasöre kaydedilecek. ") +
                         Tr("Yeni bilgisayarda o klasördeki kur.cmd'ye çift tıklayınca programlar tek seferde kurulur.\n\nPaket oluşturulsun mu?"), Tr("Yeni bilgisayar paketi"))) return;
        PackBtn.IsEnabled = false;
        var folder = MigrationService.DefaultFolder();
        try
        {
            var r = await Task.Run(() => MigrationService.Create(folder, m => Dispatcher.BeginInvoke(() => Status.Text = m)));
            if (r.Error != null) { Sys.Info(Tr("Paket oluşturulamadı: ") + r.Error); return; }
            Status.Text = Trf("✓ Paket hazır: {0} program otomatik, {1} program elle kurulacak", r.WingetCount, r.Manual.Count) + (r.VsCodeExtensions > 0 ? Trf(", {0} VS Code eklentisi.", r.VsCodeExtensions) : ".");
            Sys.OpenInExplorer(Path.Combine(r.Folder, "kur.cmd"));
        }
        finally { PackBtn.IsEnabled = true; }
    }
}
