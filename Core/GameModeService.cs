using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace PCAsistan.Core;

/// <summary>
/// Oyun modu: kütüphanedeki bir oyun ön plana geldiğinde güç modunu Performans'a alır, seçilen arka plan
/// programlarını kapatır ve (istenirse) izleme penceresini açar; oyun kapanınca her şeyi eski haline getirir.
/// </summary>
public static class GameModeService
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

    private static System.Windows.Threading.DispatcherTimer? _timer;
    private static List<(string dir, string name)> _games = new();
    private static DateTime _gamesLoaded = DateTime.MinValue;
    private static Process? _game;
    private static string _gameName = "";
    private static PowerMode? _prevMode;
    private static readonly List<string> _closed = new();
    private static bool _overlayByUs;

    public static Action<string, string>? Notify;
    public static Action? ShowOverlay, HideOverlay;
    public static string? ActiveGame => _game == null ? null : _gameName;

    public static void Start()
    {
        if (_timer != null) return;
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _timer.Tick += async (_, _) => await TickAsync();
        _timer.Start();
    }

    private static async Task TickAsync()
    {
        var s = AppSettings.Current;
        if (_game != null)
        {
            bool exited;
            try { exited = _game.HasExited; } catch { exited = true; }
            if (exited) await EndAsync();
            return;
        }
        if (!s.GameModeEnabled) return;

        if ((DateTime.Now - _gamesLoaded).TotalHours > 1)
        {
            _gamesLoaded = DateTime.Now;
            _games = await Task.Run(() =>
            {
                try { return GamesService.Find().Where(g => Directory.Exists(g.InstallDir)).Select(g => (Path.TrimEndingDirectorySeparator(g.InstallDir) + "\\", g.Name)).ToList(); }
                catch { return new List<(string, string)>(); }
            });
        }
        if (_games.Count == 0) return;

        GetWindowThreadProcessId(GetForegroundWindow(), out int pid);
        if (pid <= 0) return;
        try
        {
            var p = Process.GetProcessById(pid);
            string path;
            try { path = p.MainModule?.FileName ?? ""; } catch { return; }
            var match = _games.FirstOrDefault(g => path.StartsWith(g.dir, StringComparison.OrdinalIgnoreCase));
            if (match.dir == null) return;
            _game = p; _gameName = match.name;
            await BeginAsync();
        }
        catch { }
    }

    private static async Task BeginAsync()
    {
        var s = AppSettings.Current;
        var done = new List<string>();
        if (s.GameModePerformance)
        {
            _prevMode = PowerService.CurrentMode();
            if (_prevMode != PowerMode.Performance)
            {
                await Task.Run(() => PowerService.SetMode(PowerMode.Performance));
                done.Add(Tr("güç modu Performans"));
            }
            else _prevMode = null;
        }
        _closed.Clear();
        foreach (var exe in s.GameModeCloseApps)
        {
            var name = Path.GetFileNameWithoutExtension(exe);
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    string path = "";
                    try { path = p.MainModule?.FileName ?? ""; } catch { }
                    if (path != "" && !path.Equals(exe, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!p.CloseMainWindow() || !p.WaitForExit(4000)) p.Kill();
                    if (!_closed.Contains(exe, StringComparer.OrdinalIgnoreCase)) _closed.Add(exe);
                }
                catch { }
            }
        }
        if (_closed.Count > 0) done.Add(Trf("{0} program kapatıldı", _closed.Count));
        if (s.GameModeShowOverlay && ShowOverlay != null)
        {
            _overlayByUs = true;
            ShowOverlay();
            done.Add(Tr("izleme penceresi açıldı"));
        }
        Notify?.Invoke(Trf("Oyun modu: {0}", _gameName), done.Count == 0 ? Tr("Oyun algılandı.") : string.Join(", ", done) + ".");
    }

    private static async Task EndAsync()
    {
        var name = _gameName;
        _game = null;
        if (_prevMode is PowerMode m) await Task.Run(() => PowerService.SetMode(m));
        _prevMode = null;
        foreach (var exe in _closed)
        {
            try { if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! }); }
            catch { }
        }
        int reopened = _closed.Count;
        _closed.Clear();
        if (_overlayByUs) { HideOverlay?.Invoke(); _overlayByUs = false; }
        Notify?.Invoke(Tr("Oyun modu kapandı"), Trf("{0} kapandı; ayarlar eski haline getirildi", name) + (reopened > 0 ? Trf(", {0} program yeniden açıldı.", reopened) : "."));
    }
}
