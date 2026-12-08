using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Sound, microphone and camera troubleshooter: why there is no sound, why nobody hears you, why the camera won't open.</summary>
public class AudioPage : UserControl
{
    private readonly CheckList _sound, _mic, _cam;
    private readonly ComboBox _micPick = new() { MinWidth = 280, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ProgressBar _level = new() { Height = 14, Maximum = 1, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _micState = Ui.Muted();
    private readonly Button _micBtn;
    private readonly DataGrid _devices, _uses;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private AudioService.MicMeter? _meter;
    private float _heard;
    private DateTime _meterStart;

    private static Brush B(string k) => Ui.Br(k);

    public AudioPage()
    {
        var all = Ui.Btn(Tr("Hepsini kontrol et"), async (_, _) => await CheckAll(), accent: true, right: 0);
        var root = Ui.Page(Tr("Ses, Mikrofon ve Kamera"),
            Tr("Ses gelmiyor, toplantıda kimse seni duymuyor ya da kamera açılmıyorsa: hizmetleri, varsayılan aygıtları, ses seviyesini, gizlilik izinlerini ve sürücüleri kontrol eder; bulduğunu tek tıkla düzeltir."),
            out var scroll, all);

        _sound = new CheckList(AudioService.CheckSound) { Idle = Tr("“Hepsini kontrol et”e bas.") };
        var soundBtns = Ui.Row(
            Ui.Btn(Tr("Test sesi çal"), async (_, _) => await Task.Run(() => { try { AudioService.TestSound(); } catch { } })),
            Ui.Btn(Tr("Ses ayarları"), (_, _) => Diags.Open("ms-settings:sound")),
            Ui.Btn(Tr("Klasik ses paneli"), (_, _) => Diags.Open("mmsys.cpl"), right: 0));
        root.Children.Add(Ui.Card(Tr("HOPARLÖR VE KULAKLIK"), _sound, soundBtns));

        _mic = new CheckList(AudioService.CheckMic) { Idle = Tr("“Hepsini kontrol et”e bas.") };
        _micBtn = Ui.Btn(Tr("Mikrofonu dene"), (_, _) => ToggleMeter(), accent: true, right: 0);
        _level.Foreground = B("Good");
        _micState.Margin = new Thickness(0, 6, 0, 0);
        _micState.Text = Tr("Mikrofonu seçip “Mikrofonu dene”ye bas ve konuş: çubuk hareket ediyorsa mikrofon çalışıyor. Hiçbir şey kaydedilmez.");
        var meter = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Children = { Ui.Row(_micPick, _micBtn), _level, _micState } };
        root.Children.Add(Ui.Card(Tr("MİKROFON"), new StackPanel { Children = { _mic, meter } },
            Ui.Btn(Tr("Gizlilik ayarları"), (_, _) => Diags.Open("ms-settings:privacy-microphone"), right: 0)));

        _cam = new CheckList(AudioService.CheckCamera) { Idle = Tr("“Hepsini kontrol et”e bas.") };
        var camBtns = Ui.Row(
            Ui.Btn(Tr("Kamera uygulamasında dene"), (_, _) => Diags.Open("microsoft.windows.camera:")),
            Ui.Btn(Tr("Gizlilik ayarları"), (_, _) => Diags.Open("ms-settings:privacy-webcam"), right: 0));
        root.Children.Add(Ui.Card(Tr("KAMERA"), _cam, camBtns));

        _devices = Ui.Grid(300, (Tr("Aygıt"), "FullName", -3), (Tr("Tür"), "KindText", 110), (Tr("Durum"), "StateText", 110), (Tr("Varsayılan"), "DefaultText", 110), (Tr("Seviye"), "VolumeText", 90));
        var devBtns = Ui.Row(
            Ui.Btn(Tr("Varsayılan yap"), (_, _) => DeviceAction(true)),
            Ui.Btn(Tr("Etkinleştir"), (_, _) => DeviceAction(false), right: 0));
        root.Children.Add(Ui.Card(Tr("SES AYGITLARI"), _devices, devBtns));

        _uses = Ui.Grid(260, (Tr("Uygulama"), "App", -2), (Tr("Ne"), "What", 110), (Tr("Durum"), "State", 160), (Tr("Son kullanım"), "Last", 140));
        root.Children.Add(Ui.Card(Tr("MİKROFONU VE KAMERAYI KULLANAN UYGULAMALAR"), _uses, null,
            Tr("Bir program kamerayı “başka uygulama kullanıyor” diye açamıyorsa, şu an kullanan burada görünür.")));

        Content = scroll;
        _timer.Tick += (_, _) => Tick();
        Loaded += async (_, _) => { if (_devices.ItemsSource == null) await CheckAll(); };
        Unloaded += (_, _) => StopMeter();
    }

    private record DeviceRow(AudioDevice D)
    {
        public string FullName => D.FullName;
        public string KindText => D.Capture ? Tr("Mikrofon") : Tr("Hoparlör");
        public string StateText => D.StateText;
        public string DefaultText => D.Default ? Tr("Evet") : D.DefaultComm ? Tr("Görüşmeler") : "";
        public string VolumeText => D.Muted == true ? Tr("Kapalı") : D.Volume is float v ? $"%{v * 100:0}" : "–";
    }

    private record UseRow(string App, string What, string State, string Last);

    private async Task CheckAll()
    {
        await Task.WhenAll(_sound.Run(), _mic.Run(), _cam.Run());
        await LoadLists();
    }

    private async Task LoadLists()
    {
        var (devs, uses) = await Task.Run(() =>
        {
            List<AudioDevice> d; try { d = AudioService.Devices(); } catch { d = new(); }
            var u = AudioService.Uses("microphone").Select(x => (x, Tr("Mikrofon"))).Concat(AudioService.Uses("webcam").Select(x => (x, Tr("Kamera")))).ToList();
            return (d, u);
        });
        _devices.ItemsSource = devs.OrderBy(d => d.Capture).ThenBy(d => d.State).ThenByDescending(d => d.Default).Select(d => new DeviceRow(d)).ToList();
        _uses.ItemsSource = uses.OrderByDescending(x => x.x.InUse).ThenByDescending(x => x.x.LastUsed)
            .Select(x => new UseRow(x.x.App, x.Item2, x.x.InUse ? Tr("Şu an kullanıyor") : x.x.Denied ? Tr("İzni kapalı") : "", x.x.InUse ? Tr("Şimdi") : Fmt.Ago(x.x.LastUsed))).ToList();
        var sel = (_micPick.SelectedItem as ComboBoxItem)?.Tag as string;
        _micPick.Items.Clear();
        foreach (var m in devs.Where(d => d.Capture && d.Active).OrderByDescending(d => d.Default))
            _micPick.Items.Add(new ComboBoxItem { Content = m.FullName + (m.Default ? Tr(" (varsayılan)") : ""), Tag = m.Id });
        _micPick.SelectedIndex = _micPick.Items.Count == 0 ? -1 : Math.Max(0, _micPick.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string)i.Tag == sel));
        _micBtn.IsEnabled = _micPick.Items.Count > 0;
    }

    private void DeviceAction(bool makeDefault)
    {
        if (_devices.SelectedItem is not DeviceRow r) { Sys.Info(Tr("Önce listeden bir aygıt seç.")); return; }
        bool ok = makeDefault
            ? (r.D.Active ? AudioService.SetDefault(r.D) : false)
            : (r.D.State == 2 && AudioService.Enable(r.D));
        if (!ok) Sys.Info(makeDefault ? (r.D.Active ? Tr("Değiştirilemedi.") : Tr("Bu aygıt şu an hazır değil (devre dışı ya da takılı değil).")) : (r.D.State == 2 ? Tr("Etkinleştirilemedi.") : Tr("Bu aygıt zaten açık.")));
        _ = CheckAll();
    }

    private void ToggleMeter()
    {
        if (_meter != null) { StopMeter(); return; }
        if ((_micPick.SelectedItem as ComboBoxItem)?.Tag is not string id) return;
        try { _meter = new AudioService.MicMeter(id); }
        catch (Exception ex)
        {
            _micState.Text = "✗ " + ex.Message;
            _micState.Foreground = B("Bad");
            return;
        }
        _heard = 0;
        _meterStart = DateTime.Now;
        _micBtn.Content = Tr("Durdur");
        _micState.Text = Tr("Dinleniyor… bir şey söyle.");
        _micState.Foreground = B("TextPrimary");
        _timer.Start();
    }

    private void Tick()
    {
        if (_meter == null) return;
        float p = _meter.Peak;
        _level.Value = Math.Max(p, _level.Value * 0.85);
        _heard = Math.Max(_heard, p);
        if (_heard > 0.08f) { _micState.Text = Tr("✓ Mikrofon çalışıyor: sesin geliyor."); _micState.Foreground = B("Good"); }
        else if ((DateTime.Now - _meterStart).TotalSeconds > 6)
        {
            _micState.Text = _heard > 0.005f ? Tr("Ses çok cılız geliyor: mikrofon seviyesini artır ya da mikrofona yaklaş.") : Tr("Hiç ses gelmiyor. Kulaklıktaki sessiz düğmesine, mikrofon kablosuna ve yukarıdaki kontrollere bak; başka bir mikrofon seçip dene.");
            _micState.Foreground = B("Warn");
        }
        if ((DateTime.Now - _meterStart).TotalSeconds > 60) StopMeter();
    }

    private void StopMeter()
    {
        _timer.Stop();
        _meter?.Dispose();
        _meter = null;
        _level.Value = 0;
        _micBtn.Content = Tr("Mikrofonu dene");
    }
}
