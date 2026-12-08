using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>New PC setup: tick the programs you want and they install one after another, silently, from their official sources.</summary>
public class InstallPage : UserControl
{
    private readonly StackPanel _cats = new();
    private readonly Dictionary<string, CheckBox> _boxes = new();
    private readonly Button _install;
    private readonly TextBlock _state = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _bar = new() { Height = 6, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBox _log = new()
    {
        IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Height = 180, Margin = new Thickness(0, 10, 0, 0),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap, Visibility = Visibility.Collapsed
    };
    private readonly TextBlock _status = Ui.Muted();
    private HashSet<string> _installed = new();
    private bool _busy, _loaded;
    private CancellationTokenSource? _cts;

    private static Brush B(string k) => Ui.Br(k);

    public InstallPage()
    {
        _install = Ui.Btn(Tr("Seçilenleri kur"), async (_, _) => await InstallSelected(), accent: true, right: 0);
        _install.IsEnabled = false;
        var root = Ui.Page(Tr("Program Kur"),
            Tr("Yeni bilgisayar ya da format sonrası: istediğin programları işaretle, hepsi tek tek, kurulum sihirbazı olmadan ve resmi kaynaklarından (winget) kurulsun. Kurulu olanlar işaretli ve soluk görünür."),
            out var scroll, _install);

        _status.Text = Tr("Kurulu programlar kontrol ediliyor…");
        _status.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(_status);
        root.Children.Add(_cats);
        Build();

        var outBox = new StackPanel { Children = { _state, _bar, _log } };
        var stop = Ui.Btn(Tr("Durdur"), (_, _) => _cts?.Cancel(), right: 0);
        root.Children.Add(Ui.Card(Tr("KURULUM"), outBox, stop,
            Sys.IsAdmin ? Tr("Yönetici modundasın: kurulumlar onay sormadan ilerler. (Spotify yönetici modunda kurulamaz.)")
                : Tr("Bazı programlar kurulurken Windows bir kez “izin ver” diye sorabilir. Yönetici modunda açarsan sormaz.")));

        var pack = Ui.Row(
            Ui.Btn(Tr("Paket dosyasından kur…"), (_, _) => Import()),
            Ui.Btn(Tr("Bu bilgisayarın listesini çıkar"), (_, _) => { if (Application.Current.MainWindow is MainWindow mw) mw.Open("updates"); }, right: 0));
        root.Children.Add(Ui.Card(Tr("ESKİ BİLGİSAYARDAN TAŞI"), pack, null,
            Tr("Eski bilgisayarda Güncellemeler sayfasındaki “Yeni bilgisayar paketi” ile kurulu programların listesini çıkar; yeni bilgisayarda burada “Paket dosyasından kur” ile o listedeki programların hepsini kur.")));

        Content = scroll;
        Loaded += async (_, _) => { if (!_loaded) await LoadInstalled(); };
    }

    private void Build()
    {
        foreach (var g in InstallService.Catalog.GroupBy(a => a.Category))
        {
            var wrap = new WrapPanel();
            foreach (var a in g)
            {
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = a.Name, Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
                if (a.Note.Length > 0) sp.Children.Add(new TextBlock { Text = Tr(a.Note), Style = Ui.St("Muted"), FontSize = 11 });
                var cb = new CheckBox { Content = sp, Width = 200, Margin = new Thickness(0, 8, 8, 4), VerticalContentAlignment = VerticalAlignment.Top, IsEnabled = false };
                cb.Click += (_, _) => Count();
                _boxes[a.Id] = cb;
                wrap.Children.Add(cb);
            }
            var card = Ui.Card(Tr(g.Key).ToUpper(Loc.Culture), wrap);
            _cats.Children.Add(card);
        }
    }

    private async Task LoadInstalled()
    {
        string? err = null;
        _installed = await Task.Run(() => InstallService.Installed(out err));
        _loaded = true;
        foreach (var a in InstallService.Catalog)
        {
            var cb = _boxes[a.Id];
            bool have = _installed.Contains(a.Id);
            cb.IsChecked = have;
            cb.IsEnabled = !have && err == null;
            cb.Opacity = have ? 0.55 : 1;
            cb.ToolTip = have ? Tr("Kurulu") : null;
        }
        _status.Text = err ?? Trf("{0} program zaten kurulu. Kurmak istediklerini işaretle.", _installed.Count);
        _status.Foreground = B(err != null ? "Bad" : "TextSecondary");
        Count();
    }

    private List<CatalogApp> Selected() => InstallService.Catalog.Where(a => !_installed.Contains(a.Id) && _boxes[a.Id].IsChecked == true).ToList();

    private void Count()
    {
        int n = Selected().Count;
        _install.Content = n > 0 ? Trf("Seçilenleri kur ({0})", n) : Tr("Seçilenleri kur");
        _install.IsEnabled = n > 0 && !_busy;
    }

    private void Log(string s)
    {
        _log.AppendText(s + Environment.NewLine);
        _log.ScrollToEnd();
    }

    private async Task InstallSelected()
    {
        var list = Selected();
        if (list.Count == 0 || _busy) return;
        if (!Sys.Confirm(Trf("{0} program kurulacak:\n\n{1}\n\nDevam edilsin mi?", list.Count, string.Join(", ", list.Select(a => a.Name))))) return;
        _busy = true;
        _cts = new CancellationTokenSource();
        _install.IsEnabled = false;
        _bar.Visibility = Visibility.Visible;
        _log.Visibility = Visibility.Visible;
        _log.Clear();
        _bar.Maximum = list.Count;
        _bar.Value = 0;
        int ok = 0;
        var failed = new List<string>();
        for (int i = 0; i < list.Count; i++)
        {
            if (_cts.IsCancellationRequested) { Log(Tr("Durduruldu.")); break; }
            var a = list[i];
            _state.Text = Trf("Kuruluyor: {0} ({1}/{2})", a.Name, i + 1, list.Count);
            _state.Foreground = B("Accent");
            Log($"» {a.Name}");
            var (good, msg) = await Task.Run(() => InstallService.Install(a, l => Dispatcher.BeginInvoke(() => { if (l.Length < 160) Log("   " + l); })));
            Log((good ? "  ✓ " : "  ✗ ") + msg);
            if (good) { ok++; _installed.Add(a.Id); var cb = _boxes[a.Id]; cb.IsEnabled = false; cb.Opacity = 0.55; }
            else failed.Add(a.Name);
            _bar.Value = i + 1;
        }
        if (ok > 0) ActionLog.Add(ActionKind.Other, Trf("{0} program kuruldu", ok), string.Join(", ", list.Where(a => _installed.Contains(a.Id)).Select(a => a.Name)));
        _state.Text = failed.Count == 0 ? Trf("✓ {0} program kuruldu.", ok) : Trf("{0} program kuruldu, {1} tanesi kurulamadı: {2}", ok, failed.Count, string.Join(", ", failed));
        _state.Foreground = B(failed.Count == 0 ? "Good" : "Warn");
        _bar.Visibility = Visibility.Collapsed;
        _busy = false;
        Count();
    }

    private void Import()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = Tr("Program paketi (programlar.json)|*.json"), Title = Tr("Paket dosyasını seç") };
        if (d.ShowDialog() != true) return;
        _state.Text = InstallService.Import(d.FileName);
        _state.Foreground = B("TextPrimary");
    }
}
