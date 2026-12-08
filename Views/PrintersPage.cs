using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Printer troubleshooter: spooler, offline printers, stuck queue, wrong default, unreachable network printers.</summary>
public class PrintersPage : UserControl
{
    private readonly CheckList _checks;
    private readonly DataGrid _grid;
    private readonly TextBlock _status = Ui.Muted();

    public PrintersPage()
    {
        _checks = new CheckList(PrinterService.Check) { Idle = Tr("“Kontrol et”e bas.") };
        var check = Ui.Btn(Tr("Kontrol et"), async (_, _) => await Run(), accent: true, right: 0);
        var root = Ui.Page(Tr("Yazıcılar"),
            Tr("Yazıcı yazdırmıyorsa, “çevrimdışı” görünüyorsa ya da belgeler kuyrukta takılı kalıyorsa: yazdırma hizmetini, yazıcının bağlantısını, kuyruğu ve varsayılan yazıcıyı kontrol eder ve tek tıkla düzeltir."),
            out var scroll, check);
        root.Children.Add(Ui.Card(Tr("SORUN GİDERİCİ"), _checks));

        _grid = Ui.Grid(320, (Tr("Yazıcı"), "Name", -3), (Tr("Durum"), "StateText", 130), (Tr("Bağlantı"), "Connection", 170), (Tr("Kuyruk"), "JobsText", 110), ("", "DefaultText", 100));
        _grid.MouseDoubleClick += (_, _) => { if (_grid.SelectedItem is PrinterInfo p) PrinterService.OpenQueue(p); };
        var btns = Ui.Row(
            Ui.Btn(Tr("Varsayılan yap"), (_, _) => Act(p => PrinterService.SetDefault(p))),
            Ui.Btn(Tr("Deneme sayfası"), (_, _) => Act(PrinterService.TestPage)),
            Ui.Btn(Tr("Kuyruğu aç"), (_, _) => { if (Sel() is PrinterInfo p) PrinterService.OpenQueue(p); }),
            Ui.Btn(Tr("Kuyruğu temizle"), (_, _) => Act(PrinterService.ClearQueue, p => Trf("“{0}” kuyruğundaki belgeler silinsin mi?", p.Name))),
            Ui.Btn(Tr("Yazıcı ekle"), (_, _) => Diags.Open("ms-settings:printers"), right: 0));
        _status.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(Ui.Card(Tr("YAZICILAR"), new StackPanel { Children = { _grid, _status } }, btns));

        var tips = new StackPanel();
        foreach (var t in new[]
        {
            Tr("Kablosuz yazıcı modemi değiştirdikten ya da elektrik kesildikten sonra kaybolduysa: yazıcının kendi ekranından Wi-Fi'ye yeniden bağla, sonra burada kaldırıp “Yazıcı ekle” ile yeniden ekle."),
            Tr("“Sürücü kullanılamıyor” diyorsa: üreticinin sitesinden güncel sürücüyü kur ya da Windows Update'te isteğe bağlı güncellemelere bak."),
            Tr("Kuyruk hiç boşalmıyorsa yönetici modunda Windows Onarımı → “Yazdırma kuyruğunu temizle”."),
        })
            tips.Children.Add(new TextBlock { Text = "• " + t, Style = Ui.St("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        root.Children.Add(Ui.Card(Tr("İPUÇLARI"), tips));

        _checks.Done += list => _ = Load();
        Content = scroll;
        Loaded += async (_, _) => { if (_grid.ItemsSource == null) await Run(); };
    }

    private async Task Run() => await _checks.Run();

    private async Task Load()
    {
        var list = await Task.Run(() => PrinterService.Load(ping: false));
        _grid.ItemsSource = list.OrderByDescending(p => p.Default).ThenBy(p => p.Virtual).ThenBy(p => p.Name).ToList();
    }

    private PrinterInfo? Sel()
    {
        if (_grid.SelectedItem is PrinterInfo p) return p;
        Sys.Info(Tr("Önce listeden bir yazıcı seç."));
        return null;
    }

    private async void Act(Func<PrinterInfo, string> act, Func<PrinterInfo, string>? confirm = null)
    {
        if (Sel() is not PrinterInfo p) return;
        if (confirm != null && !Sys.Confirm(confirm(p))) return;
        _status.Text = Tr("Bekle…");
        var msg = await Task.Run(() => act(p));
        _status.Text = msg;
        _status.Foreground = Ui.Br(msg.StartsWith("✓") ? "Good" : msg.StartsWith("✗") ? "Bad" : "TextSecondary");
        await Run();
    }
}
