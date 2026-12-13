using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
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
        BuildGroups();
        Loc.Attach(this);
        ActionLog.Changed += () => Dispatcher.BeginInvoke(OnDataChanged);
        Theme.Changed += OnThemeChanged;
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

    // ---- Navigation: sidebar groups that open like a dropdown to show their pages ----

    /// <summary>Sidebar groups and their pages, in order. Page labels are short: the group gives the context.</summary>
    private static readonly (string key, string label, string icon, (string page, string label)[] pages)[] Groups =
    {
        ("g:clean", "Temizlik", "", new[] { ("clean", "Gereksiz Dosyalar"), ("old", "Kullanılmayan Dosyalar"), ("dupes", "Kopya Dosyalar"),
            ("photos", "Benzer Fotoğraflar"), ("downloads", "İndirilenler"), ("ai", "Yapay Zekâ Modelleri"), ("drivers", "Sürücü Deposu") }),
        ("g:storage", "Depolama", "", new[] { ("space", "Disk Alanı"), ("storage", "Depolama Analizi"), ("appdata", "AppData"), ("growth", "Klasör Büyümesi"), ("hidden", "Gizli Alan"),
            ("profiles", "Eski Profiller"), ("relocate", "Başka Sürücüye Taşı"), ("vhd", "Sanal Diskler"), ("backup", "Yedekleme") }),
        ("g:speed", "Hız ve Açılış", "", new[] { ("slow", "Neden Yavaş?"), ("perfhist", "Performans Geçmişi"), ("startup", "Başlangıç"), ("services", "Hizmetler ve Görevler"), ("boot", "Açılış Süresi"),
            ("procs", "Çalışan İşlemler") }),
        ("g:apps", "Uygulamalar", "", new[] { ("impact", "Program Etkisi"), ("apps", "Programlar"), ("install", "Program Kur"), ("updates", "Güncellemeler"), ("games", "Oyunlar"),
            ("defaults", "Varsayılan Uygulamalar"), ("notifications", "Bildirimler"), ("installs", "Kurulum İzleyici"), ("screentime", "Ekran Süresi") }),
        ("g:hw", "Donanım ve Pil", "", new[] { ("hwhealth", "Donanım Sağlığı"), ("sensors", "Sıcaklık ve Donanım"), ("battery", "Pil"), ("sleep", "Uykuda Pil"), ("energy", "Güç ve Uyku") }),
        ("g:security", "Güvenlik ve Gizlilik", "", new[] { ("security", "Güvenlik ve Sürücüler"), ("privacy", "Uygulama İzinleri"),
            ("extensions", "Tarayıcı Eklentileri") }),
        ("g:net", "Ağ", "", new[] { ("internet", "İnternet ve Wi-Fi"), ("wifi", "Wi-Fi Analizi"), ("netfix", "Sorun Giderici"), ("nethist", "Bağlantı Geçmişi"), ("lan", "Ağdaki Cihazlar"), ("net", "Ağ Kullanımı") }),
        ("g:fix", "Sorun Giderme", "", new[] { ("audio", "Ses ve Kamera"), ("display", "Ekran"), ("printers", "Yazıcılar"), ("btusb", "Bluetooth ve USB"), ("locked", "Kilitli Dosyalar"),
            ("wuctl", "Windows Update"), ("recover", "Dosya Kurtarma") }),
        ("g:repair", "Sistem Onarımı", "", new[] { ("winrepair", "Windows Onarımı"), ("problems", "Sorun Geçmişi"), ("broken", "Kırık Kayıtlar"), ("regleft", "Kayıt Defteri Kalıntıları") }),
        ("g:custom", "Kişiselleştirme", "", new[] { ("tweaks", "İnce Ayarlar"), ("ctxmenu", "Sağ Tık Menüsü"), ("fonts", "Yazı Tipleri") }),
        ("g:dev", "Geliştirici", "", new[] { ("dev", "Geliştirici Temizliği"), ("ports", "Portlar"), ("docker", "Docker"),
            ("env", "PATH ve Ortam Değişkenleri") }),
    };

    private readonly Dictionary<string, (ToggleButton header, StackPanel items)> _groups = new();
    private readonly Dictionary<string, RadioButton> _navItems = new();

    /// <summary>Builds the dropdown groups in the sidebar. Only one group is open at a time.</summary>
    private void BuildGroups()
    {
        foreach (var (key, label, icon, pages) in Groups)
        {
            var header = new ToggleButton { Content = Tr(label), Tag = icon, Style = (Style)FindResource("NavGroup") };
            var items = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var (page, pageLabel) in pages)
            {
                var rb = new RadioButton { Content = Tr(pageLabel), CommandParameter = page, Style = (Style)FindResource("NavSub") };
                rb.Checked += Nav_Checked;
                _navItems[page] = rb;
                items.Children.Add(rb);
            }
            var groupKey = key;
            header.Checked += (_, _) =>
            {
                items.Visibility = Visibility.Visible;
                foreach (var (k, g) in _groups) if (k != groupKey) g.header.IsChecked = false;
                // Opening a group shows its first page unless one of its pages is already open
                if (!items.Children.OfType<RadioButton>().Any(r => r.IsChecked == true))
                    ((RadioButton)items.Children[0]).IsChecked = true;
            };
            header.Unchecked += (_, _) => items.Visibility = Visibility.Collapsed;
            _groups[key] = (header, items);
            GroupNav.Children.Add(header);
            GroupNav.Children.Add(items);
        }
    }

    /// <summary>Opens a page by key from anywhere in the app (opens its group in the sidebar).</summary>
    public void Open(string pageKey)
    {
        if (_navItems.TryGetValue(pageKey, out var rb))
        {
            rb.IsChecked = true;
            var group = Groups.First(g => g.pages.Any(p => p.page == pageKey)).key;
            _groups[group].header.IsChecked = true;
        }
        else if (pageKey == "home") NavHome.IsChecked = true;
        else if (FindNav(pageKey) is RadioButton other) other.IsChecked = true;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.CommandParameter is not string key) return;
        Host.Content = GetPage(key);
        // A page outside the groups (Overview, Settings…) closes the open group
        if (!_navItems.ContainsKey(key))
            foreach (var g in _groups.Values) g.header.IsChecked = false;
    }

    // ---- Keeping pages current after a change ----
    // Pages load their data once. When anything is cleaned, removed, changed or undone (every such action
    // goes through ActionLog), pages that aren't on screen are thrown away and rebuilt fresh the next time
    // they are opened. The page on screen refreshes itself after its own action; the Overview is
    // refreshed in place because One-click maintenance runs in a window above it.
    private readonly HashSet<string> _stale = new();
    private DispatcherTimer? _refreshDebounce;

    private void OnDataChanged()
    {
        var current = _pages.FirstOrDefault(p => ReferenceEquals(p.Value, Host.Content)).Key;
        foreach (var k in _pages.Keys) if (k != current) _stale.Add(k);
        if (current == "home" && Host.Content is DashboardPage)
        {
            // Several actions can land in a row (maintenance logs each step): refresh once after they settle
            _refreshDebounce ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _refreshDebounce.Stop();
            _refreshDebounce.Tick -= RefreshDashboard;
            _refreshDebounce.Tick += RefreshDashboard;
            _refreshDebounce.Start();
        }
    }

    /// <summary>Pages written in code read their colours once, so after a theme change they are all rebuilt.</summary>
    private void OnThemeChanged()
    {
        var current = _pages.FirstOrDefault(p => ReferenceEquals(p.Value, Host.Content)).Key;
        _pages.Clear();
        _stale.Clear();
        if (current == null) return;
        Host.Content = null;
        Host.Content = GetPage(current);
    }

    private async void RefreshDashboard(object? sender, EventArgs e)
    {
        _refreshDebounce?.Stop();
        if (Host.Content is DashboardPage dash) await dash.ReloadAsync();
    }

    private UserControl GetPage(string key)
    {
        if (_stale.Remove(key)) _pages.Remove(key);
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
                "wifi" => new WifiPage(),
                "netfix" => new NetFixPage(),
                "nethist" => new NetHistoryPage(),
                "slow" => new SlowPage(),
                "hwhealth" => new HwHealthPage(),
                "space" => new SpacePage(),
                "winrepair" => new WinRepairPage(),
                "weekly" => new WeeklyPage(),
                "impact" => new AppImpactPage(),
                "appdata" => new AppDataPage(),
                "audio" => new AudioPage(),
                "display" => new DisplayPage(),
                "printers" => new PrintersPage(),
                "locked" => new LockedPage(),
                "wuctl" => new WuPage(),
                "btusb" => new BtUsbPage(),
                "install" => new InstallPage(),
                "recover" => new RecoverPage(),
                "perfhist" => new PerfHistoryPage(),
                "lan" => new LanPage(),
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

    /// <summary>True once the window has closed for good (it can't be shown again).</summary>
    public bool Closed_ { get; private set; }

    protected override void OnClosed(EventArgs e) { Closed_ = true; base.OnClosed(e); }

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
