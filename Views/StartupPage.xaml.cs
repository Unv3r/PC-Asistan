using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class StartupPage : UserControl
{
    private List<StartupEntry> _items = new();

    public StartupPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _items = await Task.Run(StartupService.Load);
        Grid.ItemsSource = _items;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        int on = _items.Count(i => i.Enabled);
        Summary.Text = Trf("{0} başlangıç öğesi · {1} açık · {2} kapalı", _items.Count, on, _items.Count - on)
                       + (Sys.IsAdmin ? "" : Tr("   (Tüm kullanıcılar için olanları değiştirmek için yönetici modu gerekir)"));
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton tb || tb.DataContext is not StartupEntry item) return;
        bool target = !item.Enabled;
        if (!StartupService.SetEnabled(item, target))
            Sys.Info(Tr("Değişiklik yapılamadı. Bu öğe için yönetici modu gerekebilir."));
        tb.IsChecked = item.Enabled;
        UpdateSummary();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not StartupEntry s) return;
        if (File.Exists(s.ExePath)) Sys.OpenInExplorer(s.ExePath);
        else if (File.Exists(s.Command)) Sys.OpenInExplorer(s.Command);
        else Sys.Info(Tr("Programın dosyası bulunamadı:\n") + s.Command + Tr("\n\nProgram silinmiş olabilir; bu öğeyi kapatman güvenlidir."));
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
}
