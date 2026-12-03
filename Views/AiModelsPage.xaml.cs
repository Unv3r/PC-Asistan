using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class AiModelsPage : UserControl
{
    private List<AiModel> _models = new();
    private bool _loaded, _busy;

    public AiModelsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true; RefreshBtn.IsEnabled = false;
        Summary.Text = Tr("Modeller aranıyor…");
        try
        {
            _models = await Task.Run(() => AiModelService.Find(CancellationToken.None));
            Grid.ItemsSource = _models;
            Summary.Text = _models.Count == 0
                ? Tr("Yapay zekâ modeli bulunamadı.")
                : Trf("{0} model · toplam {1}", _models.Count, Fmt.Bytes(_models.Sum(m => m.Size)));
        }
        finally { _busy = false; RefreshBtn.IsEnabled = true; }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is AiModel m) Sys.OpenInExplorer(m.Location);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = Grid.SelectedItems.Cast<AiModel>().ToList();
        if (sel.Count == 0) { Sys.Info(Tr("Önce listeden model seç (Ctrl ile birden fazla).")); return; }
        var lines = string.Join("\n", sel.Select(m => $"•  {m.Name} ({m.Source}) — {m.SizeText}"));
        if (!Sys.Confirm(Trf("Bu modeller KALICI olarak silinecek:\n\n{0}\n\nToplam {1}. ", lines, Fmt.Bytes(sel.Sum(m => m.Size))) +
                         Tr("Modeli kullanan uygulama gerekirse yeniden indirir.\n\nDevam edilsin mi?"), Tr("Model sil"))) return;

        _busy = true;
        var errors = new List<string>();
        foreach (var m in sel)
        {
            Status.Text = Tr("Siliniyor: ") + m.Name;
            var err = await Task.Run(() => AiModelService.Delete(m));
            if (err != null) errors.Add($"{m.Name}: {err}");
        }
        _busy = false;
        ActionLog.Add(ActionKind.Deleted, Trf("{0} yapay zekâ modeli silindi ({1})", sel.Count - errors.Count, Fmt.Bytes(sel.Sum(m => m.Size))),
                      string.Join(", ", sel.Select(m => m.Name)));
        Status.Text = errors.Count == 0 ? Tr("✓ Silindi.") : Tr("Bazı modeller silinemedi.");
        if (errors.Count > 0) Sys.Info(string.Join("\n", errors));
        await LoadAsync();
    }
}
