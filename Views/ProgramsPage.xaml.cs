using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class ProgramsPage : UserControl
{
    private List<InstalledProgram> _all = new();
    private bool _loaded, _ready;

    public ProgramsPage()
    {
        InitializeComponent();
        _ready = true;
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        Status.Text = "Programlar okunuyor…";
        _all = await Task.Run(ProgramsService.Load);
        Apply();
        Status.Text = "Son kullanım tarihleri ve boyutlar hesaplanıyor…";
        await Task.Run(() => ProgramsService.FillUsage(_all));
        Apply();
        Status.Text = Sys.IsAdmin
            ? "Son kullanım bilgisi Windows kayıtlarından alındı. Nokta renkleri: yeşil yakın zamanda, turuncu 6 aydan uzun."
            : "İpucu: Yönetici modunda daha doğru son kullanım bilgisi alınır (Prefetch). Noktanın üzerine gelince kaynağı görünür.";
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) { if (_ready) Apply(); }

    private void Apply()
    {
        var q = Search.Text.Trim();
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        int days = int.Parse((string)((ComboBoxItem)UsageBox.SelectedItem).Tag);
        var cutoff = DateTime.Now.AddDays(-days);
        var list = _all
            .Where(p => q == "" || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Where(p => days == 0 || (p.LastUsed is DateTime t && t < cutoff))
            .ToList();
        if (days > 0) list = list.OrderByDescending(p => p.Size).ToList();
        Grid.ItemsSource = list;
        Summary.Text = $"{list.Count} program · {Fmt.Bytes(list.Sum(p => p.Size))}";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not InstalledProgram p) return;
        var dir = Directory.Exists(p.InstallLocation) ? p.InstallLocation : Path.GetDirectoryName(p.DisplayIcon);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) Sys.OpenInExplorer(dir);
        else Sys.Info("Bu programın kurulum klasörü bilinmiyor.");
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not InstalledProgram p) { Sys.Info("Önce listeden bir program seç."); return; }
        if (!Sys.Confirm($"“{p.Name}” kaldırılsın mı?\n\nProgramın kendi kaldırma sihirbazı açılacak; adımları oradan tamamla.", "Program kaldır")) return;
        await Task.Run(() => SecurityService.AutoRestorePoint($"{p.Name} kaldırılmadan önce"));
        if (!ProgramsService.Uninstall(p)) Sys.Info("Kaldırma programı başlatılamadı. Windows Ayarlar > Uygulamalar'dan kaldırmayı deneyebilirsin.");
        else ActionLog.Add(ActionKind.Uninstall, $"“{p.Name}” için kaldırma başlatıldı", p.Publisher);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
}
