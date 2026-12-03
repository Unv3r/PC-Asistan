using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PCAsistan.Core;

public class SleepSession
{
    public DateTime Start { get; init; }
    public DateTime End { get; init; }
    public string Kind { get; init; } = "";
    public bool OnBattery { get; init; }
    public double Drop { get; init; }          // yüzde puanı
    public double Hours => (End - Start).TotalHours;
    public double RatePerHour => Hours > 0.05 ? Drop / Hours : 0;
    public string StartText => Start.ToString("dd.MM HH:mm");
    public string DurationText => Hours >= 1 ? Trf("{0} sa {1} dk", (int)Hours, (End - Start).Minutes) : Trf("{0:0} dk", (End - Start).TotalMinutes);
    public string DropText => OnBattery ? Trf("%{0:0.#}", Drop) : Tr("Prizde");
    public string RateText => OnBattery && Hours > 0.05 ? Trf("%{0:0.0} / saat", RatePerHour) : "–";
    public string RateColor => !OnBattery ? "#9AA0AE" : RatePerHour >= 3 ? "#FF5D6C" : RatePerHour >= 1.5 ? "#F5B83D" : "#3DD68C";
}

public class WakeEvent
{
    public DateTime Sleep { get; init; }
    public DateTime Wake { get; init; }
    public string Kind { get; init; } = "";
    public string Source { get; init; } = "";
    public string SleepText => Sleep.ToString("dd.MM.yyyy HH:mm");
    public string WakeText => Wake.ToString("dd.MM.yyyy HH:mm");
    public string DurationText { get { var d = Wake - Sleep; return d.TotalHours >= 1 ? Trf("{0} sa {1} dk", (int)d.TotalHours, d.Minutes) : Trf("{0:0} dk", d.TotalMinutes); } }
}

public class EnergyApp
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public double Value { get; init; }
    public double Share { get; set; }
    public string ShareText => Trf("%{0:0.#}", Share);
    public string Detail { get; init; } = "";
}

public class GpuHolder
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string Type { get; init; } = "";
    public string TypeText => Type.Contains('G') ? Tr("Görüntü") + (Type.Contains('C') ? Tr(" + hesaplama") : "") : Tr("Hesaplama");
}

/// <summary>Uyku sırasında pil kaybı, uyandırma nedenleri, pil tüketen uygulamalar ve harici ekran kartını uyanık tutan programlar.</summary>
public static class EnergyService
{
    /// <summary>Pil raporundaki uyku/bekleme oturumlarından pil kaybı.</summary>
    public static List<SleepSession> Sleeps(BatteryReport r)
    {
        var list = new List<SleepSession>();
        var u = r.Usage.OrderBy(x => x.time).ToList();
        for (int i = 0; i < u.Count - 1; i++)
        {
            var e = u[i];
            if (e.type is not ("Suspend" or "ConnectedStandby" or "Hibernate")) continue;
            var n = u[i + 1];
            if ((n.time - e.time).TotalMinutes < 2) continue;
            long full = Math.Max(1, Math.Max(e.full, n.full));
            bool onBattery = !e.ac && !n.ac;
            double drop = Math.Max(0, (e.charge - n.charge) * 100.0 / full);
            list.Add(new SleepSession
            {
                Start = e.time, End = n.time, OnBattery = onBattery, Drop = drop,
                Kind = e.type switch { "ConnectedStandby" => Tr("Modern bekleme"), "Hibernate" => Tr("Hazırda bekletme"), _ => Tr("Uyku") }
            });
        }
        return list.OrderByDescending(s => s.Start).ToList();
    }

    /// <summary>Son 30 günün uyku → uyanma kayıtları (Power-Troubleshooter olayları, yönetici gerekmez).</summary>
    public static List<WakeEvent> Wakes()
    {
        var list = new List<WakeEvent>();
        try
        {
            var q = new EventLogQuery("System", PathType.LogName,
                "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1 and TimeCreated[timediff(@SystemTime) <= 2592000000]]]")
            { ReverseDirection = true };
            using var rd = new EventLogReader(q);
            for (var ev = rd.ReadEvent(); ev != null && list.Count < 60; ev = rd.ReadEvent())
            {
                using (ev)
                {
                    var x = XDocument.Parse(ev.ToXml());
                    XNamespace ns = x.Root!.Name.Namespace;
                    var d = x.Descendants(ns + "Data").ToDictionary(e => (string?)e.Attribute("Name") ?? "", e => e.Value);
                    DateTime P(string k) => d.TryGetValue(k, out var v) && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)
                        ? t.ToLocalTime() : DateTime.MinValue;
                    var sleep = P("SleepTime"); var wake = P("WakeTime");
                    if (sleep == DateTime.MinValue || wake == DateTime.MinValue) continue;
                    d.TryGetValue("WakeSourceText", out var src);
                    d.TryGetValue("WakeSourceType", out var srcType);
                    d.TryGetValue("HiberPagesWritten", out var hib);
                    d.TryGetValue("WakeTimerOwner", out var timer);
                    string source = !string.IsNullOrWhiteSpace(src) ? src!
                        : !string.IsNullOrWhiteSpace(timer) ? Tr("Zamanlayıcı: ") + Path.GetFileName(timer)
                        : srcType switch { "1" => Tr("Güç düğmesi"), "3" => Tr("Aygıt"), "5" => Tr("Zamanlayıcı"), _ => Tr("Bilinmiyor (güç düğmesi, kapak ya da klavye)") };
                    list.Add(new WakeEvent
                    {
                        Sleep = sleep, Wake = wake, Source = source,
                        // EffectiveState: 2–4 uyku (S1–S3), 5 hazırda bekletme (S4)
                        Kind = d.TryGetValue("EffectiveState", out var es) && int.TryParse(es, out var esv)
                            ? (esv == 5 ? Tr("Hazırda bekletme") : Tr("Uyku"))
                            : long.TryParse(hib, out var hp) && hp > 0 ? Tr("Hazırda bekletme") : Tr("Uyku")
                    });
                }
            }
        }
        catch { }
        return list;
    }

    /// <summary>Bilgisayarı uyandırabilen aygıtlar.</summary>
    public static List<string> WakeDevices()
    {
        var r = Shell.Run("powercfg.exe", "/devicequery wake_armed", null, 20_000);
        return r.Output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("NONE", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
    }

    public static string? DisableWake(string device)
    {
        var r = Shell.Run("powercfg.exe", $"/devicedisablewake \"{device}\"", null, 20_000);
        if (r.ExitCode != 0) return r.Output.Trim();
        ActionLog.Add(ActionKind.Other, Trf("Uyandırma kapatıldı: {0}", device), Trf("Geri açmak için: powercfg /deviceenablewake \"{0}\"", device));
        return null;
    }

    /// <summary>Etkin uyandırma zamanlayıcıları (yönetici gerekir).</summary>
    public static string WakeTimers()
    {
        if (!Sys.IsAdmin) return "";
        var r = Shell.Run("powercfg.exe", "/waketimers", null, 20_000);
        return r.Output.Trim();
    }

    /// <summary>NVIDIA ekran kartını kullanan (uyanık tutan) programlar.</summary>
    public static List<GpuHolder>? GpuHolders()
    {
        var smi = Shell.FindOnPath("nvidia-smi.exe", @"C:\Windows\System32\nvidia-smi.exe");
        if (smi == null) return null;
        var r = Shell.Run(smi, "", Encoding.UTF8, 15_000);
        if (r.ExitCode != 0) return null;
        var list = new List<GpuHolder>();
        bool inProc = false;
        foreach (var line in r.Output.Split('\n'))
        {
            if (line.Contains("Processes:")) { inProc = true; continue; }
            if (!inProc) continue;
            var m = Regex.Match(line, @"^\|\s+\d+\s+\S+\s+\S+\s+(\d+)\s+(C\+G|C|G)\s+(.+?)\s{2,}");
            if (!m.Success) continue;
            int pid = int.Parse(m.Groups[1].Value);
            var (name, path) = NetworkMonitor.ProcName(pid);
            if (name.StartsWith(Tr("(kapanmış"))) name = m.Groups[3].Value.Trim();
            list.Add(new GpuHolder { Pid = pid, Name = name, Path = path, Type = m.Groups[2].Value });
        }
        return list;
    }

    /// <summary>
    /// Son 7 günde en çok enerji harcayan uygulamalar (Windows SRUM veritabanı, yönetici gerekir).
    /// Yönetici değilse null döner.
    /// </summary>
    public static List<EnergyApp>? EnergyApps(out string? error)
    {
        error = null;
        if (!Sys.IsAdmin) return null;
        var dir = Path.Combine(Path.GetTempPath(), "PCAsistan");
        Directory.CreateDirectory(dir);
        var csv = Path.Combine(dir, "srum.csv");
        try { File.Delete(csv); } catch { }
        var r = Shell.Run("powercfg.exe", $"/srumutil /output \"{csv}\" /csv", null, 120_000);
        if (!File.Exists(csv)) { error = Tr("Windows enerji kayıtları okunamadı. ") + r.Output.Trim(); return new(); }

        var lines = File.ReadAllLines(csv);
        if (lines.Length < 2) return new();
        var head = SplitCsv(lines[0]).Select(h => h.Trim()).ToList();
        int iApp = head.FindIndex(h => h.Equals("AppId", StringComparison.OrdinalIgnoreCase) || h.Equals("App Id", StringComparison.OrdinalIgnoreCase) || h.Equals("AppName", StringComparison.OrdinalIgnoreCase));
        int iTime = head.FindIndex(h => h.Replace(" ", "").Equals("TimeStamp", StringComparison.OrdinalIgnoreCase));
        int iTotal = head.FindIndex(h => h.Replace(" ", "").Equals("TotalEnergyConsumption", StringComparison.OrdinalIgnoreCase));
        var energyCols = iTotal >= 0 ? new List<int> { iTotal }
            : head.Select((h, i) => (h, i)).Where(x => x.h.Contains("EnergyConsumption", StringComparison.OrdinalIgnoreCase) && !x.h.Contains("WorkOnBehalf", StringComparison.OrdinalIgnoreCase)).Select(x => x.i).ToList();
        if (iApp < 0 || energyCols.Count == 0) { error = Tr("Enerji kayıtlarının biçimi tanınmadı."); return new(); }

        var cutoff = DateTime.Now.AddDays(-7);
        var sums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var c = SplitCsv(line);
            if (c.Count <= iApp) continue;
            if (iTime >= 0 && iTime < c.Count && DateTime.TryParse(c[iTime], CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts) && ts < cutoff) continue;
            double v = 0;
            foreach (var i in energyCols)
                if (i < c.Count && double.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) v += d;
            if (v <= 0) continue;
            var app = c[iApp].Trim();
            sums[app] = sums.GetValueOrDefault(app) + v;
        }
        double total = sums.Values.Sum();
        if (total <= 0) return new();
        return sums.Select(kv => new EnergyApp { Name = FriendlyApp(kv.Key), Path = kv.Key, Value = kv.Value, Share = kv.Value * 100 / total })
                   .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                   .Select(g => new EnergyApp { Name = g.Key, Path = g.First().Path, Value = g.Sum(x => x.Value), Share = g.Sum(x => x.Share) })
                   .OrderByDescending(a => a.Value).Take(25).ToList();
    }

    /// <summary>Yönetici değilken yaklaşık gösterge: açık programların harcadığı toplam işlemci süresi.</summary>
    public static List<EnergyApp> CpuHogs()
    {
        var map = new Dictionary<string, (double sec, string path)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id is 0 or 4) continue;
                double sec = p.TotalProcessorTime.TotalSeconds;
                string path = ""; try { path = p.MainModule?.FileName ?? ""; } catch { }
                var name = p.ProcessName;
                var cur = map.GetValueOrDefault(name);
                map[name] = (cur.sec + sec, cur.path == "" ? path : cur.path);
            }
            catch { }
            finally { p.Dispose(); }
        }
        double total = map.Values.Sum(v => v.sec);
        if (total <= 0) return new();
        return map.OrderByDescending(kv => kv.Value.sec).Take(20)
                  .Select(kv => new EnergyApp
                  {
                      Name = Describe(kv.Key, kv.Value.path), Path = kv.Value.path, Value = kv.Value.sec, Share = kv.Value.sec * 100 / total,
                      Detail = kv.Value.sec >= 3600 ? Trf("{0:0.#} sa işlemci", kv.Value.sec / 3600) : Trf("{0:0} dk işlemci", kv.Value.sec / 60)
                  }).ToList();
    }

    private static string Describe(string name, string path)
    {
        try { if (path != "") { var d = FileVersionInfo.GetVersionInfo(path).FileDescription; if (!string.IsNullOrWhiteSpace(d)) return d.Trim(); } } catch { }
        return name;
    }

    private static string FriendlyApp(string id)
    {
        var s = id.Trim('"');
        // Ör: \Device\HarddiskVolume3\Program Files\Google\Chrome\Application\chrome.exe   ya da   Microsoft.WindowsStore_8wekyb3d8bbwe
        var file = s.Contains('\\') ? Path.GetFileName(s) : s;
        if (file.Contains('_') && !file.Contains('.')) file = file.Split('_')[0];
        else if (file.Contains('_') && file.Count(ch => ch == '.') >= 1 && !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file.Split('_')[0];
        return file;
    }

    private static List<string> SplitCsv(string line)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        foreach (char ch in line)
        {
            if (ch == '"') { q = !q; continue; }
            if (ch == ',' && !q) { res.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(ch);
        }
        res.Add(sb.ToString());
        return res;
    }
}
