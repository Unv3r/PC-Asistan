using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PCAsistan.Core;

public class DayUsage
{
    public DateTime Date { get; set; }
    /// <summary>Uygulama adı → saniye</summary>
    public Dictionary<string, int> Apps { get; set; } = new();
    /// <summary>Saat (0–23) → saniye</summary>
    public int[] Hours { get; set; } = new int[24];
    /// <summary>Uygulama adı → exe yolu</summary>
    public Dictionary<string, string> Paths { get; set; } = new();
    public int Total => Apps.Values.Sum();
}

/// <summary>
/// Ön plandaki pencereyi birkaç saniyede bir yoklayarak hangi programın ne kadar kullanıldığını kaydeder.
/// Bilgisayar 5 dakikadan uzun süre kullanılmazsa (klavye/fare yok) süre sayılmaz. Veriler yalnızca bu bilgisayarda tutulur.
/// </summary>
public static class ScreenTimeService
{
    private static readonly string Dir = Path.Combine(History.Dir, "usage");
    private const int IntervalSec = 5;
    private static System.Threading.Timer? _timer;
    private static DayUsage? _today;
    private static DateTime _lastSave = DateTime.MinValue;
    private static readonly object Gate = new();
    private static readonly ConcurrentDictionary<int, (string name, string path)> _procs = new();

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    public static bool Running => _timer != null;

    public static void Start()
    {
        if (_timer != null || !AppSettings.Current.ScreenTimeEnabled) return;
        _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(IntervalSec), TimeSpan.FromSeconds(IntervalSec));
    }

    public static void Stop()
    {
        _timer?.Dispose(); _timer = null;
        Save();
    }

    public static double IdleSeconds()
    {
        var i = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref i)) return 0;
        return unchecked((uint)Environment.TickCount - i.dwTime) / 1000.0;
    }

    /// <summary>Video izlerken klavye/fare kullanılmasa da süre sayılsın diye bu programlarda boşta kalma süresi uzun tutulur.</summary>
    private static readonly HashSet<string> MediaApps = new(StringComparer.OrdinalIgnoreCase)
        { "vlc", "mpc-hc64", "mpc-be64", "potplayermini64", "Video.UI", "Microsoft.Media.Player", "netflix", "PotPlayer", "mpv" };

    private static void Tick()
    {
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return;
            GetWindowThreadProcessId(h, out int pid);
            if (pid <= 0) return;
            var (name, path) = _procs.GetOrAdd(pid, Describe);
            if (name == "" ) return;
            double idle = IdleSeconds();
            bool media = MediaApps.Contains(Path.GetFileNameWithoutExtension(path)) || name.Contains("YouTube", StringComparison.OrdinalIgnoreCase);
            if (idle > (media ? 3 * 3600 : 300)) return;

            var now = DateTime.Now;
            lock (Gate)
            {
                if (_today == null || _today.Date != now.Date)
                {
                    if (_today != null) SaveUnlocked();
                    _today = Load(now.Date);
                }
                _today.Apps[name] = _today.Apps.GetValueOrDefault(name) + IntervalSec;
                _today.Hours[now.Hour] += IntervalSec;
                if (path != "") _today.Paths[name] = path;
                if ((now - _lastSave).TotalSeconds >= 60) SaveUnlocked();
            }
            if (_procs.Count > 500) _procs.Clear();
        }
        catch { }
    }

    private static (string, string) Describe(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            var pname = p.ProcessName;
            if (pname is "LockApp" or "ShellExperienceHost" or "SearchHost" or "StartMenuExperienceHost" or "ShellHost") return ("", "");
            string path = "";
            try { path = p.MainModule?.FileName ?? ""; } catch { }
            string name = pname;
            if (path != "")
            {
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(path);
                    var d = vi.FileDescription?.Trim();
                    if (!string.IsNullOrEmpty(d) && d.Length < 60) name = d;
                    else if (!string.IsNullOrEmpty(vi.ProductName)) name = vi.ProductName.Trim();
                }
                catch { }
            }
            if (pname.Equals("explorer", StringComparison.OrdinalIgnoreCase)) name = Tr("Dosya Gezgini / Masaüstü");
            return (name, path);
        }
        catch { return ("", ""); }
    }

    private static string FileFor(DateTime d) => Path.Combine(Dir, d.ToString("yyyy-MM-dd") + ".json");

    public static DayUsage Load(DateTime date)
    {
        lock (Gate)
        {
            if (_today != null && _today.Date == date.Date) return Clone(_today);
        }
        try
        {
            var u = JsonSerializer.Deserialize<DayUsage>(File.ReadAllText(FileFor(date)));
            if (u != null) { if (u.Hours.Length != 24) u.Hours = new int[24]; return u; }
        }
        catch { }
        return new DayUsage { Date = date.Date };
    }

    private static DayUsage Clone(DayUsage d) => new()
    {
        Date = d.Date, Apps = new(d.Apps), Hours = (int[])d.Hours.Clone(), Paths = new(d.Paths)
    };

    public static List<DayUsage> LoadRange(DateTime from, DateTime to)
    {
        var list = new List<DayUsage>();
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1)) list.Add(Load(d));
        return list;
    }

    public static DateTime? FirstDay()
    {
        try
        {
            var f = Directory.EnumerateFiles(Dir, "*.json").Select(Path.GetFileNameWithoutExtension).Order().FirstOrDefault();
            return f != null && DateTime.TryParse(f, out var d) ? d : null;
        }
        catch { return null; }
    }

    public static void Save() { lock (Gate) SaveUnlocked(); }

    private static void SaveUnlocked()
    {
        if (_today == null) return;
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FileFor(_today.Date), JsonSerializer.Serialize(_today));
            _lastSave = DateTime.Now;
        }
        catch { }
    }

    public static void DeleteAll()
    {
        lock (Gate)
        {
            _today = null;
            try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
        }
    }
}
