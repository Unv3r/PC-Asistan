using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using PCAsistan.Core;

namespace PCAsistan.Views;

public record ScanTarget(string Path, string Label);

/// <summary>Depolama, eski dosyalar ve kopyalar sayfalarının ortak tarama çubuğu.</summary>
public partial class ScanBar : UserControl
{
    private static readonly List<ScanTarget> SharedTargets = new();
    private static CancellationTokenSource? _cts;
    private static event Action? ScanStateChanged;
    private static DiskScanner? _active;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };

    public ScanBar()
    {
        InitializeComponent();
        if (SharedTargets.Count == 0)
        {
            foreach (var v in SystemInfo.Volumes())
                SharedTargets.Add(new(v.Name, $"{v.Title}  —  {Fmt.Bytes(v.Used)} dolu"));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            SharedTargets.Add(new(home, $"Kullanıcı klasörüm ({home})"));
        }
        Target.ItemsSource = SharedTargets;
        Target.SelectedIndex = 0;

        _timer.Tick += (_, _) => UpdateProgress();
        Loaded += (_, _) => { ScanStateChanged += Sync; ScanStore.Changed += Sync; Sync(); };
        Unloaded += (_, _) => { ScanStateChanged -= Sync; ScanStore.Changed -= Sync; _timer.Stop(); };
    }

    private void Sync()
    {
        Dispatcher.Invoke(() =>
        {
            bool running = _cts != null;
            ScanBtn.Content = running ? "Durdur" : "Taramayı başlat";
            Busy.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            Target.IsEnabled = !running;
            if (running) _timer.Start();
            else
            {
                _timer.Stop();
                var r = ScanStore.Last;
                if (r != null)
                    Status.Text = $"Son tarama: {r.Root} · {Fmt.Bytes(r.TotalSize)} · {r.FileCount:N0} dosya · {r.Duration.TotalSeconds:0.0} sn"
                                  + (r.Inaccessible > 0 ? $" · {r.Inaccessible:N0} klasöre erişilemedi" : "");
            }
        });
    }

    private void UpdateProgress()
    {
        if (_active == null) return;
        Status.Text = $"{_active.FilesSeen:N0} dosya · {Fmt.Bytes(_active.BytesSeen)} · {_active.Current}";
    }

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Taranacak klasörü seç" };
        if (dlg.ShowDialog() != true) return;
        var t = new ScanTarget(dlg.FolderName, dlg.FolderName);
        SharedTargets.Insert(0, t);
        Target.ItemsSource = null; Target.ItemsSource = SharedTargets;
        Target.SelectedItem = t;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; }
        if (Target.SelectedItem is not ScanTarget t || !Directory.Exists(t.Path)) return;

        _cts = new CancellationTokenSource();
        _active = new DiskScanner();
        ScanStateChanged?.Invoke();
        try
        {
            var scanner = _active; var token = _cts.Token;
            var result = await Task.Run(() => scanner.Scan(t.Path, token), token);
            _cts = null; _active = null;
            ScanStore.Set(result);
        }
        catch (OperationCanceledException)
        {
            _cts = null; _active = null;
            Status.Text = "Tarama durduruldu.";
        }
        finally
        {
            _cts = null; _active = null;
            ScanStateChanged?.Invoke();
        }
    }
}
