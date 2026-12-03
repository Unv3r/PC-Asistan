using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

namespace PCAsistan.Core;

public class BootRecord
{
    public DateTime Time { get; init; }
    public string Type { get; init; } = "";
    /// <summary>Windows'un ölçtüğü toplam açılış süresi (yönetici gerekir).</summary>
    public double? BootSec { get; init; }
    public double? MainPathSec { get; init; }
    public double? PostBootSec { get; init; }
    /// <summary>Çekirdeğin başlamasından oturum açılmasına kadar (parola yazma süresi dahil).</summary>
    public double? ToLogonSec { get; set; }
    public string TimeText => Time.ToString("dd.MM.yyyy HH:mm");
    public string BootText => BootSec is double b ? Trf("{0:0.0} sn", b) : "–";
    public string MainText => MainPathSec is double m ? Trf("{0:0.0} sn", m) : "–";
    public string PostText => PostBootSec is double p ? Trf("{0:0.0} sn", p) : "–";
    public string LogonText => ToLogonSec is double l ? Trf("{0:0} sn", l) : "–";
}

public class SlowItem
{
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "";
    public double TotalDelaySec { get; set; }
    public int Count { get; set; }
    public DateTime Last { get; set; }
    public string DelayText => Trf("{0:0.0} sn", TotalDelaySec / Math.Max(1, Count));
    public string CountText => Trf("{0} kez", Count);
    public string LastText => Fmt.Ago(Last);
}

/// <summary>Windows açılış süreleri ve açılışı yavaşlatan bileşenler (olay günlüklerinden).</summary>
public static class BootService
{
    private static IEnumerable<EventRecord> Read(string log, string xpath, int max = 200)
    {
        var q = new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true };
        using var r = new EventLogReader(q);
        for (int i = 0; i < max; i++)
        {
            EventRecord? e;
            try { e = r.ReadEvent(); } catch { yield break; }
            if (e == null) yield break;
            yield return e;
        }
    }

    private static Dictionary<string, string> Data(EventRecord e)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var x = XElement.Parse(e.ToXml());
            XNamespace ns = x.Name.Namespace;
            foreach (var el in x.Descendants(ns + "Data"))
            {
                var n = (string?)el.Attribute("Name");
                if (n != null) d[n] = el.Value;
            }
        }
        catch { }
        return d;
    }

    private static double? Ms(Dictionary<string, string> d, string key) =>
        d.TryGetValue(key, out var v) && double.TryParse(v, out var ms) && ms > 0 ? ms / 1000.0 : null;

    public static bool DetailedAvailable
    {
        get
        {
            try { using var r = new EventLogReader(new EventLogQuery("Microsoft-Windows-Diagnostics-Performance/Operational", PathType.LogName, "*[System[EventID=100]]")); r.ReadEvent()?.Dispose(); return true; }
            catch { return false; }
        }
    }

    public static List<BootRecord> Boots()
    {
        var list = new List<BootRecord>();

        // Ayrıntılı açılış ölçümleri (Diagnostics-Performance, yönetici)
        try
        {
            foreach (var e in Read("Microsoft-Windows-Diagnostics-Performance/Operational", "*[System[EventID=100]]", 60))
            {
                using (e)
                {
                    var d = Data(e);
                    list.Add(new BootRecord
                    {
                        Time = e.TimeCreated ?? DateTime.MinValue,
                        Type = Tr("Tam açılış"),
                        BootSec = Ms(d, "BootTime"),
                        MainPathSec = Ms(d, "MainPathBootTime"),
                        PostBootSec = Ms(d, "BootPostBootTime")
                    });
                }
            }
        }
        catch { }
        if (list.Count > 0)
        {
            // Olay açılıştan birkaç dakika sonra yazılır; zamanı açılışın başlangıcına çek
            foreach (var b in list.ToList())
                if (b.BootSec is double s)
                    list[list.IndexOf(b)] = new BootRecord { Time = b.Time.AddSeconds(-s), Type = b.Type, BootSec = b.BootSec, MainPathSec = b.MainPathSec, PostBootSec = b.PostBootSec };
            return list.OrderByDescending(b => b.Time).ToList();
        }

        // Yönetici değilken: çekirdek başlangıcı (Kernel-General 12) → oturum açma (Winlogon 7001)
        var starts = new List<(DateTime t, string type)>();
        var types = new Dictionary<DateTime, string>();
        try
        {
            foreach (var e in Read("System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27]]", 60))
                using (e)
                {
                    var d = Data(e);
                    var bt = d.TryGetValue("BootType", out var v) ? v : "";
                    if (e.TimeCreated is DateTime t) types[t] = bt;
                }
        }
        catch { }
        try
        {
            foreach (var e in Read("System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12]]", 40))
                using (e)
                {
                    if (e.TimeCreated is not DateTime t) continue;
                    var bt = types.Where(kv => Math.Abs((kv.Key - t).TotalMinutes) < 3).Select(kv => kv.Value).FirstOrDefault() ?? "";
                    starts.Add((t, bt switch { "1" or "0x1" => Tr("Hızlı başlatma"), "2" or "0x2" => Tr("Hazırda bekletmeden"), _ => Tr("Tam açılış") }));
                }
        }
        catch { }
        var logons = new List<DateTime>();
        try
        {
            foreach (var e in Read("System", "*[System[Provider[@Name='Microsoft-Windows-Winlogon'] and EventID=7001]]", 80))
                using (e) if (e.TimeCreated is DateTime t) logons.Add(t);
        }
        catch { }

        foreach (var (t, type) in starts)
        {
            var lg = logons.Where(l => l > t && (l - t).TotalMinutes < 30).OrderBy(l => l).FirstOrDefault();
            list.Add(new BootRecord { Time = t, Type = type, ToLogonSec = lg == default ? null : (lg - t).TotalSeconds });
        }
        return list.OrderByDescending(b => b.Time).ToList();
    }

    /// <summary>Açılışı yavaşlatan programlar, sürücüler ve hizmetler (yönetici gerekir).</summary>
    public static List<SlowItem> SlowItems()
    {
        var map = new Dictionary<(string, string), SlowItem>();
        try
        {
            foreach (var e in Read("Microsoft-Windows-Diagnostics-Performance/Operational",
                                   "*[System[(EventID>=101 and EventID<=110) and TimeCreated[timediff(@SystemTime) <= 7776000000]]]", 500))
            {
                using (e)
                {
                    var d = Data(e);
                    string kind = e.Id switch
                    {
                        101 => "Program", 102 => Tr("Sürücü"), 103 => Tr("Hizmet"), 104 => Tr("Önbellek"), 105 => Tr("Ön plan iyileştirmesi"),
                        106 => Tr("Arka plan iyileştirmesi"), 107 => Tr("Uygulama"), 108 => Tr("Ağ / grup ilkesi"), 109 => Tr("Aygıt"), 110 => Tr("Oturum açma"),
                        _ => Tr("Diğer")
                    };
                    var name = d.GetValueOrDefault("FriendlyName") is { Length: > 0 } fn ? fn : d.GetValueOrDefault("Name") ?? "";
                    if (name == "") continue;
                    double delay = Ms(d, "DegradationTime") ?? Ms(d, "TotalTime") ?? 0;
                    var key = (kind, name);
                    if (!map.TryGetValue(key, out var it)) map[key] = it = new SlowItem { Name = name, Kind = kind };
                    it.TotalDelaySec += delay;
                    it.Count++;
                    if (e.TimeCreated is DateTime t && t > it.Last) it.Last = t;
                }
            }
        }
        catch { }
        return map.Values.OrderByDescending(i => i.TotalDelaySec).ToList();
    }
}
