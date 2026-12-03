using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Setup window shown when the executable is started as an installer (see <see cref="Installer"/>).</summary>
public class SetupWindow : Window
{
    private readonly StackPanel _body = new();
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
    private readonly CheckBox _desktop = new() { IsChecked = true, Margin = new Thickness(0, 16, 0, 0) };
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };

    public SetupWindow()
    {
        Title = Tr("PC Asistan Kurulumu");
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (Brush)FindResource("WindowBg");
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var logo = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 0, 14, 0) };
        try { logo.Source = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
        DockPanel.SetDock(logo, Dock.Left);
        head.Children.Add(logo);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = "PC Asistan " + Installer.Version, Style = (Style)FindResource("PageTitle"), Margin = new Thickness(0) });
        names.Children.Add(new TextBlock { Text = Tr("Bilgisayar bakım merkezi"), Style = (Style)FindResource("Muted") });
        head.Children.Add(names);

        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0), Child = _body };
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(head);
        root.Children.Add(card);
        root.Children.Add(_buttons);
        Content = root;

        ShowReady();
    }

    private TextBlock Text(string s, bool muted = false) => muted
        ? new TextBlock { Text = s, Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }
        : new TextBlock { Text = s, Foreground = (Brush)FindResource("TextPrimary"), FontSize = 14, TextWrapping = TextWrapping.Wrap };

    private Button Btn(string s, RoutedEventHandler click, bool accent = false)
    {
        var b = new Button { Content = s, MinWidth = 110, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 7, 16, 7) };
        if (accent) b.Style = (Style)FindResource("AccentBtn");
        b.Click += click;
        return b;
    }

    private void ShowReady()
    {
        bool update = Installer.IsInstalled;
        _body.Children.Clear();
        _body.Children.Add(Text(update ? Tr("PC Asistan zaten kurulu; bu sürümle güncellenecek. Ayarların ve geçmişin korunur.")
                                       : Tr("PC Asistan şu klasöre kurulacak:")));
        _body.Children.Add(Text(Installer.InstallDir, true));
        _body.Children.Add(Text(Tr("Yönetici izni gerekmez; yalnızca senin kullanıcı hesabın için kurulur. Başlat menüsüne kısayol eklenir, Windows Ayarlar > Uygulamalar'dan kaldırılabilir."), true));
        _desktop.Content = Tr("Masaüstüne kısayol oluştur");
        _desktop.Foreground = (Brush)FindResource("TextPrimary");
        _body.Children.Add(_desktop);
        _status.Text = "";
        _body.Children.Add(_status);

        _buttons.Children.Clear();
        _buttons.Children.Add(Btn(Tr("İptal"), (_, _) => Close()));
        _buttons.Children.Add(Btn(update ? Tr("Güncelle") : Tr("Kur"), Install_Click, true));
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (Installer.InstalledRunning() &&
            !Sys.Confirm(Tr("Kurulu PC Asistan şu an açık. Kapatılıp devam edilsin mi?"), Title))
            return;

        foreach (UIElement b in _buttons.Children) b.IsEnabled = false;
        _desktop.IsEnabled = false;
        _status.Foreground = (Brush)FindResource("TextSecondary");
        _status.Text = Tr("Kuruluyor…");
        bool desktop = _desktop.IsChecked == true;
        try
        {
            await Task.Run(() => Installer.Install(desktop));
        }
        catch (Exception ex)
        {
            _status.Foreground = (Brush)FindResource("Bad");
            _status.Text = Tr("Kurulum yapılamadı: ") + ex.Message;
            foreach (UIElement b in _buttons.Children) b.IsEnabled = true;
            _desktop.IsEnabled = true;
            return;
        }
        ShowDone();
    }

    private void ShowDone()
    {
        _body.Children.Clear();
        var ok = Text(Tr("✓ PC Asistan kuruldu."));
        ok.Foreground = (Brush)FindResource("Good");
        ok.FontWeight = FontWeights.SemiBold;
        _body.Children.Add(ok);
        _body.Children.Add(Text(Tr("Başlat menüsünden açabilirsin. Bu kurulum dosyasını artık silebilirsin."), true));

        _buttons.Children.Clear();
        _buttons.Children.Add(Btn(Tr("Kapat"), (_, _) => Close()));
        _buttons.Children.Add(Btn(Tr("PC Asistan'ı aç"), (_, _) => { Installer.StartInstalled(); Close(); }, true));
    }
}
