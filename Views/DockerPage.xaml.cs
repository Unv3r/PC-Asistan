using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class DockerPage : UserControl
{
    private bool _busy;

    public DockerPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_busy && ContGrid.ItemsSource == null) await LoadAsync(); };
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (DockerService.Exe == null)
            {
                Show(false, Tr("Docker kurulu değil."), false);
                return;
            }
            OffCard.Visibility = Visibility.Visible;
            OffText.Text = Tr("Docker'a bağlanılıyor…");
            StartBtn.Visibility = Visibility.Collapsed;
            if (!await Task.Run(DockerService.IsRunning))
            {
                Show(false, Tr("Docker çalışmıyor. Konteynerleri ve imajları görmek için Docker Desktop'ı başlat (açılması 30–60 saniye sürebilir)."), DockerService.DesktopInstalled);
                return;
            }
            var (cont, imgs, use) = await Task.Run(() =>
            {
                var c = DockerService.Containers();
                return (c, DockerService.Images(c), DockerService.Usage());
            });
            ContGrid.ItemsSource = cont;
            ImgGrid.ItemsSource = imgs;
            UsageList.ItemsSource = use;
            ContTitle.Text = Trf("KONTEYNERLER ({0} çalışıyor / {1})", cont.Count(c => c.Running), cont.Count);
            ImgTitle.Text = Trf("İMAJLAR ({0})", imgs.Count);
            Show(true, "", false);
        }
        catch (Exception ex) { Show(false, Tr("Hata: ") + ex.Message, false); }
        finally { _busy = false; }
    }

    private void Show(bool ok, string msg, bool canStart)
    {
        Body.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        OffCard.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        OffText.Text = msg;
        StartBtn.Visibility = canStart ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        DockerService.StartDesktop();
        OffText.Text = Tr("Docker Desktop açılıyor…");
        StartBtn.Visibility = Visibility.Collapsed;
        for (int i = 0; i < 24; i++)
        {
            await Task.Delay(5000);
            if (await Task.Run(DockerService.IsRunning)) break;
        }
        await LoadAsync();
    }

    private async Task Act(Func<string?> f, string busyText)
    {
        Status.Text = busyText;
        var err = await Task.Run(f);
        Status.Text = err == null ? Tr("✓ Tamamlandı.") : Tr("Hata: ") + err;
        await LoadAsync();
    }

    private async void CStart_Click(object sender, RoutedEventArgs e)
    {
        if (ContGrid.SelectedItem is DockerContainer c) await Act(() => DockerService.Container("start", c), Trf("{0} başlatılıyor…", c.Name));
    }

    private async void CStop_Click(object sender, RoutedEventArgs e)
    {
        if (ContGrid.SelectedItem is DockerContainer c) await Act(() => DockerService.Container("stop", c), Trf("{0} durduruluyor…", c.Name));
    }

    private async void CRemove_Click(object sender, RoutedEventArgs e)
    {
        if (ContGrid.SelectedItem is not DockerContainer c) { Sys.Info(Tr("Önce bir konteyner seç.")); return; }
        if (c.Running) { Sys.Info(Tr("Çalışan bir konteyner silinemez; önce durdur.")); return; }
        if (!Sys.Confirm(Trf("“{0}” konteyneri kalıcı olarak silinecek. İçinde (birim dışında) tuttuğu veriler de gider.\n\nDevam edilsin mi?", c.Name), Tr("Konteyneri sil"))) return;
        await Act(() => DockerService.Container("rm", c), Tr("Siliniyor…"));
    }

    private async void IRemove_Click(object sender, RoutedEventArgs e)
    {
        if (ImgGrid.SelectedItem is not DockerImage i) { Sys.Info(Tr("Önce bir imaj seç.")); return; }
        if (i.InUse) { Sys.Info(Tr("Bu imajı kullanan bir konteyner var; önce konteyneri sil.")); return; }
        if (!Sys.Confirm(Trf("“{0}” ({1}) silinecek. Gerekirse yeniden indirilebilir.\n\nDevam edilsin mi?", i.Name, i.SizeText), Tr("İmajı sil"))) return;
        await Act(() => DockerService.RemoveImage(i), Tr("Siliniyor…"));
    }

    private async void Prune_Click(object sender, RoutedEventArgs e)
    {
        bool all = PruneAll.IsChecked == true;
        var msg = Tr("Şunlar kalıcı olarak silinecek:\n• Durmuş tüm konteynerler\n• Kullanılmayan ağlar\n• ") +
                  (all ? Tr("Hiçbir konteynerin kullanmadığı TÜM imajlar (gerekince yeniden indirilir)") : Tr("Adsız (sahipsiz) imajlar")) +
                  Tr("\n• Derleme önbelleği\n\nBirimlere (veritabanı verileri) dokunulmaz. Devam edilsin mi?");
        if (!Sys.Confirm(msg, Tr("Docker temizliği"))) return;
        Status.Text = Tr("Temizleniyor… (birkaç dakika sürebilir)");
        var (err, rec) = await Task.Run(() => DockerService.Prune(all));
        Status.Text = err != null ? Tr("Hata: ") + err
            : Trf("✓ {0}. Alanın Windows'a geri dönmesi için Sanal Diskler sayfasından Docker diskini küçült.", (rec == "" ? Tr("Temizlendi") : rec + Tr(" boşaltıldı")));
        await LoadAsync();
    }
}
