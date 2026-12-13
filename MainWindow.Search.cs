using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCAsistan.Core;
using PCAsistan.Views;

namespace PCAsistan;

/// <summary>Search box above the sidebar: finds pages (by name and common words) and individual Tweaks.</summary>
public partial class MainWindow
{
    public record SearchItem(string Title, string Where, string Icon, string Keywords, Action Go);

    private List<SearchItem>? _searchIndex;

    /// <summary>Extra words people might type for a page, beyond its name.</summary>
    private static readonly Dictionary<string, string> PageKeywords = new()
    {
        ["home"] = "genel bakış özet ana sayfa overview",
        ["clean"] = "temizlik geçici dosya önbellek cache çöp temp geri dönüşüm kutusu junk",
        ["old"] = "eski büyük dosya kullanılmayan unused",
        ["dupes"] = "kopya aynı dosya çift duplicate",
        ["photos"] = "fotoğraf resim benzer photo",
        ["downloads"] = "indirilenler indirme kurulum dosyası setup",
        ["ai"] = "yapay zeka model ollama llm hugging face lm studio",
        ["drivers"] = "sürücü deposu eski sürücü paketi driver pnputil",
        ["storage"] = "disk alan analiz depolama dolu ne yer kaplıyor storage",
        ["growth"] = "klasör büyümesi büyüyen yazılan",
        ["hidden"] = "gizli alan geri yükleme noktası winsxs hiberfil pagefile installer arama dizini",
        ["profiles"] = "eski kullanıcı profili hesap silinmiş",
        ["relocate"] = "başka sürücüye taşı klasör taşıma bağlantı symlink",
        ["vhd"] = "wsl docker vhdx sanal disk küçült",
        ["backup"] = "yedek yedekleme backup",
        ["startup"] = "başlangıç açılışta başlayan otomatik programlar startup",
        ["services"] = "hizmet servis zamanlanmış görev service task",
        ["boot"] = "açılış süresi yavaş açılış boot",
        ["procs"] = "çalışan işlem görev yöneticisi task manager cpu ram işlemci bellek",
        ["apps"] = "program uygulama kaldır sil uninstall",
        ["updates"] = "güncelleme güncelle winget update yeni bilgisayar paketi",
        ["games"] = "oyun steam epic gog game",
        ["defaults"] = "varsayılan uygulama pdf tarayıcı ile aç default",
        ["notifications"] = "bildirim sustur notification",
        ["installs"] = "kurulum izleyici kurulumu kaydet install",
        ["screentime"] = "ekran süresi odak modu mola hatırlatıcı göz",
        ["sensors"] = "sıcaklık fan donanım cpu gpu ekran kartı temperature",
        ["battery"] = "pil şarj sınırı batarya sağlığı battery",
        ["sleep"] = "uyku uykuda pil tüketimi hazırda bekletme",
        ["energy"] = "güç uyku uyandırma enerji pil tüketen power",
        ["security"] = "güvenlik defender antivirüs sürücü bitlocker security",
        ["privacy"] = "izin kamera mikrofon konum ekran görüntüsü gizlilik privacy",
        ["extensions"] = "eklenti uzantı tarayıcı chrome edge firefox extension",
        ["internet"] = "internet wifi wi-fi kablosuz dns hız testi ping gecikme ip adresi bant 2,4 5 ghz",
        ["net"] = "ağ kullanımı bağlantı trafik indirme yükleme network",
        ["wifi"] = "wi-fi wifi sinyal ölçer kanal haritası oda ısı haritası analiz dbm",
        ["netfix"] = "sorun giderici onar internet yok yavaş kopuyor dns önbelleği temizle flushdns ip yenile winsock sıfırla proxy bufferbloat",
        ["hwhealth"] = "donanım sağlığı disk ömrü smart ssd sağlık aşınma pil sağlığı aygıt sorunu sürücü hatası sarı ünlem bellek testi ram testi mavi ekran whea",
        ["space"] = "disk alanı doldu dolu yer aç boş alan ne zaman dolar tahmin temizle c sürücüsü yer kalmadı",
        ["winrepair"] = "windows onarımı sfc scannow dism restorehealth chkdsk disk denetle windows update sıfırla güncelleme takıldı simge önbelleği arama dizini yazıcı kuyruğu saat eşitle store sıfırla",
        ["slow"] = "neden yavaş kasıyor donuyor ağır yavaşladı hızlandır işlemci bellek ram disk %100 ısınma sorun bulucu gezgini yeniden başlat",
        ["perfhist"] = "performans geçmişi kasma ne zaman zorlandı işlemci bellek sıcaklık grafiği yük",
        ["nethist"] = "bağlantı geçmişi kopma kesinti operatör rapor şikayet hız testi geçmişi",
        ["lan"] = "ağdaki cihazlar wifimi kim kullanıyor bağlı cihazlar modem yeni cihaz uyandır wake on lan",
        ["problems"] = "sorun geçmişi çökme donma mavi ekran hata crash",
        ["broken"] = "kırık kısayol görev güvenlik duvarı birlikte aç",
        ["regleft"] = "kayıt defteri registry kalıntı regedit",
        ["tweaks"] = "ince ayar regedit ayar tweak",
        ["ctxmenu"] = "sağ tık menüsü bağlam menüsü context",
        ["fonts"] = "yazı tipi font",
        ["dev"] = "geliştirici node_modules gradle npm pip nuget build",
        ["ports"] = "port dinleyen kullanımda",
        ["docker"] = "docker container konteyner image",
        ["env"] = "path ortam değişkeni environment",
        ["weekly"] = "haftalık sağlık raporu puan skor karne bu hafta geçen hafta karşılaştırma öneri durum özeti",
        ["impact"] = "program etkisi en çok yer kaplayan yük bindiren kullanılmayan programlar başlangıçta açılan kaldır çöken",
        ["appdata"] = "appdata app data local roaming locallow gizli klasör önbellek cache kalıntı sahipsiz klasör yer kaplıyor",
        ["display"] = "ekran monitör 144 hz 165 hz 60 hz yenileme hızı çözünürlük bulanık yazı ölçek ikinci ekran görünmüyor algılamıyor hdmi displayport titreme kararıyor siyah ekran hdr ekran kartı sürücüsü ölü piksel cleartype display monitor refresh rate resolution blurry scaling second monitor not detected flicker black screen graphics driver dead pixel",
        ["audio"] = "ses gelmiyor ses yok hoparlör kulaklık mikrofon çalışmıyor duymuyor kamera açılmıyor webcam zoom teams discord toplantı sessiz sound microphone camera",
        ["printers"] = "yazıcı yazdırmıyor çevrimdışı kuyruk takıldı belge bekliyor varsayılan yazıcı printer offline print queue",
        ["btusb"] = "bluetooth kulaklık eşleşmiyor bağlanmıyor kopuyor fare klavye usb tanınmadı aygıt tanınmıyor kod 43 usb device not recognized",
        ["locked"] = "dosya silinemiyor kullanımda başka programda açık kilitli klasör silinemiyor usb çıkarılamıyor güvenle kaldır file in use locked eject",
        ["wuctl"] = "windows update güncelleme duraklat ertele yeniden başlatma gece etkin saatler sürücü güncellemesi kaldır gizle hata kodu 0x80070002 0x800f0922 pause updates",
        ["recover"] = "dosya kurtarma silinen dosyayı geri getir yanlışlıkla sildim geri dönüşüm kutusu winfr undelete recover deleted files",
        ["install"] = "program kur toplu kurulum yeni bilgisayar format sonrası chrome whatsapp vlc steam winget install apps",
        ["auto"] = "otomasyon uyarı bildirim kendiliğinden ayarlar dil tepsi otomatik temizlik settings language",
        ["report"] = "rapor oluştur report",
        ["history"] = "işlem geçmişi geri al undo history",
    };

    /// <summary>Extra words for individual tweaks.</summary>
    private static readonly Dictionary<string, string> TweakKeywords = new()
    {
        ["faststartup"] = "tam kapatma tam kapanma kapat hızlı başlatma fast startup shutdown",
    };

    private static readonly string[] OtherPages = { "home", "weekly", "auto", "report", "history" };

    private List<SearchItem> SearchIndex()
    {
        if (_searchIndex != null) return _searchIndex;
        var list = new List<SearchItem>();
        foreach (var (_, label, icon, pages) in Groups)
            foreach (var (page, pageLabel) in pages)
            {
                var p = page;
                list.Add(new(Tr(pageLabel), Tr(label), icon, PageKeywords.GetValueOrDefault(p, "") + " " + pageLabel, () => Open(p)));
            }
        foreach (var p in OtherPages)
        {
            var nav = FindNav(p);
            if (nav == null) continue;
            var key = p;
            list.Add(new(nav.Content as string ?? p, Tr("Sayfa"), nav.Tag as string ?? "", PageKeywords.GetValueOrDefault(p, ""), () => Open(key)));
        }
        list.Add(new(Tr("Tek tıkla bakım"), Tr("Genel Bakış"), "", "bakım yap optimizasyon hızlandır temizle maintenance",
            () => { Open("home"); MaintenanceWindow.Show(this); }));
        foreach (var t in TweakService.All().Where(t => t.Supported))
        {
            var id = t.Id;
            list.Add(new(t.Title, Tr("İnce Ayarlar") + " · " + t.Group, "", TweakKeywords.GetValueOrDefault(id, "") + " " + t.Description,
                () => { Open("tweaks"); (GetPage("tweaks") as TweaksPage)?.Highlight(id); }));
        }
        return _searchIndex = list;
    }

    private RadioButton? FindNav(string key)
    {
        RadioButton? Walk(DependencyObject d)
        {
            if (d is RadioButton r && r.CommandParameter as string == key) return r;
            foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
                if (Walk(c) is { } found) return found;
            return null;
        }
        return Walk(this);
    }

    private static string Norm(string s)
    {
        var lower = s.ToLower(new CultureInfo("tr-TR"));
        var sb = new System.Text.StringBuilder(lower.Length);
        foreach (var c in lower)
            sb.Append(c switch { 'ı' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u', _ => c });
        return sb.ToString();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        var q = Norm(SearchBox.Text.Trim());
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (q.Length == 0) { SearchPopup.IsOpen = false; return; }
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var results = SearchIndex()
            .Select(i =>
            {
                var title = Norm(i.Title);
                var all = title + " " + Norm(i.Where) + " " + Norm(i.Keywords);
                if (!words.All(all.Contains)) return (i, score: -1);
                int score = title.StartsWith(q) ? 4 : title.Contains(q) ? 3 : words.All(title.Contains) ? 2 : 0;
                if (!i.Where.StartsWith(Tr("İnce Ayarlar"))) score += 1;   // pages before single tweaks
                return (i, score);
            })
            .Where(x => x.score >= 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.i.Title.Length)
            .Take(12).Select(x => x.i).ToList();
        SearchResults.ItemsSource = results;
        SearchResults.SelectedIndex = results.Count > 0 ? 0 : -1;
        SearchEmpty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchPopup.IsOpen = true;
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        int n = SearchResults.Items.Count;
        switch (e.Key)
        {
            case Key.Down when n > 0:
                SearchResults.SelectedIndex = (SearchResults.SelectedIndex + 1) % n;
                SearchResults.ScrollIntoView(SearchResults.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when n > 0:
                SearchResults.SelectedIndex = (SearchResults.SelectedIndex - 1 + n) % n;
                SearchResults.ScrollIntoView(SearchResults.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter when SearchPopup.IsOpen && SearchResults.SelectedItem is SearchItem item:
                RunSearch(item);
                e.Handled = true;
                break;
            case Key.Escape:
                SearchBox.Clear();
                SearchPopup.IsOpen = false;
                Keyboard.ClearFocus();
                e.Handled = true;
                break;
        }
    }

    private void Search_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Clicking a result doesn't take focus (the list isn't focusable), so this only closes on real focus changes
        SearchPopup.IsOpen = false;
    }

    private void SearchResults_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(SearchResults, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: SearchItem item })
        {
            RunSearch(item);
            e.Handled = true;
        }
    }

    private void RunSearch(SearchItem item)
    {
        SearchPopup.IsOpen = false;
        SearchBox.Clear();
        Keyboard.ClearFocus();
        item.Go();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        SearchPopup.IsOpen = false;
        base.OnDeactivated(e);
    }
}
