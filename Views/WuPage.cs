using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Windows Update under control: status, failures explained, pause, active hours, no surprise restarts, no driver
/// updates, remove or hide a bad update.</summary>
public class WuPage : UserControl
{
    private readonly TextBlock _state = new(), _stateNote = new(), _last = new(), _lastNote = new(), _failed = new(), _failedNote = new(), _pause = new(), _pauseNote = new();
    private readonly CheckList _checks;
    private readonly ComboBox _start = new() { Width = 90, Margin = new Thickness(0, 0, 8, 0) }, _end = new() { Width = 90, Margin = new Thickness(0, 0, 8, 0) };
    private readonly CheckBox _noReboot = new(), _notify = new(), _noDrivers = new();
    private readonly TextBlock _ctlStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly DataGrid _hist, _pending;
    private readonly CheckBox _onlyFailed = new() { Margin = new Thickness(0, 0, 20, 8) };
    private readonly CheckBox _hideDefs = new() { Margin = new Thickness(0, 0, 0, 8), IsChecked = true };
    private readonly TextBlock _pendStatus = Ui.Muted();
    private readonly Button _refresh;
    private List<WuHistoryItem> _all = new();
    private bool _loading, _syncing;

    private static Brush B(string k) => Ui.Br(k);

    public WuPage()
    {
        _refresh = Ui.Btn(Tr("Yenile"), async (_, _) => await Load(), right: 0);
        var root = Ui.Page(Tr("Windows Update"),
            Tr("Güncellemeler gece habersiz yeniden mi başlatıyor, kurulamıyor mu, bir güncellemeden sonra bir şey mi bozuldu? Hata kodlarını anlaşılır hale getirir; duraklatma, etkin saatler, sürücü güncellemelerini kapatma ve sorunlu güncellemeyi kaldırma ya da gizleme tek yerde."),
            out var scroll, _refresh);

        var tiles = new UniformGrid { Columns = 4 };
        tiles.Children.Add(Ui.Tile(Tr("DURUM"), _state, _stateNote, "#3DD68C"));
        tiles.Children.Add(Ui.Tile(Tr("SON KURULAN"), _last, _lastNote));
        tiles.Children.Add(Ui.Tile(Tr("KURULAMAYAN (30 GÜN)"), _failed, _failedNote, "#FF5D6C"));
        tiles.Children.Add(Ui.Tile(Tr("DURAKLATMA"), _pause, _pauseNote, "#F5B83D"));
        foreach (Border b in tiles.Children) b.Margin = new Thickness(0, 0, 12, 12);
        root.Children.Add(tiles);

        _checks = new CheckList(() => WuService.Check(_all)) { Idle = Tr("Yükleniyor…") };
        root.Children.Add(Ui.Card(Tr("KONTROL"), _checks));

        // ---- control
        var ctl = new StackPanel();
        if (!Sys.IsAdmin)
            ctl.Children.Add(new TextBlock { Text = Tr("Bu ayarları değiştirmek için yönetici modu gerekir (sol alttaki “Yönetici olarak aç”)."), Foreground = B("Warn"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var pauseRow = Ui.Row(
            new TextBlock { Text = Tr("Güncellemeleri duraklat:"), Foreground = B("TextPrimary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Width = 190 },
            AdminBtn(Tr("1 hafta"), () => WuService.Pause(1)), AdminBtn(Tr("2 hafta"), () => WuService.Pause(2)), AdminBtn(Tr("5 hafta"), () => WuService.Pause(5)),
            AdminBtn(Tr("Devam et"), WuService.Resume));
        ctl.Children.Add(pauseRow);

        for (int h = 0; h < 24; h++) { _start.Items.Add($"{h:00}:00"); _end.Items.Add($"{h:00}:00"); }
        var hoursRow = Ui.Row(
            new TextBlock { Text = Tr("Etkin saatler:"), Foreground = B("TextPrimary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Width = 190 },
            _start, new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = B("TextSecondary") }, _end,
            AdminBtn(Tr("Kaydet"), SaveHours));
        hoursRow.Margin = new Thickness(0, 12, 0, 0);
        ctl.Children.Add(hoursRow);
        ctl.Children.Add(new TextBlock { Text = Tr("Bu saatler arasında Windows güncelleme için yeniden başlatmaz (en fazla 18 saat)."), Style = Ui.St("Muted"), Margin = new Thickness(202, 4, 0, 0), TextWrapping = TextWrapping.Wrap });

        _noReboot.Content = Tr("Ben oturumdayken kendiliğinden yeniden başlatma (Windows Pro ve üstünde kesin geçerli)");
        _notify.Content = Tr("Yeniden başlatma gerekince bildirim göster");
        _noDrivers.Content = Tr("Sürücüleri Windows Update'ten alma (ekran kartı sürücün habersiz değişmesin)");
        foreach (var (cb, act) in new (CheckBox, Func<bool, string>)[] { (_noReboot, WuService.SetNoAutoReboot), (_notify, WuService.SetRestartNotify), (_noDrivers, WuService.SetNoDrivers) })
        {
            cb.Margin = new Thickness(0, 10, 0, 0);
            cb.IsEnabled = Sys.IsAdmin;
            cb.Click += async (_, _) => { if (_syncing) return; await Do(() => act(cb.IsChecked == true)); };
            ctl.Children.Add(cb);
        }
        _ctlStatus.Foreground = B("TextSecondary");
        ctl.Children.Add(_ctlStatus);
        root.Children.Add(Ui.Card(Tr("DENETİM"), ctl));

        // ---- history
        _hist = Ui.Grid(380, (Tr("Tarih"), "DateText", 140), (Tr("Güncelleme"), "Title", -3), (Tr("Sonuç"), "ResultText", 120), (Tr("Hata kodu"), "CodeText", 105), (Tr("Anlamı"), "Meaning", -2));
        _hist.Columns[0].SortMemberPath = "Date";
        _onlyFailed.Content = Tr("Yalnızca kurulamayanlar");
        _onlyFailed.Click += (_, _) => ShowHistory();
        _hideDefs.Content = Tr("Virüs tanımı ve Store uygulama güncellemelerini gizle");
        _hideDefs.Click += (_, _) => ShowHistory();
        var histBtns = Ui.Row(
            Ui.Btn(Tr("Bu güncellemeyi kaldır…"), (_, _) => UninstallSel()),
            Ui.Btn(Tr("Windows'un güncelleme geçmişi"), (_, _) => Diags.Open("ms-settings:windowsupdate-history"), right: 0));
        root.Children.Add(Ui.Card(Tr("GÜNCELLEME GEÇMİŞİ"), new StackPanel { Children = { Ui.Row(_onlyFailed, _hideDefs), _hist } }, histBtns,
            Tr("Bir güncellemeden sonra bir şey bozulduysa (yazıcı, oyun, ses): o güncellemeyi seçip kaldırabilirsin, sonra aşağıdan gizleyip yeniden kurulmasını engelle.")));

        // ---- pending
        _pending = Ui.Grid(260, (Tr("Güncelleme"), "Title", -3), (Tr("Tür"), "KindText", 100), (Tr("Boyut"), "SizeText", 90), ("", "HiddenText", 160));
        var pendBtns = Ui.Row(
            Ui.Btn(Tr("Bekleyenleri ara"), async (_, _) => await LoadPending(false)),
            Ui.Btn(Tr("Gizlileri göster"), async (_, _) => await LoadPending(true)),
            Ui.Btn(Tr("Gizle"), async (_, _) => await HideSel(true)),
            Ui.Btn(Tr("Göster"), async (_, _) => await HideSel(false), right: 0));
        _pendStatus.Text = Tr("“Bekleyenleri ara” Windows Update'e sorar (yarım dakika–birkaç dakika sürebilir).");
        _pendStatus.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(Ui.Card(Tr("BEKLEYEN GÜNCELLEMELER"), new StackPanel { Children = { _pending, _pendStatus } }, pendBtns));

        Content = scroll;
        Loaded += async (_, _) => { if (_all.Count == 0 && !_loading) await Load(); };
    }

    private Button AdminBtn(string text, Func<string> act)
    {
        var b = Ui.Btn(text, async (_, _) => await Do(act));
        b.IsEnabled = Sys.IsAdmin;
        return b;
    }

    private string SaveHours()
    {
        int s = _start.SelectedIndex, e = _end.SelectedIndex;
        int span = (e - s + 24) % 24;
        if (span == 0 || span > 18) return Tr("✗ Etkin saatler 1 ile 18 saat arasında olmalı.");
        return WuService.SetActiveHours(s, e);
    }

    private async Task Do(Func<string> act)
    {
        var msg = await Task.Run(act);
        _ctlStatus.Text = msg;
        _ctlStatus.Foreground = B(msg.StartsWith("✓") ? "Good" : msg.StartsWith("✗") ? "Bad" : "TextSecondary");
        SyncControls();
        ShowTiles();
        await _checks.Run();
    }

    private async Task Load()
    {
        if (_loading) return;
        _loading = true;
        _refresh.IsEnabled = false;
        try
        {
            _all = await Task.Run(() => WuService.History());
            ShowTiles();
            ShowHistory();
            SyncControls();
            await _checks.Run();
        }
        finally { _loading = false; _refresh.IsEnabled = true; }
    }

    private void ShowTiles()
    {
        bool reboot = WuService.RebootPending;
        var fails = WuService.OpenFailures(_all);
        var paused = WuService.PausedUntil;
        _state.Text = reboot ? Tr("Yeniden başlat") : fails.Count > 0 ? Tr("Sorunlu") : paused != null ? Tr("Duraklatıldı") : Tr("Güncel");
        _state.Foreground = B(reboot || paused != null ? "Warn" : fails.Count > 0 ? "Bad" : "Good");
        _stateNote.Text = reboot ? Tr("güncellemeler yeniden başlatma bekliyor") : fails.Count > 0 ? Tr("kurulamayan güncelleme var") : Tr("bilinen bir sorun yok");
        var last = _all.FirstOrDefault(h => h.Result == 2 && !h.Uninstall && !h.Title.Contains("Defender", StringComparison.OrdinalIgnoreCase));
        _last.Text = last != null ? Fmt.Ago(last.Date) : "–";
        _lastNote.Text = last != null ? (last.Kb.Length > 0 ? last.Kb : last.Title.Length > 40 ? last.Title[..40] + "…" : last.Title) : Tr("kayıt yok");
        _failed.Text = fails.Count.ToString();
        _failed.Foreground = B(fails.Count > 0 ? "Bad" : "Good");
        _failedNote.Text = fails.Count > 0 ? Trf("toplam {0} deneme", fails.Sum(f => f.times)) : Tr("hepsi kuruldu");
        _pause.Text = paused is DateTime p ? p.ToString("d MMM", Loc.Culture) : Tr("Kapalı");
        _pauseNote.Text = paused != null ? Tr("tarihine kadar duraklatıldı") : Tr("güncellemeler açık");
    }

    private void SyncControls()
    {
        _syncing = true;
        var (s, e) = WuService.ActiveHours;
        _start.SelectedIndex = Math.Clamp(s, 0, 23);
        _end.SelectedIndex = Math.Clamp(e, 0, 23);
        _noReboot.IsChecked = WuService.NoAutoReboot;
        _notify.IsChecked = WuService.RestartNotify;
        _noDrivers.IsChecked = WuService.NoDrivers;
        _syncing = false;
    }

    private static readonly System.Text.RegularExpressions.Regex StoreApp = new("^[0-9A-Z]{12}-");

    private void ShowHistory()
    {
        IEnumerable<WuHistoryItem> list = _all;
        if (_onlyFailed.IsChecked == true) list = list.Where(h => h.Failed);
        if (_hideDefs.IsChecked == true) list = list.Where(h => !StoreApp.IsMatch(h.Title) && !h.Title.Contains("KB2267602") && !h.Title.Contains("Security Intelligence", StringComparison.OrdinalIgnoreCase) && !h.Title.Contains("Güvenlik Zekası", StringComparison.OrdinalIgnoreCase));
        _hist.ItemsSource = list.ToList();
    }

    private void UninstallSel()
    {
        if (_hist.SelectedItem is not WuHistoryItem h) { Sys.Info(Tr("Önce listeden bir güncelleme seç.")); return; }
        if (h.Kb.Length == 0 || h.Failed || h.Uninstall) { Sys.Info(Tr("Yalnızca kurulmuş ve KB numarası olan bir güncelleme kaldırılabilir.")); return; }
        if (h.Title.Contains("Defender", StringComparison.OrdinalIgnoreCase)) { Sys.Info(Tr("Virüs tanımı güncellemeleri kaldırılmaz; bir sonraki güncelleme yerine geçer.")); return; }
        if (!Sys.IsAdmin) { Sys.Info(Tr("Bunun için yönetici modu gerekir (sol alttaki “Yönetici olarak aç”).")); return; }
        if (!Sys.Confirm(Trf("“{0}” kaldırılsın mı?\n\nGüvenlik güncellemelerini kaldırmak bilgisayarı korumasız bırakabilir; yalnızca bu güncellemeden sonra bir şey bozulduysa kaldır. Sonra yeniden başlatma gerekebilir.", h.Title))) return;
        _ctlStatus.Text = WuService.UninstallKb(h.Kb);
    }

    private async Task LoadPending(bool hidden)
    {
        _pendStatus.Text = Tr("Windows Update'e soruluyor…");
        string? err = null;
        var list = await Task.Run(() => WuService.Pending(hidden, out err));
        _pending.ItemsSource = list;
        _pendStatus.Text = err != null ? Trf("✗ Sorulamadı: {0}", err)
            : list.Count == 0 ? (hidden ? Tr("Gizlenmiş güncelleme yok.") : Tr("✓ Bekleyen güncelleme yok."))
            : hidden ? Trf("{0} gizli güncelleme.", list.Count) : Trf("{0} güncelleme kurulmayı bekliyor. Kurulmasını istemediğini seçip “Gizle”ye bas.", list.Count);
    }

    private async Task HideSel(bool hide)
    {
        if (_pending.SelectedItem is not WuPending p) { Sys.Info(Tr("Önce listeden bir güncelleme seç.")); return; }
        if (!Sys.IsAdmin) { Sys.Info(Tr("Bunun için yönetici modu gerekir (sol alttaki “Yönetici olarak aç”).")); return; }
        if (hide && !p.Driver && p.Title.Contains("Security", StringComparison.OrdinalIgnoreCase) | p.Title.Contains("Güvenlik", StringComparison.OrdinalIgnoreCase)
            && !Sys.Confirm(Tr("Bu bir güvenlik güncellemesi. Gizlersen bilgisayar bu açığa karşı korumasız kalır. Yine de gizlensin mi?"))) return;
        var msg = await Task.Run(() => WuService.Hide(p, hide));
        _pendStatus.Text = msg;
        _pending.Items.Refresh();
    }
}
