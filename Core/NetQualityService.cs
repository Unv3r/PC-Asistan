using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;

namespace PCAsistan.Core;

/// <summary>One minute of background measurements.</summary>
public record NetMinute(DateTime Time, int Sent, int Lost, double AvgMs, double MaxMs, int GwLost);

/// <summary>Why a drop happened: the router was still reachable (line/provider), it wasn't (Wi-Fi / home network),
/// or the PC had no connection at all.</summary>
public enum OutageCause { Provider, HomeNetwork, NoConnection }

public record NetOutage(DateTime Start, double Seconds, OutageCause Cause)
{
    public string CauseText => Cause switch
    {
        OutageCause.Provider => Tr("Hat / operatör (modem çalışıyordu)"),
        OutageCause.HomeNetwork => Tr("Wi-Fi / modem (modeme ulaşılamadı)"),
        _ => Tr("Bilgisayar ağa bağlı değildi")
    };
    public string StartText => Start.ToString("dd MMM ddd HH:mm:ss", Loc.Culture);
    public string LengthText => Seconds < 60 ? Trf("{0:0} sn", Seconds) : Seconds < 3600 ? Trf("{0:0} dk {1:0} sn", Math.Floor(Seconds / 60), Seconds % 60) : Trf("{0:0.#} saat", Seconds / 3600);
}

public record SpeedRecord(DateTime Time, double Down, double Up, double Ping, string Link)
{
    public string TimeText => Time.ToString("dd MMM ddd HH:mm", Loc.Culture);
    public string DownText => $"{Down:0.#} Mbps";
    public string UpText => $"{Up:0.#} Mbps";
    public string PingText => $"{Ping:0} ms";
}

/// <summary>
/// Pings the internet every 10 seconds in the background and keeps per-minute latency/loss plus every drop,
/// so the user can see when the connection is bad (and show it to the provider). Stays on this PC; kept 90 days.
/// </summary>
public static class NetQualityService
{
    public static string Dir => Path.Combine(History.Dir, "netq");
    private const int IntervalSec = 10;
    private static System.Threading.Timer? _timer;
    private static readonly object Gate = new();
    private static readonly IPAddress A = IPAddress.Parse("1.1.1.1"), B = IPAddress.Parse("8.8.8.8");

    // current minute
    private static DateTime _minute;
    private static int _sent, _lost, _gwLost;
    private static double _sum, _max;
    // drop tracking
    private static DateTime? _outStart;
    private static int _outFails;
    private static readonly int[] _causeVotes = new int[3];
    private static DateTime _lastTick = DateTime.MinValue, _graceUntil = DateTime.MinValue;
    private static bool _offline;

    public static event Action? Changed;
    public static bool Running => _timer != null;

    public static void Start()
    {
        if (_timer != null || !AppSettings.Current.NetHistoryEnabled) return;
        _graceUntil = DateTime.Now.AddSeconds(60);   // the network may still be coming up after start/login
        _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(IntervalSec));
        Task.Run(Prune);
    }

    public static void Stop()
    {
        _timer?.Dispose(); _timer = null;
        lock (Gate) Flush();
    }

    private static void Tick()
    {
        var now = DateTime.Now;
        // A long gap means the PC slept: give the network a minute to come back before counting drops
        if (_lastTick != DateTime.MinValue && (now - _lastTick).TotalSeconds > IntervalSec * 3) _graceUntil = now.AddSeconds(60);
        _lastTick = now;

        var gw = NetHealthService.Gateway();
        double? ms = gw == null ? null : Ping(A) ?? Ping(B);
        bool gwOk = gw != null && (ms != null || Ping(gw) != null);

        lock (Gate)
        {
            var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
            if (minute != _minute) { Flush(); _minute = minute; }
            if (now < _graceUntil && ms == null) return;   // ignore start-up/wake-up blips
            // No network at all for a long time = Wi-Fi turned off / away from home, not a drop: close it and stop counting
            if (gw == null && (_offline || _outStart is DateTime os && (now - os).TotalMinutes > 5))
            {
                if (!_offline && _outStart is DateTime s0)
                {
                    Append("outages.csv", $"{s0:yyyy-MM-ddTHH:mm:ss},{(now - s0).TotalSeconds.ToString("0", CultureInfo.InvariantCulture)},{(int)OutageCause.NoConnection}");
                    _outStart = null; _outFails = 0; Array.Clear(_causeVotes);
                    Changed?.Invoke();
                }
                _offline = true;
                return;
            }
            if (gw != null && _offline) { _offline = false; _graceUntil = now.AddSeconds(30); if (ms == null) return; }
            _sent++;
            if (ms is double m) { _sum += m; _max = Math.Max(_max, m); }
            else _lost++;
            if (!gwOk) _gwLost++;

            if (ms == null)
            {
                _outStart ??= now;
                _outFails++;
                _causeVotes[(int)(gw == null ? OutageCause.NoConnection : gwOk ? OutageCause.Provider : OutageCause.HomeNetwork)]++;
            }
            else if (_outStart is DateTime start)
            {
                // two misses in a row (≈20 s) is a drop; a single lost ping is just noise
                if (_outFails >= 2)
                {
                    var cause = (OutageCause)Array.IndexOf(_causeVotes, _causeVotes.Max());
                    Append("outages.csv", $"{start:yyyy-MM-ddTHH:mm:ss},{(now - start).TotalSeconds.ToString("0", CultureInfo.InvariantCulture)},{(int)cause}");
                    Changed?.Invoke();
                }
                _outStart = null; _outFails = 0; Array.Clear(_causeVotes);
            }
        }
    }

    private static double? Ping(IPAddress ip)
    {
        try
        {
            using var p = new Ping();
            var r = p.Send(ip, 2000);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }

    private static void Flush()
    {
        if (_sent == 0) return;
        int ok = _sent - _lost;
        var avg = ok > 0 ? _sum / ok : 0;
        Append($"{_minute:yyyy-MM-dd}.csv", string.Join(",", _minute.ToString("HH:mm"), _sent, _lost,
            avg.ToString("0.#", CultureInfo.InvariantCulture), _max.ToString("0", CultureInfo.InvariantCulture), _gwLost));
        _sent = _lost = _gwLost = 0; _sum = _max = 0;
        Changed?.Invoke();
    }

    private static void Append(string file, string line)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, file), line + "\n");
        }
        catch { }
    }

    private static void Prune()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Dir, "20*.csv"))
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", null, DateTimeStyles.None, out var d) && d < DateTime.Today.AddDays(-90))
                    File.Delete(f);
        }
        catch { }
    }

    public static void AddSpeed(double down, double up, double ping, string link) =>
        Append("speedtests.csv", string.Join(",", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), down.ToString("0.##", CultureInfo.InvariantCulture),
            up.ToString("0.##", CultureInfo.InvariantCulture), ping.ToString("0", CultureInfo.InvariantCulture), link.Replace(",", " ")));

    // ---------------- reading ----------------
    public static List<NetMinute> Minutes(DateTime from, DateTime to)
    {
        var list = new List<NetMinute>();
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
        {
            var f = Path.Combine(Dir, $"{d:yyyy-MM-dd}.csv");
            if (!File.Exists(f)) continue;
            try
            {
                foreach (var line in File.ReadAllLines(f))
                {
                    var p = line.Split(',');
                    if (p.Length < 6 || !TimeSpan.TryParse(p[0], CultureInfo.InvariantCulture, out var t)) continue;
                    var time = d + t;
                    if (time < from || time > to) continue;
                    list.Add(new NetMinute(time, int.Parse(p[1]), int.Parse(p[2]), double.Parse(p[3], CultureInfo.InvariantCulture),
                        double.Parse(p[4], CultureInfo.InvariantCulture), int.Parse(p[5])));
                }
            }
            catch { }
        }
        // include the minute being measured now
        lock (Gate)
            if (_sent > 0 && _minute >= from)
                list.Add(new NetMinute(_minute, _sent, _lost, _sent > _lost ? _sum / (_sent - _lost) : 0, _max, _gwLost));
        return list;
    }

    public static List<NetOutage> Outages(DateTime from)
    {
        var list = new List<NetOutage>();
        var f = Path.Combine(Dir, "outages.csv");
        if (File.Exists(f))
            try
            {
                foreach (var line in File.ReadAllLines(f))
                {
                    var p = line.Split(',');
                    if (p.Length < 3 || !DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var s) || s < from) continue;
                    list.Add(new NetOutage(s, double.Parse(p[1], CultureInfo.InvariantCulture), (OutageCause)int.Parse(p[2])));
                }
            }
            catch { }
        lock (Gate)
            if (_outStart is DateTime st && _outFails >= 2)
                list.Add(new NetOutage(st, (DateTime.Now - st).TotalSeconds, (OutageCause)Array.IndexOf(_causeVotes, _causeVotes.Max())));
        return list.OrderByDescending(o => o.Start).ToList();
    }

    public static List<SpeedRecord> Speeds()
    {
        var list = new List<SpeedRecord>();
        var f = Path.Combine(Dir, "speedtests.csv");
        if (!File.Exists(f)) return list;
        try
        {
            foreach (var line in File.ReadAllLines(f))
            {
                var p = line.Split(',');
                if (p.Length < 4 || !DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) continue;
                list.Add(new SpeedRecord(t, double.Parse(p[1], CultureInfo.InvariantCulture), double.Parse(p[2], CultureInfo.InvariantCulture),
                    double.Parse(p[3], CultureInfo.InvariantCulture), p.Length > 4 ? p[4] : ""));
            }
        }
        catch { }
        return list;
    }
}
