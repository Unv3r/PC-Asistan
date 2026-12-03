using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class BackupPage : UserControl
{
    private bool _init;
    private CancellationTokenSource? _cts;

    public BackupPage()
    {
        InitializeComponent();
        var s = AppSettings.Current;
        Enabled.IsChecked = s.BackupEnabled;
        foreach (ComboBoxItem i in Keep.Items) if ((string)i.Tag == s.BackupKeepDays.ToString()) i.IsSelected = true;
        if (Keep.SelectedIndex < 0) Keep.SelectedIndex = 1;
        _init = true;
        Refresh();
        Loaded += (_, _) => Refresh();
    }

    private async void Refresh()
    {
        var s = AppSettings.Current;
        Sources.ItemsSource = BackupService.Sources.ToList();
        var t = BackupService.Target;
        TargetText.Text = t == "" ? "Seçilmedi (ikinci sürücü bulunamadı)" : t;
        Last.Text = s.LastBackup is DateTime d ? (Fmt.Ago(d) == "Bugün" ? "Bugün " + d.ToString("HH:mm") : Fmt.Ago(d)) : "Hiç";
        LastNote.Text = s.LastBackup == null ? "Henüz yedek alınmadı." : s.LastBackupSummary;
        if (BackupService.Running) { RunBtn.Content = "Durdur"; Progress.Visibility = Visibility.Visible; }
        var (cur, old, ver) = await Task.Run(BackupService.Stats);
        Size.Text = Fmt.Bytes(cur + old);
        string free = "";
        try { if (t != "") free = $" · Hedefte {Fmt.Bytes(new DriveInfo(Path.GetPathRoot(t)!).AvailableFreeSpace)} boş"; } catch { }
        SizeNote.Text = $"Güncel kopya {Fmt.Bytes(cur)}, eski sürümler {Fmt.Bytes(old)} ({ver} yedekleme){free}";
    }

    private void Save(Action<AppSettings> f) { var s = AppSettings.Current; f(s); s.Save(); }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        Save(s =>
        {
            s.BackupEnabled = Enabled.IsChecked == true;
            if (s.BackupSources.Count == 0) s.BackupSources = BackupService.DefaultSources();
        });
        if (Enabled.IsChecked == true && AppSettings.Current.LastBackup == null)
            Status.Text = "Açıldı. İlk yedek birkaç dakika içinde arka planda başlayacak; istersen “Şimdi yedekle”ye basabilirsin.";
    }

    private void Keep_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_init || Keep.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        Save(s => s.BackupKeepDays = int.Parse(t));
    }

    private void Target_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Yedeklerin konacağı klasörü seç" };
        if (dlg.ShowDialog() != true) return;
        var sys = Path.GetPathRoot(Environment.SystemDirectory)!;
        if (dlg.FolderName.StartsWith(sys, StringComparison.OrdinalIgnoreCase) &&
            !Sys.Confirm("Seçtiğin klasör Windows'un kurulu olduğu sürücüde. Disk bozulursa yedek de gider; mümkünse başka bir sürücü ya da harici disk seç.\n\nYine de bu klasör kullanılsın mı?", "Aynı sürücü"))
            return;
        if (BackupService.Sources.Any(src => dlg.FolderName.StartsWith(src, StringComparison.OrdinalIgnoreCase)))
        { Sys.Info("Hedef, yedeklenen klasörlerden birinin içinde olamaz."); return; }
        Save(s => s.BackupTarget = Path.Combine(dlg.FolderName, "PC Asistan Yedek"));
        Refresh();
    }

    private void OpenTarget_Click(object sender, RoutedEventArgs e)
    {
        var t = BackupService.Target;
        if (Directory.Exists(t)) Sys.OpenInExplorer(t); else Sys.Info("Henüz yedek alınmadı.");
    }

    private void AddSource_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Yedeklenecek klasörü seç", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        var list = BackupService.Sources.ToList();
        foreach (var f in dlg.FolderNames)
        {
            if (Path.GetPathRoot(f)?.TrimEnd('\\').Length == f.TrimEnd('\\').Length) { Sys.Info("Bütün bir sürücü yedeklenemez; içindeki klasörleri seç."); continue; }
            if (BackupService.Target.StartsWith(f, StringComparison.OrdinalIgnoreCase)) { Sys.Info("Yedek hedefini içeren bir klasör seçilemez."); continue; }
            if (!list.Contains(f, StringComparer.OrdinalIgnoreCase)) list.Add(f);
        }
        Save(s => s.BackupSources = list);
        Refresh();
    }

    private void RemoveSource_Click(object sender, RoutedEventArgs e)
    {
        if (Sources.SelectedItem is not string src) return;
        var list = BackupService.Sources.Where(x => !x.Equals(src, StringComparison.OrdinalIgnoreCase)).ToList();
        Save(s => s.BackupSources = list);
        Refresh();
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; }
        if (BackupService.Running) { Sys.Info("Arka planda bir yedekleme sürüyor."); return; }
        if (AppSettings.Current.BackupSources.Count == 0) Save(s => s.BackupSources = BackupService.DefaultSources());
        _cts = new CancellationTokenSource();
        RunBtn.Content = "Durdur";
        Progress.Visibility = Visibility.Visible;
        var ct = _cts.Token;
        var r = await Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            return BackupService.Run(m => Dispatcher.BeginInvoke(() => Status.Text = m), ct);
        }, TaskCreationOptions.LongRunning);
        _cts = null;
        RunBtn.Content = "Şimdi yedekle";
        Progress.Visibility = Visibility.Collapsed;
        Status.Text = r.Error ?? $"✓ Yedek tamamlandı ({r.Took.TotalSeconds:0} sn): {r.Copied:N0} yeni, {r.Updated:N0} değişen dosya kopyalandı ({Fmt.Bytes(r.Bytes)}), {r.Removed:N0} silinen dosya eski sürümlere taşındı."
                      + (r.Errors > 0 ? $" {r.Errors} dosya kullanımda olduğu için atlandı." : "");
        Refresh();
    }

    private void Query_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Search_Click(sender, e); }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var q = Query.Text; bool del = DeletedOnly.IsChecked == true;
        SearchNote.Text = "Aranıyor…";
        try
        {
            var res = await Task.Run(() => BackupService.Search(q, del, CancellationToken.None));
            Results.ItemsSource = res;
            SearchNote.Text = res.Count == 0 ? "Eşleşen dosya bulunamadı." : $"{res.Count} sonuç{(res.Count >= 500 ? " (ilk 500; aramayı daralt)" : "")}. Bir sürümü seçip “Geri yükle”ye bas.";
        }
        catch (Exception ex) { SearchNote.Text = "Hata: " + ex.Message; }
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is BackupVersion v) Sys.OpenInExplorer(v.BackupPath);
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is not BackupVersion v) { Sys.Info("Önce listeden bir dosya sürümü seç."); return; }
        var msg = $"“{v.Name}” dosyasının bu sürümü ({v.VersionText}, {v.ModifiedText}) şuraya geri konacak:\n{v.Original}";
        if (File.Exists(v.Original)) msg += "\n\nOradaki mevcut dosya Geri Dönüşüm Kutusu'na gönderilecek.";
        if (!Sys.Confirm(msg + "\n\nDevam edilsin mi?", "Geri yükle")) return;
        var err = BackupService.Restore(v);
        if (err != null) Sys.Info("Geri yüklenemedi: " + err);
        else { SearchNote.Text = $"✓ {v.Name} geri yüklendi."; Sys.OpenInExplorer(v.Original); }
    }
}
