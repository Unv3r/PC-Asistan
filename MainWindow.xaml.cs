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

        AppUpdate.Found += u => Dispatcher.BeginInvoke(() => ShowUpdate(u, fromUser: false));
        if (AppUpdate.Available is { } found) ShowUpdate(found, fromUser: false);
    }

    // ---- PC Asistan güncellemesi ----
    private UpdateInfo? _update;
    private bool _updating;

    /// <summary>Shows the update bar. Called by the automatic check and by "Check now" (fromUser shows even a skipped version).</summary>
    public void ShowUpdate(UpdateInfo u, bool fromUser)
    {
        if (_updating) return;
        if (!fromUser && u.Version == AppSettings.Current.SkippedUpdate) return;
        _update = u;
        UpdTitle.Text = Trf("PC Asistan {0} hazır (şu anki sürüm: {1})", u.Version, Installer.Version);
        UpdText.Text = Tr("Ayarların ve geçmişin korunur. İndirilen dosya GitHub'ın yayımladığı SHA-256 özetiyle doğrulanır.");
        UpdProgress.Visibility = Visibility.Collapsed;
        UpdGo.IsEnabled = UpdSkip.IsEnabled = UpdClose.IsEnabled = true;
        UpdGo.Content = Tr("Güncelle");
        UpdateBar.Visibility = Visibility.Visible;
    }

    private void UpdNotes_Click(object sender, RoutedEventArgs e) => AppUpdate.OpenPage(_update?.PageUrl ?? AppUpdate.ReleasesUrl);

    private void UpdClose_Click(object sender, RoutedEventArgs e) => UpdateBar.Visibility = Visibility.Collapsed;

    private void UpdSkip_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null) return;
        AppSettings.Current.SkippedUpdate = _update.Version;
        AppSettings.Current.Save();
        UpdateBar.Visibility = Visibility.Collapsed;
    }

    private async void UpdGo_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null || _updating) return;
        if (AppUpdate.CannotSelfUpdate() is string why)
        {
            if (Sys.Confirm(why + "\n\n" + Tr("İndirme sayfası açılsın mı?"), "PC Asistan")) AppUpdate.OpenPage(_update.PageUrl);
            return;
        }
        _updating = true;
        UpdGo.IsEnabled = UpdSkip.IsEnabled = UpdClose.IsEnabled = false;
        UpdProgress.Value = 0;
        UpdProgress.Visibility = Visibility.Visible;
        var total = Fmt.Bytes(_update.Size);
        var progress = new Progress<double>(p =>
        {
            UpdProgress.Value = p;
            UpdText.Text = Trf("İndiriliyor… {0} / {1}", Fmt.Bytes((long)(p * _update.Size)), total);
        });
        try
        {
            var file = await AppUpdate.DownloadAsync(_update, progress);
            UpdText.Text = Tr("Doğrulandı. PC Asistan kapanıp yeni sürümle yeniden açılacak…");
            await Task.Delay(800);
            var version = _update.Version;
            App.Current.ExitForUpdate(() => AppUpdate.ApplyAndRestart(file, version));
        }
        catch (Exception ex)
        {
            _updating = false;
            UpdProgress.Visibility = Visibility.Collapsed;
            UpdText.Text = Tr("Güncellenemedi: ") + ex.Message;
            UpdGo.Content = Tr("Yeniden dene");
            UpdGo.IsEnabled = UpdSkip.IsEnabled = UpdClose.IsEnabled = true;
        }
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
                "problems" => ProblemHistoryPage.Create(),
                "hidden" => new HiddenSpacePage(),
                "drivers" => DriverStorePage.Create(),
                "broken" => BrokenEntriesPage.Create(),
                "ctxmenu" => ContextMenuPage.Create(),
                "env" => EnvPage.Create(),
                "sleep" => SleepDrainPage.Create(),
                "privacy" => PrivacyPage.Create(),
                "extensions" => ExtensionsPage.Create(),
                "profiles" => UserProfilesPage.Create(),
                "defaults" => DefaultAppsPage.Create(),
                "notifications" => NotificationsPage.Create(),
                "fonts" => FontsPage.Create(),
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
