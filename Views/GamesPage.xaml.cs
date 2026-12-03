using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class GamesPage : UserControl
{
    private List<Game> _games = new();
    private bool _loaded, _ready;

    public GamesPage()
    {
        InitializeComponent();
        _ready = true;
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        Summary.Text = "Oyunlar aranıyor…";
        _games = await Task.Run(GamesService.Find);
        Apply();
        Status.Text = "Boyutlar ve son oynanma tarihleri hesaplanıyor…";
        await Task.Run(() => GamesService.Fill(_games, CancellationToken.None));
        Apply();
        var dFree = DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed && !d.Name.StartsWith("C"))
                             .Select(d => $"{d.Name.TrimEnd('\\')} sürücüsünde {Fmt.Bytes(d.AvailableFreeSpace)} boş").FirstOrDefault();
        Status.Text = "Nokta renkleri: yeşil yakın zamanda, sarı 2 aydan, turuncu 6 aydan uzun süredir oynanmadı."
                      + (dFree != null ? $"  ·  {dFree}." : "");
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) Apply(); }

    private void Apply()
    {
        var tag = (string)((ComboBoxItem)FilterBox.SelectedItem).Tag;
        IEnumerable<Game> q = _games;
        if (tag == "C") q = q.Where(g => g.Drive == "C:");
        else if (int.TryParse(tag, out var days) && days > 0)
            q = q.Where(g => g.LastPlayed is DateTime t && t < DateTime.Now.AddDays(-days));
        var list = q.OrderByDescending(g => g.Size).ToList();
        Grid.ItemsSource = list;
        long onC = _games.Where(g => g.Drive == "C:").Sum(g => g.Size);
        Summary.Text = $"{list.Count} oyun · {Fmt.Bytes(list.Sum(g => g.Size))}" + (onC > 0 ? $"   (C: sürücüsünde {Fmt.Bytes(onC)})" : "");
    }

    private Game? Sel()
    {
        if (Grid.SelectedItem is Game g) return g;
        Sys.Info("Önce listeden bir oyun seç.");
        return null;
    }

    private void Play_Click(object sender, RoutedEventArgs e) { if (Sel() is { } g) GamesService.Launch(g); }
    private void Open_Click(object sender, RoutedEventArgs e) { if (Grid.SelectedItem is Game g) Sys.OpenInExplorer(g.InstallDir); }

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        if (Sel() is not { } g) return;
        MessageBox.Show(GamesService.MoveHelp(g), $"“{g.Name}” nasıl taşınır?", MessageBoxButton.OK, MessageBoxImage.Information);
        if (g.Store == "Steam") try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("steam://open/settings") { UseShellExecute = true }); } catch { }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (Sel() is not { } g) return;
        if (!Sys.Confirm($"“{g.Name}” ({g.SizeText}) kaldırılsın mı?\n\n{g.Store} kendi kaldırma penceresini açacak; işlemi oradan onayla.", "Oyunu kaldır")) return;
        var msg = GamesService.Uninstall(g);
        ActionLog.Add(ActionKind.Uninstall, $"“{g.Name}” için kaldırma başlatıldı", $"{g.Store} · {g.SizeText}");
        if (msg != null) Sys.Info(msg);
    }
}
