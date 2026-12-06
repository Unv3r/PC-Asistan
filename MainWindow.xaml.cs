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

    // ---- Navigation: sidebar groups, each with its pages as tabs ----

    /// <summary>Sidebar groups (key "g:…") and the pages shown as tabs inside them, in order.</summary>
    private static readonly (string key, string[] pages)[] Groups =
    {
        ("g:clean", new[] { "clean", "old", "dupes", "photos", "downloads", "ai", "drivers" }),
        ("g:storage", new[] { "storage", "growth", "hidden", "profiles", "relocate", "vhd", "backup" }),
        ("g:speed", new[] { "startup", "services", "boot", "procs" }),
        ("g:apps", new[] { "apps", "updates", "games", "defaults", "notifications", "installs", "screentime" }),
        ("g:hw", new[] { "sensors", "battery", "sleep", "energy" }),
        ("g:security", new[] { "security", "privacy", "extensions" }),
        ("g:net", new[] { "internet", "net" }),
        ("g:repair", new[] { "problems", "broken", "regleft" }),
        ("g:custom", new[] { "tweaks", "ctxmenu", "fonts" }),
        ("g:dev", new[] { "dev", "ports", "docker", "env" }),
    };

    /// <summary>Tab label (short: the group gives the context) and icon for each page.</summary>
    private static readonly Dictionary<string, (string label, string icon)> Tabs = new()
    {
        ["clean"] = ("Gereksiz Dosyalar", ""), ["old"] = ("Kullanılmayan Dosyalar", ""), ["dupes"] = ("Kopya Dosyalar", ""),
        ["photos"] = ("Benzer Fotoğraflar", ""), ["downloads"] = ("İndirilenler", ""), ["ai"] = ("Yapay Zekâ Modelleri", ""),
        ["drivers"] = ("Sürücü Deposu", ""),
        ["storage"] = ("Depolama Analizi", ""), ["growth"] = ("Klasör Büyümesi", ""), ["hidden"] = ("Gizli Alan", ""),
        ["profiles"] = ("Eski Profiller", ""), ["relocate"] = ("Başka Sürücüye Taşı", ""), ["vhd"] = ("Sanal Diskler", ""),
        ["backup"] = ("Yedekleme", ""),
        ["startup"] = ("Başlangıç", ""), ["services"] = ("Hizmetler ve Görevler", ""), ["boot"] = ("Açılış Süresi", ""),
        ["procs"] = ("Çalışan İşlemler", ""),
        ["apps"] = ("Programlar", ""), ["updates"] = ("Güncellemeler", ""), ["games"] = ("Oyunlar", ""),
        ["defaults"] = ("Varsayılan Uygulamalar", ""), ["notifications"] = ("Bildirimler", ""), ["installs"] = ("Kurulum İzleyici", ""),
        ["screentime"] = ("Ekran Süresi", ""),
        ["sensors"] = ("Sıcaklık ve Donanım", ""), ["battery"] = ("Pil", ""), ["sleep"] = ("Uykuda Pil", ""), ["energy"] = ("Güç ve Uyku", ""),
        ["security"] = ("Güvenlik ve Sürücüler", ""), ["privacy"] = ("Uygulama İzinleri", ""), ["extensions"] = ("Tarayıcı Eklentileri", ""),
        ["internet"] = ("İnternet ve Wi-Fi", ""), ["net"] = ("Ağ Kullanımı", ""),
        ["problems"] = ("Sorun Geçmişi", ""), ["broken"] = ("Kırık Kayıtlar", ""), ["regleft"] = ("Kayıt Defteri Kalıntıları", ""),
        ["tweaks"] = ("İnce Ayarlar", ""), ["ctxmenu"] = ("Sağ Tık Menüsü", ""), ["fonts"] = ("Yazı Tipleri", ""),
        ["dev"] = ("Geliştirici Temizliği", ""), ["ports"] = ("Portlar", ""), ["docker"] = ("Docker", ""), ["env"] = ("PATH ve Ortam Değişkenleri", ""),
    };

    private readonly Dictionary<string, (DockPanel host, Dictionary<string, RadioButton> tabs, ContentControl content)> _groupHosts = new();

    /// <summary>Opens a page by key from anywhere in the app (selects its group and tab).</summary>
    public void Open(string pageKey)
    {
        var group = Groups.FirstOrDefault(g => g.pages.Contains(pageKey)).key ?? pageKey;
        var nav = FindNav(group);
        if (nav == null) return;
        if (nav.IsChecked == true) ShowKey(group);
        else nav.IsChecked = true;
        if (group != pageKey && _groupHosts.TryGetValue(group, out var gh) && gh.tabs.TryGetValue(pageKey, out var tab))
            tab.IsChecked = true;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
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

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.CommandParameter is string key) ShowKey(key);
    }

    private void ShowKey(string key)
    {
        if (!key.StartsWith("g:")) { Host.Content = GetPage(key); return; }
        if (!_groupHosts.TryGetValue(key, out var gh))
        {
            var pages = Groups.First(g => g.key == key).pages;
            var strip = new WrapPanel();
            var bar = new Border
            {
                Child = strip, Margin = new Thickness(28, 14, 16, 0),
                BorderBrush = (System.Windows.Media.Brush)FindResource("CardBorder"), BorderThickness = new Thickness(0, 0, 0, 1)
            };
            var content = new ContentControl();
            var tabs = new Dictionary<string, RadioButton>();
            foreach (var p in pages)
            {
                var tab = new RadioButton
                {
                    Content = Tr(Tabs[p].label), Tag = Tabs[p].icon, GroupName = "tabs-" + key,
                    Style = (Style)FindResource("TabPivot")
                };
                var pageKey = p;
                tab.Checked += (_, _) => content.Content = GetPage(pageKey);
                tabs[p] = tab;
                strip.Children.Add(tab);
            }
            var host = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            host.Children.Add(bar);
            host.Children.Add(content);
            gh = (host, tabs, content);
            _groupHosts[key] = gh;
            tabs[pages[0]].IsChecked = true;
        }
        Host.Content = gh.host;
    }

    private UserControl GetPage(string key)
    {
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
        return page;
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
