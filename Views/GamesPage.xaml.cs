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
        Summary.Text = Tr("Oyunlar aranıyor…");
        _games = await Task.Run(GamesService.Find);
        Apply();
        Status.Text = Tr("Boyutlar ve son oynanma tarihleri hesaplanıyor…");
        await Task.Run(() => GamesService.Fill(_games, CancellationToken.None));
        Apply();
        var dFree = DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed && !d.Name.StartsWith("C"))
                             .Select(d => Trf("{0} sürücüsünde {1} boş", d.Name.TrimEnd('\\'), Fmt.Bytes(d.AvailableFreeSpace))).FirstOrDefault();
        Status.Text = Tr("Nokta renkleri: yeşil yakın zamanda, sarı 2 aydan, turuncu 6 aydan uzun süredir oynanmadı.")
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
        Summary.Text = Trf("{0} oyun · {1}", list.Count, Fmt.Bytes(list.Sum(g => g.Size))) + (onC > 0 ? Trf("   (C: sürücüsünde {0})", Fmt.Bytes(onC)) : "");
    }

    private Game? Sel()
    {
        if (Grid.SelectedItem is Game g) return g;
        Sys.Info(Tr("Önce listeden bir oyun seç."));
        return null;
    }

    private void Play_Click(object sender, RoutedEventArgs e) { if (Sel() is { } g) GamesService.Launch(g); }
    private void Open_Click(object sender, RoutedEventArgs e) { if (Grid.SelectedItem is Game g) Sys.OpenInExplorer(g.InstallDir); }

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        if (Sel() is not { } g) return;
        MessageBox.Show(GamesService.MoveHelp(g), Trf("“{0}” nasıl taşınır?", g.Name), MessageBoxButton.OK, MessageBoxImage.Information);
        if (g.Store == "Steam") try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("steam://open/settings") { UseShellExecute = true }); } catch { }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (Sel() is not { } g) return;
        if (!Sys.Confirm(Trf("“{0}” ({1}) kaldırılsın mı?\n\n{2} kendi kaldırma penceresini açacak; işlemi oradan onayla.", g.Name, g.SizeText, g.Store), Tr("Oyunu kaldır"))) return;
        var msg = GamesService.Uninstall(g);
        ActionLog.Add(ActionKind.Uninstall, Trf("“{0}” için kaldırma başlatıldı", g.Name), $"{g.Store} · {g.SizeText}");
        if (msg != null) Sys.Info(msg);
    }
}
