using System.Windows;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan;

public partial class App : Application
{
    private const string ShowEventName = "PCAsistan.ShowWindow";
    private EventWaitHandle? _showEvent;
    private MainWindow? _main;
    public Tray? Tray { get; private set; }
    public bool Exiting { get; private set; }

    public static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => CrashLog.Write("fatal", ev.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ev) => { CrashLog.Write("task", ev.Exception); ev.SetObserved(); };
        base.OnStartup(e);
        var args = e.Args.Select(a => a.ToLowerInvariant()).ToHashSet();
        var langArg = args.FirstOrDefault(a => a.StartsWith("--lang="));
        if (langArg != null) Loc.Override(langArg[7..]);
        Loc.Install();
        var themeArg = args.FirstOrDefault(a => a.StartsWith("--theme="));
        if (themeArg != null) Views.Theme.Override(themeArg[8..]);
        Views.Theme.Init();

        // Dil değişikliğinden sonra yeniden başlatma: önceki kopyanın kapanmasını bekle
        var wait = args.FirstOrDefault(a => a.StartsWith("--wait="));
        if (wait != null && int.TryParse(wait[7..], out var oldPid))
            try { using var old = System.Diagnostics.Process.GetProcessById(oldPid); old.WaitForExit(15000); } catch { }

        // Güncelleme sırasında kenara alınan eski sürümü temizle
        try
        {
            foreach (var f in System.IO.Directory.GetFiles(AppContext.BaseDirectory, "PCAsistan.eski*.exe"))
                try { System.IO.File.Delete(f); } catch { }   // hâlâ çalışan bir kopya kullanıyorsa sonraki açılışa kalır
        }
        catch { }

        // Kaldırma (Windows Ayarlar > Uygulamalar) ve kurulum ("…Setup.exe" adıyla ya da --install ile açılınca)
        if (args.Contains("--uninstall"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Installer.Uninstall();
            Shutdown();
            return;
        }
        if (Installer.IsSetupLaunch(args))
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var setup = new PCAsistan.Views.SetupWindow();
            MainWindow = setup;
            setup.Show();
            return;
        }

        // Zamanlanmış görevden gelen sessiz temizlik
        if (args.Contains("--auto-clean"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RunAutoCleanAndExit();
            return;
        }

        // Tek örnek: zaten çalışıyorsa onun penceresini öne getir
        if (!args.Contains("--elevated"))
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName, out bool created);
            if (!created)
            {
                _showEvent.Set();
                Shutdown();
                return;
            }
            var listener = new Thread(() =>
            {
                while (_showEvent.WaitOne())
                    try { Dispatcher.Invoke(ShowMain); } catch (Exception ex) { CrashLog.Write("show", ex); }
            }) { IsBackground = true };
            listener.Start();
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Tray = new Tray(ShowMain, QuickClean, ExitApp);

        // Arka plan servisleri
        Core.Tray.OverlayToggle = PCAsistan.Views.OverlayWindow.Toggle;
        Core.Tray.OpenPage = key => { ShowMain(); _main?.Open(key); };
        Core.Tray.OverlayVisible = () => PCAsistan.Views.OverlayWindow.IsShown;
        GameModeService.Notify = (t, m) => Tray?.Notify(t, m);
        GameModeService.ShowOverlay = PCAsistan.Views.OverlayWindow.ShowOverlay;
        GameModeService.HideOverlay = () => { if (!AppSettings.Current.OverlayVisible) PCAsistan.Views.OverlayWindow.HideOverlay(); };
        GameModeService.Start();
        ScreenTimeService.Start();
        NetQualityService.Start();
        PerfService.Start();
        LanScanner.Notify = (t, m) => Dispatcher.BeginInvoke(() => Tray?.Notify(t, m));
        LanScanner.StartWatch();
        if (AppSettings.Current.SurgeEnabled) DiskWatchService.Start();
        ProfileService.Notify = (t, m) => Tray?.Notify(t, m);
        ProfileService.Start();
        WellbeingService.Notify = (t, m) => Tray?.Notify(t, m);
        WellbeingService.Start();
        FocusService.Notify = (t, m) => Tray?.Notify(t, m);
        FocusService.Init();
        RemoteService.RunClean = () => Task.Run(Autostart.RunSafeClean);
        RemoteService.RunBackup = () => Dispatcher.BeginInvoke(() => Tray?.RunBackup(quiet: false));
        RemoteService.Start();
        if (AppSettings.Current.OverlayVisible) PCAsistan.Views.OverlayWindow.ShowOverlay();

        if (!args.Contains("--tray")) ShowMain();

        AppUpdate.CleanUp();
        if (args.Contains("--updated"))
            Tray?.Notify("PC Asistan", Trf("{0} sürümüne güncellendi.", Installer.Version));
        AppUpdate.Found += u =>
        {
            if (u.Version != AppSettings.Current.SkippedUpdate && (_main == null || !_main.IsVisible))
                Dispatcher.BeginInvoke(() => Tray?.Notify("PC Asistan", Trf("Yeni sürüm hazır: {0}. Güncellemek için PC Asistan'ı aç.", u.Version)));
        };
        Dispatcher.BeginInvoke(async () => { await Task.Delay(8000); await AppUpdate.AutoCheckAsync(); }, DispatcherPriority.ApplicationIdle);
    }

    public void ShowMain()
    {
        if (Exiting) return;
        // A window that has been closed can't be shown again: make a new one
        if (_main != null && _main.Closed_) _main = null;
        _main ??= new MainWindow();
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    private async void QuickClean()
    {
        Tray?.Notify(Tr("Hızlı temizlik"), Tr("Geçici dosyalar ve önbellekler temizleniyor…"));
        long freed = await Task.Run(Autostart.RunSafeClean);
        Tray?.Notify(Tr("Temizlik tamamlandı"), Trf("{0} alan boşaltıldı.", Fmt.Bytes(freed)));
    }

    public void ExitApp()
    {
        Exiting = true;
        Tray?.Dispose();
        NetworkMonitor.Stop();
        FpsMonitor.Stop();
        ScreenTimeService.Stop();
        NetQualityService.Stop();
        PerfService.Stop();
        DiskWatchService.Stop();
        RemoteService.Stop();
        Shutdown();
    }

    /// <summary>
    /// Self-update: stop everything first (the single-file exe can't load more code once it has been renamed),
    /// then swap the exe and start the new one, then exit at once.
    /// </summary>
    public void ExitForUpdate(Action swap)
    {
        Exiting = true;
        Tray?.Dispose();
        NetworkMonitor.Stop();
        FpsMonitor.Stop();
        ScreenTimeService.Stop();
        NetQualityService.Stop();
        PerfService.Stop();
        DiskWatchService.Stop();
        RemoteService.Stop();
        try { swap(); }
        catch (Exception ex)
        {
            MessageBox.Show(Tr("Güncellenemedi: ") + ex.Message, "PC Asistan", MessageBoxButton.OK, MessageBoxImage.Warning);
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); } catch { }
        }
        // The exe has been renamed: a normal exit runs native unload callbacks that try to load from it and crash.
        // Everything is already stopped and saved, so end the process at once.
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }

    /// <summary>Dil değişikliği gibi durumlarda uygulamayı yeniden başlatır (yönetici modu korunur).</summary>
    public void Restart()
    {
        try
        {
            var exe = Environment.ProcessPath!;
            var args = $"--wait={Environment.ProcessId}" + (Sys.IsAdmin ? " --elevated" : "");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = true });
        }
        catch { }
        ExitApp();
    }

    private async void RunAutoCleanAndExit()
    {
        long freed = 0;
        try { freed = await Task.Run(Autostart.RunSafeClean); } catch { }
        using var tray = new Tray(() => { }, () => { }, () => { });
        tray.Notify(Tr("PC Asistan · Haftalık temizlik"), Trf("{0} alan boşaltıldı.", Fmt.Bytes(freed)));
        if (AppSettings.Current.NtfyClean && NotifyService.Configured)
            await NotifyService.SendAsync(Tr("Haftalık temizlik yapıldı"), Trf("{0} alan boşaltıldı.", Fmt.Bytes(freed)), 2, "broom");
        await Task.Delay(9000);
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Tray?.Dispose();
        NetworkMonitor.Stop();
        FpsMonitor.Stop();
        ScreenTimeService.Stop();
        NetQualityService.Stop();
        PerfService.Stop();
        DiskWatchService.Stop();
        RemoteService.Stop();
        base.OnExit(e);
    }

    // Card titles: sentence case (see the CardTitle style)
    private void CardTitle_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBlock tb) Views.Ui.SentenceTitle(tb);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLog.Write("ui", e.Exception);
        MessageBox.Show(Tr("Beklenmeyen bir hata oluştu:\n\n") + e.Exception.Message,
            "PC Asistan", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
