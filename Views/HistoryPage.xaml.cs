using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class HistoryPage : UserControl
{
    private List<ActionEntry> _all = new();

    public HistoryPage()
    {
        InitializeComponent();
        ActionLog.Changed += OnChanged;
        IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
    }

    private void OnChanged() => Dispatcher.BeginInvoke(() => { if (IsVisible) Reload(); });

    private void Reload()
    {
        _all = ActionLog.Load().OrderByDescending(a => a.Time).ToList();
        Apply();
    }

    private void Apply()
    {
        var list = UndoableOnly.IsChecked == true ? _all.Where(a => a.CanUndo).ToList() : _all;
        Grid.ItemsSource = list;
        Summary.Text = _all.Count == 0 ? "Henüz kayıtlı işlem yok." : $"{_all.Count} işlem · {_all.Count(a => a.CanUndo)} tanesi geri alınabilir";
    }

    private void Filter_Click(object sender, RoutedEventArgs e) => Apply();

    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is ActionEntry a && a.Detail != "") Sys.Info(a.Title + "\n\n" + a.Detail, "İşlem ayrıntısı");
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ActionEntry a) { Sys.Info("Önce listeden bir işlem seç."); return; }
        if (!a.CanUndo) { Sys.Info(a.Undone ? "Bu işlem zaten geri alınmış." : "Bu işlem geri alınamaz (kalıcı silme, kaldırma vb.)."); return; }
        if (!Sys.Confirm($"Şu işlem geri alınsın mı?\n\n{a.Title}", "Geri al")) return;
        Status.Text = "Geri alınıyor…";
        var err = await Task.Run(() => ActionLog.Undo(a));
        Status.Text = err == null ? "✓ Geri alındı: " + a.Title : "Geri alınamadı: " + err;
        if (err != null) Sys.Info(err, "Geri alınamadı");
        Reload();
    }
}
