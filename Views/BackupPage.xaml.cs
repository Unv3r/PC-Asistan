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
        TargetText.Text = t == "" ? Tr("Seçilmedi (ikinci sürücü bulunamadı)") : t;
        Last.Text = s.LastBackup is DateTime d ? (Fmt.Ago(d) == Tr("Bugün") ? Tr("Bugün ") + d.ToString("HH:mm") : Fmt.Ago(d)) : Tr("Hiç");
        LastNote.Text = s.LastBackup == null ? Tr("Henüz yedek alınmadı.") : s.LastBackupSummary;
        if (BackupService.Running) { RunBtn.Content = Tr("Durdur"); Progress.Visibility = Visibility.Visible; }
        var (cur, old, ver) = await Task.Run(BackupService.Stats);
        Size.Text = Fmt.Bytes(cur + old);
        string free = "";
        try { if (t != "") free = Trf(" · Hedefte {0} boş", Fmt.Bytes(new DriveInfo(Path.GetPathRoot(t)!).AvailableFreeSpace)); } catch { }
        SizeNote.Text = Trf("Güncel kopya {0}, eski sürümler {1} ({2} yedekleme){3}", Fmt.Bytes(cur), Fmt.Bytes(old), ver, free);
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
            Status.Text = Tr("Açıldı. İlk yedek birkaç dakika içinde arka planda başlayacak; istersen “Şimdi yedekle”ye basabilirsin.");
    }

    private void Keep_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_init || Keep.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        Save(s => s.BackupKeepDays = int.Parse(t));
    }

    private void Target_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Tr("Yedeklerin konacağı klasörü seç") };
        if (dlg.ShowDialog() != true) return;
        var sys = Path.GetPathRoot(Environment.SystemDirectory)!;
        if (dlg.FolderName.StartsWith(sys, StringComparison.OrdinalIgnoreCase) &&
            !Sys.Confirm(Tr("Seçtiğin klasör Windows'un kurulu olduğu sürücüde. Disk bozulursa yedek de gider; mümkünse başka bir sürücü ya da harici disk seç.\n\nYine de bu klasör kullanılsın mı?"), Tr("Aynı sürücü")))
            return;
        if (BackupService.Sources.Any(src => dlg.FolderName.StartsWith(src, StringComparison.OrdinalIgnoreCase)))
        { Sys.Info(Tr("Hedef, yedeklenen klasörlerden birinin içinde olamaz.")); return; }
        Save(s => s.BackupTarget = Path.Combine(dlg.FolderName, "PC Asistan Yedek"));
        Refresh();
    }

    private void OpenTarget_Click(object sender, RoutedEventArgs e)
    {
        var t = BackupService.Target;
        if (Directory.Exists(t)) Sys.OpenInExplorer(t); else Sys.Info(Tr("Henüz yedek alınmadı."));
    }

    private void AddSource_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Tr("Yedeklenecek klasörü seç"), Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        var list = BackupService.Sources.ToList();
        foreach (var f in dlg.FolderNames)
        {
            if (Path.GetPathRoot(f)?.TrimEnd('\\').Length == f.TrimEnd('\\').Length) { Sys.Info(Tr("Bütün bir sürücü yedeklenemez; içindeki klasörleri seç.")); continue; }
            if (BackupService.Target.StartsWith(f, StringComparison.OrdinalIgnoreCase)) { Sys.Info(Tr("Yedek hedefini içeren bir klasör seçilemez.")); continue; }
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
        if (BackupService.Running) { Sys.Info(Tr("Arka planda bir yedekleme sürüyor.")); return; }
        if (AppSettings.Current.BackupSources.Count == 0) Save(s => s.BackupSources = BackupService.DefaultSources());
        _cts = new CancellationTokenSource();
        RunBtn.Content = Tr("Durdur");
        Progress.Visibility = Visibility.Visible;
        var ct = _cts.Token;
        var r = await Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            return BackupService.Run(m => Dispatcher.BeginInvoke(() => Status.Text = m), ct);
        }, TaskCreationOptions.LongRunning);
        _cts = null;
        RunBtn.Content = Tr("Şimdi yedekle");
        Progress.Visibility = Visibility.Collapsed;
        Status.Text = r.Error ?? Trf("✓ Yedek tamamlandı ({0:0} sn): {1:N0} yeni, {2:N0} değişen dosya kopyalandı ({3}), {4:N0} silinen dosya eski sürümlere taşındı.", r.Took.TotalSeconds, r.Copied, r.Updated, Fmt.Bytes(r.Bytes), r.Removed)
                      + (r.Errors > 0 ? Trf(" {0} dosya kullanımda olduğu için atlandı.", r.Errors) : "");
        Refresh();
    }

    private void Query_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Search_Click(sender, e); }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var q = Query.Text; bool del = DeletedOnly.IsChecked == true;
        SearchNote.Text = Tr("Aranıyor…");
        try
        {
            var res = await Task.Run(() => BackupService.Search(q, del, CancellationToken.None));
            Results.ItemsSource = res;
            SearchNote.Text = res.Count == 0 ? Tr("Eşleşen dosya bulunamadı.") : Trf("{0} sonuç{1}. Bir sürümü seçip “Geri yükle”ye bas.", res.Count, (res.Count >= 500 ? Tr(" (ilk 500; aramayı daralt)") : ""));
        }
        catch (Exception ex) { SearchNote.Text = Tr("Hata: ") + ex.Message; }
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is BackupVersion v) Sys.OpenInExplorer(v.BackupPath);
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is not BackupVersion v) { Sys.Info(Tr("Önce listeden bir dosya sürümü seç.")); return; }
        var msg = Trf("“{0}” dosyasının bu sürümü ({1}, {2}) şuraya geri konacak:\n{3}", v.Name, v.VersionText, v.ModifiedText, v.Original);
        if (File.Exists(v.Original)) msg += Tr("\n\nOradaki mevcut dosya Geri Dönüşüm Kutusu'na gönderilecek.");
        if (!Sys.Confirm(msg + Tr("\n\nDevam edilsin mi?"), Tr("Geri yükle"))) return;
        var err = BackupService.Restore(v);
        if (err != null) Sys.Info(Tr("Geri yüklenemedi: ") + err);
        else { SearchNote.Text = Trf("✓ {0} geri yüklendi.", v.Name); Sys.OpenInExplorer(v.Original); }
    }
}
