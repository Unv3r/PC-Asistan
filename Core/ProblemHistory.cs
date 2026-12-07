using System.Diagnostics.Eventing.Reader;
using System.IO;

namespace PCAsistan.Core;

/// <summary>
/// Plain-language summary of what went wrong recently, from the Windows event logs: program crashes and hangs,
/// unexpected shutdowns, blue screens, graphics driver resets, crashing services, disk and hardware errors, failed updates.
/// </summary>
public static class ProblemHistory
{
    public enum Category { AppCrash, AppHang, Shutdown, BlueScreen, Display, Service, Disk, Hardware, Update, Install }

    public record Problem(Category Category, string Subject, int Count, DateTime Last, string Detail);

    /// <summary>Every event of the last scan (for the timeline).</summary>
    public record Event(Category Category, string Subject, DateTime Time);
    public static List<Event> LastEvents { get; private set; } = new();

    public static string CategoryText(Category c) => c switch
    {
        Category.AppCrash => Tr("Program çöktü"),
        Category.AppHang => Tr("Program dondu"),
        Category.Shutdown => Tr("Beklenmedik kapanma"),
        Category.BlueScreen => Tr("Mavi ekran"),
        Category.Display => Tr("Ekran sürücüsü sıfırlandı"),
        Category.Service => Tr("Hizmet çöktü"),
        Category.Disk => Tr("Disk hatası"),
        Category.Hardware => Tr("Donanım hatası"),
        Category.Update => Tr("Güncelleme kurulamadı"),
        _ => Tr("Kurulum başarısız")
    };

    public static string Advice(Category c, int count) => c switch
    {
        Category.AppCrash => count >= 3 ? Tr("Sık çöküyor: programı güncelle ya da kaldırıp yeniden kur.") : Tr("Tek seferlikse önemli değil."),
        Category.AppHang => count >= 3 ? Tr("Sık donuyor: güncelle; eklentileri ya da önbelleği olan bir programsa onları temizle.") : Tr("Tek seferlikse önemli değil."),
        Category.Shutdown => Tr("Bilgisayar düzgün kapanmadan yeniden başladı: güç düğmesine basılı tutma, elektrik kesintisi, donma ya da aşırı ısınma. Sık oluyorsa sıcaklıklara bak."),
        Category.BlueScreen => Tr("Windows çöktü. Genellikle bir sürücüden kaynaklanır: ekran kartı, Wi-Fi ve yonga seti sürücülerini güncelle."),
        Category.Display => Tr("Ekran kartı sürücüsü yanıt vermeyi kesip kendini toparladı (ekran bir an kararır). Sık oluyorsa sürücüyü güncelle, ekran kartı sıcaklığına bak."),
        Category.Service => Tr("Arka plandaki bir hizmet beklenmedik şekilde durdu. Bir programa aitse o programı güncelle."),
        Category.Disk => Tr("Disk okuma/yazma hatası bildirdi. Önemli dosyalarını yedekle ve disk sağlığına (Sıcaklık ve Donanım sayfası) bak."),
        Category.Hardware => Tr("İşlemci, bellek ya da PCIe aygıtı düzeltilebilen bir hata bildirdi. Arada bir olursa sorun değil; sık oluyorsa hız aşırtmayı kapat, BIOS'u güncelle."),
        Category.Update => Tr("Windows Update bu güncellemeyi kuramadı. Genelde kendisi yeniden dener; sürekli başarısızsa Güncellemeler sayfasından elle dene."),
        _ => Tr("Bir program kurulumu yarıda kaldı.")
    };

    private const long Day = 86_400_000L;

    public static List<Problem> Scan(int days, Action<string>? progress = null)
    {
        var raw = new List<(Category cat, string subject, DateTime time, string detail)>();
        string window = $"TimeCreated[timediff(@SystemTime) <= {days * Day}]";

        progress?.Invoke(Tr("Uygulama günlüğü okunuyor…"));
        Read("Application",
            $"*[System[((Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002) or (Provider[@Name='MsiInstaller'] and EventID=11708)) and {window}]]",
            e =>
            {
                var p = Props(e);
                switch (e.ProviderName)
                {
                    case "Application Error":
                        var module = P(p, 3);
                        var app = P(p, 0);
                        var detail = module.Length > 0 && !module.Equals(app, StringComparison.OrdinalIgnoreCase) ? Trf("Hata şu dosyada: {0}", module) : "";
                        var path = P(p, 10);
                        raw.Add((Category.AppCrash, app, Time(e), path.Length > 0 ? (detail.Length > 0 ? detail + " · " : "") + path : detail));
                        break;
                    case "Application Hang":
                        raw.Add((Category.AppHang, P(p, 0), Time(e), P(p, 5)));
                        break;
                    default:
                        raw.Add((Category.Install, FirstLine(e) ?? "MSI", Time(e), ""));
                        break;
                }
            });

        progress?.Invoke(Tr("Sistem günlüğü okunuyor…"));
        Read("System",
            "*[System[(" +
            "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or (Provider[@Name='EventLog'] and EventID=6008) or " +
            "(Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) or (Provider[@Name='Display'] and EventID=4101) or " +
            "(Provider[@Name='Service Control Manager'] and (EventID=7031 or EventID=7034)) or " +
            "(Provider[@Name='disk'] and (EventID=7 or EventID=51 or EventID=153)) or (Provider[@Name='Ntfs'] and EventID=55) or " +
            "(Provider[@Name='Microsoft-Windows-WHEA-Logger'] and Level<=3) or (Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and EventID=20)" +
            $") and {window}]]",
            e =>
            {
                var p = Props(e);
                switch (e.ProviderName)
                {
                    case "Microsoft-Windows-Kernel-Power":
                    case "EventLog":
                        // 41 and 6008 describe the same incident: keep one per minute
                        var t = Time(e);
                        if (!raw.Any(x => x.cat == Category.Shutdown && Math.Abs((x.time - t).TotalMinutes) < 3))
                            raw.Add((Category.Shutdown, Tr("Bilgisayar"), t, ""));
                        break;
                    case "Microsoft-Windows-WER-SystemErrorReporting":
                        raw.Add((Category.BlueScreen, Tr("Windows"), Time(e), P(p, 0)));
                        break;
                    case "Display":
                        raw.Add((Category.Display, Tr("Ekran kartı sürücüsü"), Time(e), P(p, 0)));
                        break;
                    case "Service Control Manager":
                        raw.Add((Category.Service, P(p, 0), Time(e), ""));
                        break;
                    case "disk":
                    case "Ntfs":
                        raw.Add((Category.Disk, P(p, 0).Length > 0 ? P(p, 0) : Tr("Disk"), Time(e), FirstLine(e) ?? ""));
                        break;
                    case "Microsoft-Windows-WHEA-Logger":
                        raw.Add((Category.Hardware, Tr("Donanım"), Time(e), FirstLine(e) ?? ""));
                        break;
                    default:
                        raw.Add((Category.Update, P(p, 1).Length > 0 ? P(p, 1) : Tr("Windows Update"), Time(e), Trf("Hata kodu: {0}", P(p, 0))));
                        break;
                }
            });

        LastEvents = raw.Select(r => new Event(r.cat, r.subject, r.time)).ToList();
        return raw
            .Where(r => r.subject.Length > 0)
            .GroupBy(r => (r.cat, r.subject.ToLowerInvariant()))
            .Select(g => new Problem(g.Key.cat, g.First().subject, g.Count(), g.Max(x => x.time), g.OrderByDescending(x => x.time).First().detail))
            .OrderByDescending(p => Weight(p.Category)).ThenByDescending(p => p.Count).ThenByDescending(p => p.Last)
            .ToList();
    }

    private static int Weight(Category c) => c switch
    {
        Category.BlueScreen => 9, Category.Disk => 8, Category.Shutdown => 7, Category.Hardware => 6, Category.Display => 5,
        Category.AppCrash => 4, Category.Service => 3, Category.AppHang => 2, _ => 1
    };

    private static void Read(string log, string xpath, Action<EventRecord> each, int max = 3000)
    {
        try
        {
            using var r = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true });
            for (int i = 0; i < max; i++)
            {
                using var e = r.ReadEvent();
                if (e == null) break;
                try { each(e); } catch { }
            }
        }
        catch { }
    }

    private static List<string> Props(EventRecord e)
    {
        try { return e.Properties.Select(p => p.Value?.ToString() ?? "").ToList(); }
        catch { return new(); }
    }

    private static string P(List<string> p, int i) => i < p.Count ? p[i].Trim() : "";

    private static DateTime Time(EventRecord e) => e.TimeCreated ?? DateTime.Now;

    private static string? FirstLine(EventRecord e)
    {
        try { return e.FormatDescription()?.Split('\n').FirstOrDefault()?.Trim(); }
        catch { return null; }
    }
}
