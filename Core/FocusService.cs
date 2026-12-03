using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace PCAsistan.Core;

/// <summary>
/// Mola hatırlatıcı: aralıksız klavye/fare kullanımında mola ve 20-20-20 göz kuralı hatırlatması.
/// Tam ekran oyun/sunum sırasında rahatsız etmez.
/// </summary>
public static class WellbeingService
{
    private static System.Windows.Threading.DispatcherTimer? _timer;
    private static DateTime _activeSince = DateTime.Now, _lastBreakNote = DateTime.MinValue, _lastEye = DateTime.Now;
    public static Action<string, string>? Notify;

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>Tam ekran uygulama, sunum ya da "rahatsız etme" durumu.</summary>
    public static bool Busy()
    {
        try { return SHQueryUserNotificationState(out var s) == 0 && s is 2 or 3 or 4 || GameModeService.ActiveGame != null; }
        catch { return false; }
    }

    public static TimeSpan ActiveFor => DateTime.Now - _activeSince;

    public static void Start()
    {
        if (_timer != null) return;
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private static void Tick()
    {
        var s = AppSettings.Current;
        double idle = ScreenTimeService.IdleSeconds();
        var now = DateTime.Now;
        if (idle >= 300) { _activeSince = now; _lastEye = now; return; }   // 5 dk ara = mola verilmiş
        if (Busy()) return;
        if (s.BreakEnabled && ActiveFor.TotalMinutes >= s.BreakMinutes && (now - _lastBreakNote).TotalMinutes >= 15)
        {
            _lastBreakNote = now;
            Notify?.Invoke(Tr("Mola zamanı ☕"), Trf("{0} dakikadır aralıksız bilgisayar başındasın. 5 dakika kalkıp gerin, biraz su iç.", (int)ActiveFor.TotalMinutes));
        }
        else if (s.EyeRuleEnabled && (now - _lastEye).TotalMinutes >= 20)
        {
            _lastEye = now;
            Notify?.Invoke(Tr("Gözlerini dinlendir 👀"), Tr("20 saniye boyunca 6 metre uzaktaki bir şeye bak (20-20-20 kuralı)."));
        }
    }
}

/// <summary>
/// Odak modu: belirlenen süre boyunca seçilen programları açılır açılmaz kapatır;
/// yönetici olarak çalışıyorsa seçilen siteleri hosts dosyasıyla engeller.
/// </summary>
public static class FocusService
{
    private const string Begin = "# PC Asistan odak modu - baslangic";
    private const string End = "# PC Asistan odak modu - bitis";
    private static readonly string Hosts = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
    private static System.Windows.Threading.DispatcherTimer? _timer;
    private static readonly HashSet<string> _notified = new(StringComparer.OrdinalIgnoreCase);
    public static Action<string, string>? Notify;
    public static event Action? Changed;

    public static bool Active => AppSettings.Current.FocusUntil is DateTime u && u > DateTime.Now;
    public static TimeSpan Remaining => Active ? AppSettings.Current.FocusUntil!.Value - DateTime.Now : TimeSpan.Zero;

    /// <summary>Uygulama açılışında: süresi dolmuş odak modundan kalan site engelini temizler.</summary>
    public static void Init()
    {
        var s = AppSettings.Current;
        if (!Active && s.FocusUntil != null) { s.FocusUntil = null; s.Save(); }
        if (!Active && s.FocusHostsApplied && Sys.IsAdmin) RemoveHosts();
        if (Active) StartTimer();
    }

    /// <summary>Önceki bir odak modundan kalmış ve kaldırılamamış site engeli var mı?</summary>
    public static bool StaleHostsBlock => !Active && AppSettings.Current.FocusHostsApplied;

    public static string? StartFocus(int minutes)
    {
        var s = AppSettings.Current;
        if (s.FocusApps.Count == 0 && s.FocusSites.Count == 0) return Tr("Engellenecek program ya da site seçmedin.");
        s.FocusUntil = DateTime.Now.AddMinutes(minutes);
        s.FocusMinutes = minutes;
        s.Save();
        _notified.Clear();
        string? warn = null;
        if (s.FocusSites.Count > 0)
        {
            if (Sys.IsAdmin) warn = ApplyHosts(s.FocusSites);
            else warn = Tr("Siteleri engellemek için yönetici izni gerekir; şimdilik yalnızca programlar engelleniyor.");
        }
        StartTimer();
        Enforce();
        ActionLog.Add(ActionKind.Other, Trf("Odak modu başladı ({0} dk)", minutes), string.Join(", ", s.FocusApps.Concat(s.FocusSites)));
        Changed?.Invoke();
        return warn;
    }

    public static void StopFocus(bool finished = false)
    {
        var s = AppSettings.Current;
        s.FocusUntil = null; s.Save();
        if (s.FocusHostsApplied && Sys.IsAdmin) RemoveHosts();
        _timer?.Stop();
        if (finished) Notify?.Invoke(Tr("Odak modu bitti 🎉"), Tr("Tebrikler! Engellenen programlar ve siteler yeniden kullanılabilir."));
        Changed?.Invoke();
    }

    private static void StartTimer()
    {
        if (_timer == null)
        {
            _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += (_, _) =>
            {
                if (!Active) { StopFocus(finished: true); return; }
                Enforce();
            };
        }
        _timer.Start();
    }

    private static void Enforce()
    {
        var apps = AppSettings.Current.FocusApps;
        if (apps.Count == 0) return;
        foreach (var name in apps)
        {
            var n = Path.GetFileNameWithoutExtension(name);
            Process[] ps;
            try { ps = Process.GetProcessesByName(n); } catch { continue; }
            foreach (var p in ps)
            {
                try
                {
                    if (!p.CloseMainWindow() || !p.WaitForExit(1500)) p.Kill(true);
                    if (_notified.Add(n))
                        Notify?.Invoke(Tr("Odak modu"), Trf("{0} kapatıldı. Kalan süre: {1} dakika.", n, (int)Remaining.TotalMinutes));
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
    }

    private static string? ApplyHosts(List<string> sites)
    {
        try
        {
            RemoveHosts();
            var lines = new List<string> { "", Begin };
            foreach (var raw in sites)
            {
                var d = raw.Trim().ToLowerInvariant().Replace("https://", "").Replace("http://", "").TrimEnd('/');
                if (d.StartsWith("www.")) d = d[4..];
                if (d == "" || d.Contains(' ') || d.Contains('/')) continue;
                lines.Add($"0.0.0.0 {d}"); lines.Add($"0.0.0.0 www.{d}"); lines.Add($"0.0.0.0 m.{d}");
            }
            lines.Add(End);
            File.AppendAllLines(Hosts, lines);
            var s = AppSettings.Current; s.FocusHostsApplied = true; s.Save();
            Shell.Run("ipconfig.exe", "/flushdns", null, 10_000);
            return null;
        }
        catch (Exception ex) { return Tr("Siteler engellenemedi: ") + ex.Message; }
    }

    public static void RemoveHosts()
    {
        try
        {
            var lines = File.ReadAllLines(Hosts).ToList();
            int a = lines.IndexOf(Begin), b = lines.IndexOf(End);
            if (a >= 0 && b > a)
            {
                lines.RemoveRange(a, b - a + 1);
                while (lines.Count > 0 && lines[^1].Trim() == "") lines.RemoveAt(lines.Count - 1);
                File.WriteAllLines(Hosts, lines);
                Shell.Run("ipconfig.exe", "/flushdns", null, 10_000);
            }
            var s = AppSettings.Current; s.FocusHostsApplied = false; s.Save();
        }
        catch { }
    }
}
