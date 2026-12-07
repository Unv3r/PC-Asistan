using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace PCAsistan.Core;

/// <summary>Live load right now.</summary>
public record PerfNow(double Cpu, double Ram, double Disk, double CpuPerf, double? Temp, long RamTotal, long RamAvail, double Commit);

/// <summary>A program's share of CPU, memory or disk in a short window (processes with the same name summed).</summary>
public record ProcUse(string Name, string Title, double Cpu, long Memory, double DiskBytesPerSec, List<int> Pids);

/// <summary>One minute of background performance measurements.</summary>
public record PerfMinute(DateTime Time, double Cpu, double CpuMax, double Ram, double Disk, double? Temp, string TopCpu, double TopCpuPct, string TopMem, long TopMemBytes)
{
    public bool Heavy => Cpu >= 85 || Ram >= 90 || Disk >= 90;
}

/// <summary>Consecutive heavy minutes merged into one "struggled" period.</summary>
public record PerfStruggle(DateTime Start, DateTime End, string What, string Culprit)
{
    public string StartText => Start.ToString("dd MMM ddd HH:mm", Loc.Culture);
    public string LengthText
    {
        get
        {
            var m = (End - Start).TotalMinutes + 1;
            return m < 60 ? Trf("{0:0} dk", m) : Trf("{0:0.#} saat", m / 60);
        }
    }
}

/// <summary>
/// CPU / memory / disk / temperature measurements: a live reading for the troubleshooter and gauges, and a background
/// recorder (every 15 s, kept per minute for 90 days) so the user can see when and why the PC struggled.
/// </summary>
public static class PerfService
{
    // ---------------- PDH (the counters Task Manager uses) ----------------
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string? src, IntPtr user, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr c, uint fmt, IntPtr type, out PdhValue v);
    [StructLayout(LayoutKind.Sequential)] private struct PdhValue { public uint Status; public uint Pad; public double Value; }
    private const uint PdhDouble = 0x200, PdhNoCap100 = 0x8000;

    private sealed class Counters
    {
        private readonly IntPtr _q, _cpu, _disk, _perf, _commit;
        public Counters()
        {
            PdhOpenQuery(null, IntPtr.Zero, out _q);
            PdhAddEnglishCounter(_q, @"\Processor Information(_Total)\% Processor Utility", IntPtr.Zero, out _cpu);
            PdhAddEnglishCounter(_q, @"\PhysicalDisk(_Total)\% Idle Time", IntPtr.Zero, out _disk);
            PdhAddEnglishCounter(_q, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _perf);
            PdhAddEnglishCounter(_q, @"\Memory\% Committed Bytes In Use", IntPtr.Zero, out _commit);
            PdhCollectQueryData(_q);
        }
        private static double? Get(IntPtr c) =>
            c != IntPtr.Zero && PdhGetFormattedCounterValue(c, PdhDouble | PdhNoCap100, IntPtr.Zero, out var v) == 0 && v.Status <= 1 ? v.Value : null;
        public (double cpu, double disk, double perf, double commit) Read()
        {
            PdhCollectQueryData(_q);
            double cpu = Get(_cpu) ?? SystemInfo.CpuPercent();
            // Idle time of several disks summed in _Total can go above 100; the busiest-disk view is what matters
            double idle = Get(_disk) ?? 100;
            return (Math.Clamp(cpu, 0, 100), Math.Clamp(100 - idle, 0, 100), Get(_perf) ?? 100, Get(_commit) ?? 0);
        }
    }

    private static readonly object CounterGate = new();
    private static Counters? _counters;

    private static (double cpu, double disk, double perf, double commit) ReadCounters()
    {
        lock (CounterGate)
        {
            _counters ??= new Counters();
            return _counters.Read();
        }
    }

    // ---------------- temperature ----------------
    private static DateTime _tempAt = DateTime.MinValue;
    private static double? _temp;

    /// <summary>CPU temperature: Lenovo's own sensor when available (admin), else the hottest ACPI thermal zone. Cached 20 s.</summary>
    public static double? Temperature()
    {
        if ((DateTime.UtcNow - _tempAt).TotalSeconds < 20) return _temp;
        _tempAt = DateTime.UtcNow;
        double? t = null;
        try { if (PowerService.LenovoSensors().cpu is int lc) t = lc; } catch { }
        if (t == null)
            try
            {
                using var q = new ManagementObjectSearcher("SELECT HighPrecisionTemperature, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
                foreach (ManagementObject o in q.Get())
                {
                    double k = Convert.ToDouble(o["HighPrecisionTemperature"]) / 10.0;
                    if (k <= 0) k = Convert.ToDouble(o["Temperature"]);
                    double c = k - 273.15;
                    if (c > 5 && c < 125) t = Math.Max(t ?? 0, c);
                }
            }
            catch { }
        return _temp = t;
    }

    public static PerfNow Now()
    {
        var (cpu, disk, perf, commit) = ReadCounters();
        var (total, avail) = SystemInfo.Memory();
        double ram = total == 0 ? 0 : (total - avail) * 100.0 / total;
        return new PerfNow(cpu, ram, disk, perf, Temperature(), total, avail, commit);
    }

    // ---------------- processes ----------------
    [DllImport("kernel32.dll")] private static extern bool GetProcessIoCounters(IntPtr h, out IoCounters c);
    [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

    private record struct ProcSnap(int Pid, string Name, TimeSpan Cpu, long Mem, ulong Io);

    private static List<ProcSnap> Snap()
    {
        var list = new List<ProcSnap>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id is 0 or 4) continue;   // Idle, System
                TimeSpan cpu = TimeSpan.Zero; long mem = 0; ulong io = 0;
                try { cpu = p.TotalProcessorTime; } catch { }
                try { mem = p.WorkingSet64; } catch { }
                try { if (GetProcessIoCounters(p.Handle, out var c)) io = c.ReadBytes + c.WriteBytes; } catch { }
                list.Add(new ProcSnap(p.Id, p.ProcessName, cpu, mem, io));
            }
        }
        return list;
    }

    private static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"chrome" → "Google Chrome" (file description), cached.</summary>
    public static string Title(string name, int pid)
    {
        lock (Titles)
            if (Titles.TryGetValue(name, out var t)) return t;
        string title = Known(name) ?? name;
        if (Known(name) == null)
            try
            {
                using var p = Process.GetProcessById(pid);
                var d = p.MainModule?.FileVersionInfo.FileDescription?.Trim();
                if (!string.IsNullOrEmpty(d) && d.Length < 60) title = d;
            }
            catch { }
        lock (Titles) Titles[name] = title;
        return title;
    }

    private static string? Known(string name) => name.ToLowerInvariant() switch
    {
        "msmpeng" => Tr("Windows Defender (virüs taraması)"),
        "mpdefendercoreservice" => Tr("Windows Defender"),
        "tiworker" or "trustedinstaller" => Tr("Windows Update (güncelleme kuruluyor)"),
        "wuauserv" or "usocoreworker" or "musnotification" => Tr("Windows Update"),
        "searchindexer" or "searchprotocolhost" or "searchfilterhost" => Tr("Windows Arama dizini"),
        "compattelrunner" => Tr("Windows uyumluluk taraması"),
        "svchost" => Tr("Windows hizmetleri (svchost)"),
        "dwm" => Tr("Masaüstü pencere yöneticisi"),
        "explorer" => Tr("Windows Gezgini"),
        "memory compression" => Tr("Bellek sıkıştırma"),
        "audiodg" => Tr("Windows ses"),
        "system" or "registry" or "secure system" => Tr("Windows çekirdeği"),
        _ => null
    };

    /// <summary>Background Windows work that eats resources for a while and then stops by itself.</summary>
    public static bool IsWindowsBackground(string name) => name.ToLowerInvariant() is "msmpeng" or "mpdefendercoreservice" or "tiworker" or "trustedinstaller"
        or "usocoreworker" or "searchindexer" or "searchprotocolhost" or "searchfilterhost" or "compattelrunner" or "wuauserv";

    /// <summary>Processes that must not be closed from the troubleshooter.</summary>
    public static bool IsProtected(string name) => IsWindowsBackground(name) || name.ToLowerInvariant() is "svchost" or "dwm" or "csrss" or "wininit"
        or "winlogon" or "lsass" or "services" or "smss" or "explorer" or "memory compression" or "registry" or "system" or "audiodg" or "fontdrvhost"
        or "pcasistan" or "sihost" or "ctfmon" or "runtimebroker" or "startmenuexperiencehost" or "shellexperiencehost" or "searchhost" or "textinputhost";

    /// <summary>Measures programs over <paramref name="seconds"/> and the system counters every second in the same window.</summary>
    public static (List<ProcUse> procs, PerfNow avg, PerfNow peak) Measure(int seconds, CancellationToken ct = default)
    {
        var a = Snap();
        var sw = Stopwatch.StartNew();
        var samples = new List<PerfNow>();
        for (int i = 0; i < seconds && !ct.IsCancellationRequested; i++)
        {
            Thread.Sleep(1000);
            samples.Add(Now());
        }
        var b = Snap();
        double secs = Math.Max(0.5, sw.Elapsed.TotalSeconds);
        int cores = Environment.ProcessorCount;
        var before = a.ToDictionary(x => x.Pid);
        var rows = new List<(ProcSnap s, double cpu, double io)>();
        foreach (var s in b)
        {
            double cpu = 0, io = 0;
            if (before.TryGetValue(s.Pid, out var o) && o.Name == s.Name)
            {
                cpu = Math.Max(0, (s.Cpu - o.Cpu).TotalSeconds) / secs / cores * 100;
                io = s.Io >= o.Io ? (s.Io - o.Io) / secs : 0;
            }
            rows.Add((s, cpu, io));
        }
        var procs = rows.GroupBy(r => r.s.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProcUse(g.Key, Title(g.Key, g.First().s.Pid), Math.Min(100, g.Sum(x => x.cpu)), g.Sum(x => x.s.Mem), g.Sum(x => x.io), g.Select(x => x.s.Pid).ToList()))
            .ToList();
        var last = samples.Count > 0 ? samples[^1] : Now();
        PerfNow avg = samples.Count == 0 ? last : last with
        {
            Cpu = samples.Average(s => s.Cpu), Ram = samples.Average(s => s.Ram), Disk = samples.Average(s => s.Disk),
            CpuPerf = samples.Average(s => s.CpuPerf), Commit = samples.Average(s => s.Commit)
        };
        PerfNow peak = samples.Count == 0 ? last : last with { Cpu = samples.Max(s => s.Cpu), Ram = samples.Max(s => s.Ram), Disk = samples.Max(s => s.Disk) };
        return (procs, avg, peak);
    }

    // ---------------- background recorder ----------------
    public static string Dir => Path.Combine(History.Dir, "perf");
    private const int IntervalSec = 15;
    private static System.Threading.Timer? _timer;
    private static readonly object Gate = new();
    private static DateTime _minute;
    private static int _n;
    private static double _cpuSum, _cpuMax, _ramSum, _diskSum;
    private static double? _tempMax;
    private static readonly Dictionary<string, double> _cpuBy = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<int, ProcSnap>? _last;
    private static DateTime _lastAt;
    private static (string name, long mem) _topMem;

    public static event Action? Changed;
    public static bool Running => _timer != null;

    public static void Start()
    {
        if (_timer != null || !AppSettings.Current.PerfHistoryEnabled) return;
        _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(IntervalSec));
        Task.Run(Prune);
    }

    public static void Stop()
    {
        _timer?.Dispose(); _timer = null;
        lock (Gate) { Flush(); _last = null; }
    }

    private static bool _ticking;

    private static void Tick()
    {
        if (_ticking) return;
        _ticking = true;
        try
        {
            var now = DateTime.Now;
            var p = Now();
            var snap = Snap();
            lock (Gate)
            {
                var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
                if (minute != _minute)
                {
                    Flush();
                    // keep the daily disk-usage record (fill forecast) current even if the Overview is never opened
                    if (minute.Hour != _minute.Hour) try { History.Record(SystemInfo.Volumes()); } catch { }
                    _minute = minute;
                }
                // A long gap means the PC slept: CPU time deltas across it are meaningless
                bool fresh = _last != null && (now - _lastAt).TotalSeconds < IntervalSec * 3;
                if (fresh)
                {
                    double secs = (now - _lastAt).TotalSeconds;
                    int cores = Environment.ProcessorCount;
                    foreach (var s in snap)
                        if (_last!.TryGetValue(s.Pid, out var o) && o.Name == s.Name && s.Cpu > o.Cpu)
                        {
                            var key = Title(s.Name, s.Pid);
                            _cpuBy[key] = _cpuBy.GetValueOrDefault(key) + (s.Cpu - o.Cpu).TotalSeconds / secs / cores * 100;
                        }
                }
                _last = snap.GroupBy(s => s.Pid).ToDictionary(g => g.Key, g => g.First());
                _lastAt = now;
                _n++;
                _cpuSum += p.Cpu; _cpuMax = Math.Max(_cpuMax, p.Cpu);
                _ramSum += p.Ram; _diskSum += p.Disk;
                if (p.Temp is double t) _tempMax = Math.Max(_tempMax ?? 0, t);
                var mem = snap.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, pid: g.First().Pid, mem: g.Sum(x => x.Mem)))
                    .OrderByDescending(x => x.mem).FirstOrDefault();
                if (mem.mem > _topMem.mem) _topMem = (Title(mem.Key, mem.pid), mem.mem);
            }
        }
        catch { }
        finally { _ticking = false; }
    }

    private static string Clean(string s) => s.Replace(",", " ").Replace("\n", " ").Replace("\r", " ");

    private static void Flush()
    {
        if (_n == 0) return;
        var top = _cpuBy.OrderByDescending(x => x.Value).FirstOrDefault();
        // the per-program numbers are summed over the samples of this minute: average them
        int deltas = Math.Max(1, _n - 1);
        var ic = CultureInfo.InvariantCulture;
        var line = string.Join(",", _minute.ToString("HH:mm"), (_cpuSum / _n).ToString("0.#", ic), _cpuMax.ToString("0", ic),
            (_ramSum / _n).ToString("0.#", ic), (_diskSum / _n).ToString("0.#", ic), _tempMax?.ToString("0", ic) ?? "",
            Clean(top.Key ?? ""), (top.Value / deltas).ToString("0.#", ic), Clean(_topMem.name ?? ""), _topMem.mem.ToString(ic));
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, $"{_minute:yyyy-MM-dd}.csv"), line + "\n");
        }
        catch { }
        _n = 0; _cpuSum = _cpuMax = _ramSum = _diskSum = 0; _tempMax = null; _cpuBy.Clear(); _topMem = ("", 0);
        Changed?.Invoke();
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

    public static List<PerfMinute> Minutes(DateTime from, DateTime to)
    {
        var list = new List<PerfMinute>();
        var ic = CultureInfo.InvariantCulture;
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
        {
            var f = Path.Combine(Dir, $"{d:yyyy-MM-dd}.csv");
            if (!File.Exists(f)) continue;
            try
            {
                foreach (var line in File.ReadAllLines(f))
                {
                    var p = line.Split(',');
                    if (p.Length < 10 || !TimeSpan.TryParse(p[0], ic, out var t)) continue;
                    var time = d + t;
                    if (time < from || time > to) continue;
                    list.Add(new PerfMinute(time, double.Parse(p[1], ic), double.Parse(p[2], ic), double.Parse(p[3], ic), double.Parse(p[4], ic),
                        p[5].Length > 0 ? double.Parse(p[5], ic) : null, p[6], double.Parse(p[7], ic), p[8], long.Parse(p[9], ic)));
                }
            }
            catch { }
        }
        return list;
    }

    /// <summary>Merges heavy minutes (gaps of up to 2 minutes) into periods and names the main cause.</summary>
    public static List<PerfStruggle> Struggles(List<PerfMinute> mins)
    {
        var res = new List<PerfStruggle>();
        var heavy = mins.Where(m => m.Heavy).OrderBy(m => m.Time).ToList();
        int i = 0;
        while (i < heavy.Count)
        {
            int j = i;
            while (j + 1 < heavy.Count && (heavy[j + 1].Time - heavy[j].Time).TotalMinutes <= 3) j++;
            var g = heavy.GetRange(i, j - i + 1);
            double cpu = g.Max(m => m.Cpu), ram = g.Max(m => m.Ram), disk = g.Max(m => m.Disk);
            var what = new List<string>();
            if (cpu >= 85) what.Add(Trf("İşlemci %{0:0}", cpu));
            if (ram >= 90) what.Add(Trf("Bellek %{0:0}", ram));
            if (disk >= 90) what.Add(Trf("Disk %{0:0}", disk));
            // the culprit: the program most often on top during the period (by CPU, or by memory if memory was the problem)
            string culprit = cpu >= 85 || ram < 90
                ? g.Where(m => m.TopCpu.Length > 0).GroupBy(m => m.TopCpu).OrderByDescending(x => x.Sum(m => m.TopCpuPct)).Select(x => Trf("{0} (%{1:0} işlemci)", x.Key, x.Average(m => m.TopCpuPct))).FirstOrDefault() ?? "–"
                : g.Where(m => m.TopMem.Length > 0).GroupBy(m => m.TopMem).OrderByDescending(x => x.Count()).Select(x => Trf("{0} ({1} bellek)", x.Key, Fmt.Bytes(x.Max(m => m.TopMemBytes)))).FirstOrDefault() ?? "–";
            res.Add(new PerfStruggle(g[0].Time, g[^1].Time, string.Join(" · ", what), culprit));
            i = j + 1;
        }
        return res;
    }
}
