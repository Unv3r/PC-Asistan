using System.Diagnostics;
using Forms = System.Windows.Forms;

namespace PCAsistan.Core;

/// <summary>
/// Otomatik güç profilleri: kurallara (program açık, pille/prizde, saat aralığı) göre güç modunu değiştirir.
/// Hiçbir kural geçerli değilse kullanıcının kendi seçtiği moda döner. Oyun modu açıkken karışmaz.
/// </summary>
public static class ProfileService
{
    private static System.Windows.Threading.DispatcherTimer? _timer;
    private static PowerMode? _applied;
    private static PowerMode? _baseline;
    public static string? ActiveRule { get; private set; }
    public static Action<string, string>? Notify;

    public static readonly (string key, string text)[] Conditions =
    {
        ("app", Tr("Şu program açıksa")), ("battery", Tr("Pille çalışırken")), ("ac", Tr("Prize takılıyken")), ("time", Tr("Şu saatler arasında"))
    };

    public static void Start()
    {
        if (_timer != null) return;
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += async (_, _) => await Tick();
        _timer.Start();
    }

    public static string Describe(ProfileRule r) => r.Condition switch
    {
        "app" => Trf("{0} açıksa", r.Value),
        "battery" => Tr("pille çalışırken"),
        "ac" => "prizdeyken",
        "time" => Trf("{0} arası", r.Value),
        _ => r.Condition
    } + " → " + PowerService.ModeName((PowerMode)r.Mode);

    private static bool _busy;
    private static async Task Tick()
    {
        var s = AppSettings.Current;
        if (_busy) return;
        if (!s.ProfilesEnabled || GameModeService.ActiveGame != null)
        {
            if (!s.ProfilesEnabled && _applied != null) await Restore();
            return;
        }
        _busy = true;
        try
        {
            var rules = s.Profiles.Where(r => r.Enabled).ToList();
            HashSet<string>? procs = null;
            if (rules.Any(r => r.Condition == "app"))
                procs = await Task.Run(() => Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } finally { p.Dispose(); } }).ToHashSet(StringComparer.OrdinalIgnoreCase));
            bool ac = Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Online;
            var match = rules.FirstOrDefault(r => Matches(r, procs, ac));
            if (match == null) { if (_applied != null) await Restore(); return; }
            var want = (PowerMode)match.Mode;
            if (_applied == want) return;
            _baseline ??= await Task.Run(PowerService.CurrentMode);
            var err = await Task.Run(() => PowerService.SetMode(want));
            if (err == null)
            {
                _applied = want;
                ActiveRule = Describe(match);
                Notify?.Invoke(Tr("Güç modu: ") + PowerService.ModeName(want), Tr("Otomatik profil: ") + ActiveRule);
            }
        }
        catch { }
        finally { _busy = false; }
    }

    private static async Task Restore()
    {
        if (_baseline is PowerMode b) await Task.Run(() => PowerService.SetMode(b));
        _applied = null; _baseline = null; ActiveRule = null;
    }

    private static bool Matches(ProfileRule r, HashSet<string>? procs, bool ac)
    {
        switch (r.Condition)
        {
            case "app":
                var name = r.Value.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                return name != "" && procs != null && procs.Contains(name);
            case "battery": return !ac;
            case "ac": return ac;
            case "time":
                var p = r.Value.Split('-', StringSplitOptions.TrimEntries);
                if (p.Length != 2 || !TimeSpan.TryParse(p[0], out var a) || !TimeSpan.TryParse(p[1], out var b)) return false;
                var now = DateTime.Now.TimeOfDay;
                return a <= b ? now >= a && now < b : now >= a || now < b;
        }
        return false;
    }
}
