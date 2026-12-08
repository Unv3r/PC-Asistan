using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Bluetooth and USB troubleshooter: headphones that won't pair or keep dropping, "USB device not recognized".</summary>
public class BtUsbPage : UserControl
{
    private readonly CheckList _bt, _usb;
    private readonly DataGrid _paired, _devices;
    private readonly TextBlock _btStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    private static Brush B(string k) => Ui.Br(k);

    public BtUsbPage()
    {
        var all = Ui.Btn(Tr("Hepsini kontrol et"), async (_, _) => await CheckAll(), accent: true, right: 0);
        var root = Ui.Page(Tr("Bluetooth ve USB"),
            Tr("Kulaklık eşleşmiyor ya da ara ara kopuyor, fare donuyor, “USB aygıtı tanınmadı” mı diyor? Adaptörü, hizmeti, güç tasarrufunu ve sorunlu aygıtları kontrol eder; tek tıkla düzeltir."),
            out var scroll, all);

        _bt = new CheckList(BtUsbService.CheckBluetooth) { Idle = Tr("“Hepsini kontrol et”e bas.") };
        root.Children.Add(Ui.Card(Tr("BLUETOOTH"), _bt, Ui.Btn(Tr("Bluetooth ayarları"), (_, _) => Diags.Open("ms-settings:bluetooth"), right: 0)));

        _paired = Ui.Grid(260, (Tr("Cihaz"), "Name", -3), (Tr("Durum"), "StateText", 170), (Tr("Son kullanım"), "LastText", 140));
        var pairBtns = Ui.Row(
            Ui.Btn(Tr("Eşleşmeyi kaldır"), async (_, _) => await Unpair()),
            Ui.Btn(Tr("Cihaz ekle"), (_, _) => Diags.Open("ms-settings:bluetooth"), accent: true, right: 0));
        _btStatus.Foreground = B("TextSecondary");
        root.Children.Add(Ui.Card(Tr("EŞLEŞMİŞ CİHAZLAR"), new StackPanel { Children = { _paired, _btStatus } }, pairBtns,
            Tr("Bağlanıyor ama ses gelmiyor, bağlanmıyor ya da sürekli kopuyorsa: eşleşmeyi kaldır, cihazı eşleştirme moduna al ve yeniden ekle. Çoğu sorunu bu çözer.")));

        _usb = new CheckList(BtUsbService.CheckUsb) { Idle = Tr("“Hepsini kontrol et”e bas.") };
        root.Children.Add(Ui.Card(Tr("USB"), _usb, Ui.Btn(Tr("Aygıt Yöneticisi"), (_, _) => HwHealthService.OpenDeviceManager(), right: 0)));

        _devices = Ui.Grid(300, (Tr("Aygıt"), "NameText", -3), (Tr("Tür"), "ClassText", 170), (Tr("Durum"), "CodeText", -2));
        root.Children.Add(Ui.Card(Tr("TAKILI USB AYGITLARI"), _devices, null, Tr("Taktığın aygıt bu listede hiç yoksa Windows onu görmüyor demektir: başka bir giriş, başka bir kablo dene; çoğaltıcı (hub) kullanıyorsan doğrudan bilgisayara tak.")));

        Content = scroll;
        Loaded += async (_, _) => { if (_paired.ItemsSource == null) await CheckAll(); };
    }

    private async Task CheckAll()
    {
        await Task.WhenAll(_bt.Run(), _usb.Run());
        var (paired, usb) = await Task.Run(() => (BtUsbService.Paired(), BtUsbService.UsbDevices()));
        _paired.ItemsSource = paired;
        _devices.ItemsSource = usb;
        if (paired.Count == 0) { _btStatus.Text = Tr("Eşleşmiş Bluetooth cihazı yok."); _btStatus.Foreground = B("TextSecondary"); }
    }

    private async Task Unpair()
    {
        if (_paired.SelectedItem is not BtDevice d) { Sys.Info(Tr("Önce listeden bir cihaz seç.")); return; }
        if (!Sys.Confirm(Trf("“{0}” unutulsun mu? Sonra yeniden eşleştirmen gerekir.", d.Name))) return;
        var msg = await Task.Run(() => BtUsbService.Unpair(d));
        await CheckAll();
        _btStatus.Text = msg;
        _btStatus.Foreground = B(msg.StartsWith("✓") ? "Good" : msg.StartsWith("✗") ? "Bad" : "TextSecondary");
    }
}
