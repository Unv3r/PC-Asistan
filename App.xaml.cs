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
        base.OnStartup(e);
        // Güncelleme sırasında kenara alınan eski sürümü temizle
        try
        {
            foreach (var f in System.IO.Directory.GetFiles(AppContext.BaseDirectory, "PCAsistan.eski*.exe"))
                try { System.IO.File.Delete(f); } catch { }   // hâlâ çalışan bir kopya kullanıyorsa sonraki açılışa kalır
        }
        catch { }
        var args = e.Args.Select(a => a.ToLowerInvariant()).ToHashSet();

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
                while (_showEvent.WaitOne()) Dispatcher.Invoke(ShowMain);
            }) { IsBackground = true };
            listener.Start();
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Tray = new Tray(ShowMain, QuickClean, ExitApp);

        // Arka plan servisleri
        Core.Tray.OverlayToggle = PCAsistan.Views.OverlayWindow.Toggle;
        Core.Tray.OverlayVisible = () => PCAsistan.Views.OverlayWindow.IsShown;
        GameModeService.Notify = (t, m) => Tray?.Notify(t, m);
        GameModeService.ShowOverlay = PCAsistan.Views.OverlayWindow.ShowOverlay;
        GameModeService.HideOverlay = () => { if (!AppSettings.Current.OverlayVisible) PCAsistan.Views.OverlayWindow.HideOverlay(); };
        GameModeService.Start();
        ScreenTimeService.Start();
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
    }

    public void ShowMain()
    {
        _main ??= new MainWindow();
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    private async void QuickClean()
    {
        Tray?.Notify("Hızlı temizlik", "Geçici dosyalar ve önbellekler temizleniyor…");
        long freed = await Task.Run(Autostart.RunSafeClean);
        Tray?.Notify("Temizlik tamamlandı", $"{Fmt.Bytes(freed)} alan boşaltıldı.");
    }

    public void ExitApp()
    {
        Exiting = true;
        Tray?.Dispose();
        NetworkMonitor.Stop();
        FpsMonitor.Stop();
        ScreenTimeService.Stop();
        DiskWatchService.Stop();
        RemoteService.Stop();
        Shutdown();
    }

    private async void RunAutoCleanAndExit()
    {
        long freed = 0;
        try { freed = await Task.Run(Autostart.RunSafeClean); } catch { }
        using var tray = new Tray(() => { }, () => { }, () => { });
        tray.Notify("PC Asistan · Haftalık temizlik", $"{Fmt.Bytes(freed)} alan boşaltıldı.");
        if (AppSettings.Current.NtfyClean && NotifyService.Configured)
            await NotifyService.SendAsync("Haftalık temizlik yapıldı", $"{Fmt.Bytes(freed)} alan boşaltıldı.", 2, "broom");
        await Task.Delay(9000);
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Tray?.Dispose();
        NetworkMonitor.Stop();
        FpsMonitor.Stop();
        ScreenTimeService.Stop();
        DiskWatchService.Stop();
        RemoteService.Stop();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("Beklenmeyen bir hata oluştu:\n\n" + e.Exception.Message,
            "PC Asistan", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
