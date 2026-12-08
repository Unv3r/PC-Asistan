using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>"The action can't be completed because the file is open in another program": finds that program, closes it,
/// deletes the file now or at the next restart; and safely ejects a USB drive that "is in use".</summary>
public class LockedPage : UserControl
{
    private readonly TextBox _path = new() { MinWidth = 380, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly DataGrid _grid;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _find;
    private readonly ComboBox _drives = new() { MinWidth = 280, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _usbStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _ejectBtn;
    private string _target = "";
    private bool _busy;

    private static Brush B(string k) => Ui.Br(k);

    public LockedPage()
    {
        var root = Ui.Page(Tr("Kilitli Dosyalar"),
            Tr("“Dosya başka bir programda açık olduğundan işlem tamamlanamıyor” ya da “USB bellek kullanımda” mı diyor? Hangi programın tuttuğunu bulur; onu kapatır, sonra dosyayı siler ya da USB'yi güvenle çıkarır."),
            out var scroll);

        _find = Ui.Btn(Tr("Kimin kullandığını bul"), async (_, _) => await Find(_path.Text.Trim('"', ' ')), accent: true, right: 0);
        var pick = Ui.Row(_path,
            Ui.Btn(Tr("Dosya seç…"), (_, _) => { var d = new Microsoft.Win32.OpenFileDialog(); if (d.ShowDialog() == true) { _path.Text = d.FileName; _ = Find(d.FileName); } }),
            Ui.Btn(Tr("Klasör seç…"), (_, _) => { var d = new Microsoft.Win32.OpenFolderDialog(); if (d.ShowDialog() == true) { _path.Text = d.FolderName; _ = Find(d.FolderName); } }),
            _find);
        var drop = Ui.Muted(Tr("Dosyayı ya da klasörü bu sayfaya sürükleyip bırakabilirsin."));
        drop.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(Ui.Card(Tr("DOSYA YA DA KLASÖR"), new StackPanel { Children = { pick, drop } }));

        _grid = Ui.Grid(300, (Tr("Program"), "Name", -2), (Tr("Tür"), "TypeText", 140), (Tr("PID"), "Pid", 70), (Tr("Tuttuğu dosya"), "FilesText", -2));
        var btns = Ui.Row(
            Ui.Btn(Tr("Programı kapat"), async (_, _) => await CloseSel(false)),
            Ui.Btn(Tr("Zorla kapat"), async (_, _) => await CloseSel(true)),
            Ui.Btn(Tr("Hepsini kapat ve sil"), async (_, _) => await CloseAllAndDelete(), accent: true, right: 0));
        _status.Foreground = B("TextSecondary");
        _status.Text = Tr("Bir dosya ya da klasör seç.");
        var del = Ui.Row(
            Ui.Btn(Tr("Şimdi sil (Geri Dönüşüm Kutusu)"), async (_, _) => await DeleteNow()),
            Ui.Btn(Tr("Yeniden başlatınca sil"), (_, _) => DeleteLater(), right: 0));
        del.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(Ui.Card(Tr("KULLANAN PROGRAMLAR"), new StackPanel { Children = { _grid, _status, del } }, btns,
            Tr("“Programı kapat” programa kapan der: kaydedilmemiş bir şey varsa sorar. “Zorla kapat” sormadan kapatır, kaydedilmemiş iş kaybolur. Dosya Gezgini tutuyorsa yalnızca Gezgin yeniden başlatılır.")));

        _ejectBtn = Ui.Btn(Tr("Güvenle çıkar"), async (_, _) => await Eject(), accent: true, right: 0);
        var usb = Ui.Row(_drives,
            Ui.Btn(Tr("Kimin kullandığını bul"), async (_, _) => { if (Drive() is string d) { _path.Text = d + "\\"; await Find(d + "\\"); } }),
            Ui.Btn(Tr("Yenile"), (_, _) => LoadDrives()),
            _ejectBtn);
        _usbStatus.Foreground = B("TextSecondary");
        root.Children.Add(Ui.Card(Tr("USB BELLEĞİ GÜVENLE ÇIKAR"), new StackPanel { Children = { usb, _usbStatus } }, null,
            Tr("Windows “bu aygıt kullanımda” diyorsa: önce kimin kullandığını bul, o programı kapat, sonra çıkar. Kullanımdayken çekmek dosyaları bozabilir.")));

        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
        Drop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f) { _path.Text = f[0]; await Find(f[0]); }
        };
        _path.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await Find(_path.Text.Trim('"', ' ')); };
        Content = scroll;
        Loaded += (_, _) => LoadDrives();
    }

    private void LoadDrives()
    {
        var sel = Drive();
        _drives.Items.Clear();
        foreach (var d in LockService.Removable()) _drives.Items.Add(new ComboBoxItem { Content = d.Text, Tag = d.Letter });
        _drives.SelectedIndex = _drives.Items.Count == 0 ? -1 : Math.Max(0, _drives.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string)i.Tag == sel));
        _ejectBtn.IsEnabled = _drives.Items.Count > 0;
        if (_drives.Items.Count == 0) { _usbStatus.Text = Tr("Takılı USB bellek ya da harici disk yok."); _usbStatus.Foreground = B("TextSecondary"); }
        else if (_usbStatus.Text.Length == 0 || _usbStatus.Text == Tr("Takılı USB bellek ya da harici disk yok.")) _usbStatus.Text = "";
    }

    private string? Drive() => (_drives.SelectedItem as ComboBoxItem)?.Tag as string;

    private void Say(TextBlock t, string msg)
    {
        t.Text = msg;
        t.Foreground = B(msg.StartsWith("✓") ? "Good" : msg.StartsWith("✗") ? "Bad" : "TextPrimary");
    }

    private async Task Find(string path)
    {
        if (_busy || path.Length == 0) return;
        if (!File.Exists(path) && !Directory.Exists(path)) { Say(_status, Tr("✗ Böyle bir dosya ya da klasör yok.")); return; }
        _busy = true;
        _find.IsEnabled = false;
        _target = path;
        _status.Foreground = B("Accent");
        _status.Text = Tr("Aranıyor…");
        try
        {
            var list = await Task.Run(() => LockService.Find(path, s => Dispatcher.BeginInvoke(() => _status.Text = s)));
            _grid.ItemsSource = list;
            if (list.Count == 0)
                Say(_status, Directory.Exists(path)
                    ? Tr("✓ Bu klasördeki dosyaları açık tutan bir program yok. Hâlâ silinemiyorsa bir komut penceresi ya da program bu klasörün içinde “bulunuyor” olabilir (komut penceresini kapat ya da başka klasöre geç); ya da izin sorunu vardır.")
                    : Tr("✓ Bu dosyayı şu an hiçbir program açık tutmuyor. Silinemiyorsa salt okunur olabilir ya da izin gerekiyor olabilir; “Şimdi sil”i dene."));
            else
            {
                Say(_status, Trf("{0} program kullanıyor: {1}", list.Count, string.Join(", ", list.Select(l => l.Name).Distinct().Take(5))));
                _grid.SelectedIndex = 0;
            }
        }
        finally { _busy = false; _find.IsEnabled = true; }
    }

    private async Task CloseSel(bool force)
    {
        if (_grid.SelectedItem is not LockingProcess l) { Sys.Info(Tr("Önce listeden bir program seç.")); return; }
        if (force && !l.IsExplorer && !Sys.Confirm(Trf("“{0}” zorla kapatılsın mı? Kaydedilmemiş iş kaybolur.", l.Name))) return;
        var msg = await Task.Run(() => force || l.IsExplorer || l.Service.Length > 0 ? LockService.Kill(l)
            : LockService.Close(l) ? Trf("✓ “{0}” kapandı.", l.Name) : Trf("“{0}” kapanmadı: açık bir pencerede kaydetmek isteyip istemediğini soruyor olabilir. Gerekirse “Zorla kapat”.", l.Name));
        await Find(_target);
        Say(_status, msg + (_grid.Items.Count == 0 ? " " + Tr("Artık kimse kullanmıyor.") : ""));
    }

    private async Task CloseAllAndDelete()
    {
        if (_target.Length == 0) return;
        var list = (_grid.ItemsSource as List<LockingProcess>) ?? new();
        var names = string.Join(", ", list.Select(l => l.Name).Distinct());
        if (!Sys.Confirm((list.Count > 0 ? Trf("Şu programlar kapatılacak: {0}. Kaydedilmemiş iş kaybolabilir.\n\n", names) : "") + Trf("Ardından “{0}” Geri Dönüşüm Kutusu'na taşınacak. Devam edilsin mi?", Path.GetFileName(_target.TrimEnd('\\')))))
            return;
        foreach (var l in list.Where(l => !l.Critical))
            await Task.Run(() => { if (l.IsExplorer || l.Service.Length > 0 || !LockService.Close(l, 4000)) LockService.Kill(l); });
        await Task.Delay(500);
        await DeleteNow(confirm: false);
    }

    private async Task DeleteNow(bool confirm = true)
    {
        if (_target.Length == 0 || (!File.Exists(_target) && !Directory.Exists(_target))) { Say(_status, Tr("Önce bir dosya ya da klasör seç.")); return; }
        if (Path.GetPathRoot(_target)?.TrimEnd('\\').Equals(_target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true) { Say(_status, Tr("✗ Bütün bir sürücü silinemez.")); return; }
        if (Protected(_target)) { Say(_status, Tr("✗ Bu bir Windows ya da sistem klasörü; silinmesi bilgisayarı bozar.")); return; }
        if (confirm && !Sys.Confirm(Trf("“{0}” Geri Dönüşüm Kutusu'na taşınsın mı?", _target))) return;
        bool ok = await Task.Run(() => RecycleBin.Send(new[] { _target }) && !File.Exists(_target) && !Directory.Exists(_target));
        if (ok)
        {
            ActionLog.Recycled(new[] { _target }, 0, Tr("Kilitli Dosyalar"));
            Say(_status, Tr("✓ Geri Dönüşüm Kutusu'na taşındı."));
            _grid.ItemsSource = null;
        }
        else
        {
            await Find(_target);
            Say(_status, Tr("✗ Taşınamadı: hâlâ kullanan bir program var ya da izin gerekiyor. “Yeniden başlatınca sil” her durumda çalışır (yönetici modu)."));
        }
    }

    private static bool Protected(string path)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\');
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (p.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase) || p.Equals(win, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var sf in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.UserProfile,
                     Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                     Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.Desktop })
            if (Environment.GetFolderPath(sf).TrimEnd('\\').Equals(p, StringComparison.OrdinalIgnoreCase)) return true;
        return p.Equals(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), StringComparison.OrdinalIgnoreCase);
    }

    private void DeleteLater()
    {
        if (_target.Length == 0) { Say(_status, Tr("Önce bir dosya ya da klasör seç.")); return; }
        if (Path.GetPathRoot(_target)?.TrimEnd('\\').Equals(_target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true || Protected(_target)) { Say(_status, Tr("✗ Bu bir Windows ya da sistem klasörü; silinmesi bilgisayarı bozar.")); return; }
        if (!Sys.IsAdmin) { Sys.Info(Tr("Bunun için yönetici modu gerekir (sol alttaki “Yönetici olarak aç”).")); return; }
        if (!Sys.Confirm(Trf("“{0}” bilgisayar bir sonraki açılışında kalıcı olarak silinsin mi? Geri Dönüşüm Kutusu'na gitmez, geri alınamaz.", _target))) return;
        Say(_status, LockService.DeleteOnRestart(_target));
    }

    private async Task Eject()
    {
        if (Drive() is not string d) return;
        try { LockService.Eject(d); } catch (Exception ex) { Say(_usbStatus, "✗ " + ex.Message); return; }
        _usbStatus.Text = Tr("Çıkarılıyor…");
        await Task.Delay(2500);
        bool gone = !Directory.Exists(d + "\\");
        if (gone) { Say(_usbStatus, Trf("✓ {0} güvenle çıkarılabilir.", d)); LoadDrives(); return; }
        var users = await Task.Run(() => LockService.Find(d + "\\", null));
        if (users.Count > 0)
        {
            _path.Text = d + "\\";
            _target = d + "\\";
            _grid.ItemsSource = users;
            Say(_usbStatus, Trf("✗ Çıkarılamadı. Kullanan: {0}. Yukarıdaki listeden kapatıp yeniden dene.", string.Join(", ", users.Select(u => u.Name).Distinct())));
        }
        else Say(_usbStatus, Tr("✗ Çıkarılamadı. Açık bir komut penceresi ya da program o sürücünün içinde olabilir: kapatıp yeniden dene."));
    }
}
