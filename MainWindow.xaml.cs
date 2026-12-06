using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;
using PCAsistan.Views;

namespace PCAsistan;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _pages = new();
    private bool _trayHintShown;

    public MainWindow()
    {
        InitializeComponent();
        Loc.Attach(this);
        bool admin = Sys.IsAdmin;
        AdminBox.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
        AdminOk.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
        if (admin) Title += Tr(" (Yönetici)");
        Loaded += (_, _) => NavHome.IsChecked = true;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.CommandParameter is not string key) return;
        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "home" => new DashboardPage(),
                "sensors" => new SensorsPage(),
                "battery" => new BatteryPage(),
                "storage" => new StoragePage(),
                "clean" => new CleanupPage(),
                "old" => new OldFilesPage(),
                "dupes" => new DuplicatesPage(),
                "vhd" => new VirtualDisksPage(),
                "dev" => new DevCleanupPage(),
                "ai" => new AiModelsPage(),
                "apps" => new ProgramsPage(),
                "games" => new GamesPage(),
                "updates" => new UpdatesPage(),
                "startup" => new StartupPage(),
                "services" => new ServicesPage(),
                "procs" => new ProcessesPage(),
                "net" => new NetworkPage(),
                "auto" => new AutomationPage(),
                "report" => new ReportPage(),
                "history" => new HistoryPage(),
                "security" => new SecurityPage(),
                "boot" => new BootPage(),
                "photos" => new PhotosPage(),
                "downloads" => new DownloadsPage(),
                "growth" => new GrowthPage(),
                "relocate" => new RelocatePage(),
                "screentime" => new ScreenTimePage(),
                "energy" => new EnergyPage(),
                "backup" => new BackupPage(),
                "installs" => new InstallsPage(),
                "ports" => new PortsPage(),
                "docker" => new DockerPage(),
                "internet" => new InternetPage(),
                "tweaks" => new TweaksPage(),
                "regleft" => new RegistryLeftoversPage(),
                _ => new DashboardPage()
            };
            Loc.Attach(page);
            _pages[key] = page;
        }
        Host.Content = page;
    }

    private void Admin_Click(object sender, RoutedEventArgs e) => Sys.RestartAsAdmin();

    protected override void OnClosing(CancelEventArgs e)
    {
        var app = (App)Application.Current;
        if (!app.Exiting && AppSettings.Current.TrayOnClose && app.Tray != null)
        {
            // Kapatınca sistem tepsisinde çalışmaya devam et
            e.Cancel = true;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                app.Tray.Notify(Tr("PC Asistan arka planda çalışıyor"),
                    Tr("Saatin yanındaki simgeden açabilirsin. Tamamen kapatmak için simgeye sağ tıklayıp Çıkış'ı seç."));
            }
            return;
        }
        base.OnClosing(e);
        if (!app.Exiting) app.ExitApp();
    }
}
