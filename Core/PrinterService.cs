using System.Management;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class PrinterInfo
{
    public string Name { get; init; } = "";
    public bool Default { get; init; }
    public bool WorkOffline { get; init; }
    public int Status { get; init; }
    public int Extended { get; init; }
    public int Error { get; init; }
    public string Port { get; init; } = "";
    public string Driver { get; init; } = "";
    public bool Network { get; init; }
    public string Host { get; set; } = "";
    public int Jobs { get; set; }
    public int StuckJobs { get; set; }
    public bool? Reachable { get; set; }

    /// <summary>PDF, XPS, OneNote, Fax: not a real printer.</summary>
    public bool Virtual => Regex.IsMatch(Name + " " + Port, @"PDF|XPS|OneNote|Fax|PORTPROMPT|^nul:|SHRFAX|Send To", RegexOptions.IgnoreCase);
    public bool Offline => WorkOffline || Status == 7 || Extended == 7 || Error == 9;
    public string Connection => Virtual ? Tr("Sanal (dosyaya yazar)") : Port.StartsWith("USB", StringComparison.OrdinalIgnoreCase) ? Tr("USB kablo")
        : Port.StartsWith("WSD", StringComparison.OrdinalIgnoreCase) ? Tr("Ağ (WSD)") : Host.Length > 0 ? Trf("Ağ ({0})", Host) : Network ? Tr("Ağ") : Port;
    public string StateText => Offline ? Tr("Çevrimdışı") : ErrorText ?? (Status switch { 4 => Tr("Yazdırıyor"), 5 => Tr("Isınıyor"), 6 => Tr("Durduruldu"), _ => Tr("Hazır") });
    public string? ErrorText => Error switch
    {
        3 => Tr("Kâğıt azaldı"), 4 => Tr("Kâğıt bitti"), 5 => Tr("Toner/mürekkep azaldı"), 6 => Tr("Toner/mürekkep bitti"), 7 => Tr("Kapak açık"),
        8 => Tr("Kâğıt sıkıştı"), 10 => Tr("Servis gerekiyor"), 11 => Tr("Çıkış tepsisi dolu"), _ => null
    };
    public string DefaultText => Default ? Tr("Varsayılan") : "";
    public string JobsText => Jobs == 0 ? "–" : StuckJobs > 0 ? Trf("{0} (takılı: {1})", Jobs, StuckJobs) : Jobs.ToString();
}

/// <summary>Printers: why nothing prints (spooler, offline, stuck queue, wrong default, unreachable network printer) and the fixes.</summary>
public static class PrinterService
{
    private static string Q(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");

    public static List<PrinterInfo> Load(bool ping = true)
    {
        var list = new List<PrinterInfo>();
        try
        {
            using var q = new ManagementObjectSearcher("SELECT Name, Default, WorkOffline, PrinterStatus, ExtendedPrinterStatus, DetectedErrorState, PortName, DriverName, Network FROM Win32_Printer");
            foreach (ManagementObject o in q.Get())
            {
                list.Add(new PrinterInfo
                {
                    Name = o["Name"]?.ToString() ?? "", Default = o["Default"] is true, WorkOffline = o["WorkOffline"] is true,
                    Status = Convert.ToInt32(o["PrinterStatus"] ?? 0), Extended = Convert.ToInt32(o["ExtendedPrinterStatus"] ?? 0), Error = Convert.ToInt32(o["DetectedErrorState"] ?? 0),
                    Port = o["PortName"]?.ToString() ?? "", Driver = o["DriverName"]?.ToString() ?? "", Network = o["Network"] is true
                });
                o.Dispose();
            }
        }
        catch { }
        try
        {
            var hosts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var q = new ManagementObjectSearcher("SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort"))
                foreach (ManagementObject o in q.Get()) { hosts[o["Name"]?.ToString() ?? ""] = o["HostAddress"]?.ToString() ?? ""; o.Dispose(); }
            foreach (var p in list) if (hosts.TryGetValue(p.Port, out var h)) p.Host = h;
        }
        catch { }
        try
        {
            using var q = new ManagementObjectSearcher("SELECT Name, JobStatus, StatusMask, TimeSubmitted FROM Win32_PrintJob");
            foreach (ManagementObject o in q.Get())
            {
                var printer = (o["Name"]?.ToString() ?? "").Split(',')[0].Trim();
                var p = list.FirstOrDefault(x => x.Name.Equals(printer, StringComparison.OrdinalIgnoreCase));
                if (p == null) continue;
                p.Jobs++;
                var st = o["JobStatus"]?.ToString() ?? "";
                int mask = Convert.ToInt32(o["StatusMask"] ?? 0);
                DateTime? at = null;
                try { if (o["TimeSubmitted"] is string ts) at = ManagementDateTimeConverter.ToDateTime(ts); } catch { }
                // error, offline, paper out, blocked, user intervention; or waiting for more than 10 minutes
                if ((mask & (2 | 32 | 64 | 512 | 1024)) != 0 || st.Contains("Error", StringComparison.OrdinalIgnoreCase) || at < DateTime.Now.AddMinutes(-10)) p.StuckJobs++;
                o.Dispose();
            }
        }
        catch { }
        if (ping)
            Parallel.ForEach(list.Where(p => p.Host.Length > 0), p =>
            {
                try { using var pg = new Ping(); p.Reachable = pg.Send(p.Host, 1500).Status == IPStatus.Success || pg.Send(p.Host, 1500).Status == IPStatus.Success; }
                catch { p.Reachable = false; }
            });
        return list;
    }

    private static string Invoke(PrinterInfo p, string method, string ok)
    {
        try
        {
            using var q = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name='{Q(p.Name)}'");
            foreach (ManagementObject o in q.Get())
                using (o)
                {
                    var r = o.InvokeMethod(method, null);
                    int code = Convert.ToInt32(r ?? 0);
                    return code == 0 ? ok : Trf("✗ Olmadı (hata {0}).", code);
                }
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
        return Tr("✗ Yazıcı bulunamadı.");
    }

    public static string SetDefault(PrinterInfo p)
    {
        var r = Invoke(p, "SetDefaultPrinter", Trf("✓ Varsayılan yazıcı artık “{0}”.", p.Name));
        if (r.StartsWith("✓")) ActionLog.Add(ActionKind.Other, Trf("Varsayılan yazıcı: {0}", p.Name));
        return r;
    }

    public static string TestPage(PrinterInfo p) => Invoke(p, "PrintTestPage", Trf("✓ Deneme sayfası “{0}” yazıcısına gönderildi.", p.Name));

    public static string ClearQueue(PrinterInfo p)
    {
        var r = Invoke(p, "CancelAllJobs", Trf("✓ “{0}” kuyruğu temizlendi.", p.Name));
        if (r.StartsWith("✓")) ActionLog.Add(ActionKind.Other, Trf("Yazdırma kuyruğu temizlendi: {0}", p.Name));
        else if (Sys.IsAdmin) return ClearAll();
        return r;
    }

    /// <summary>Stops the spooler, deletes every waiting job file, starts it again. Admin.</summary>
    public static string ClearAll()
    {
        var spool = RepairService.Repairs.First(r => r.Key == "spool");
        return RepairService.Run(spool).GetAwaiter().GetResult();
    }

    public static string SetOnline(PrinterInfo p)
    {
        try
        {
            using var q = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name='{Q(p.Name)}'");
            foreach (ManagementObject o in q.Get())
                using (o)
                {
                    o["WorkOffline"] = false;
                    o.Put();
                    ActionLog.Add(ActionKind.Other, Trf("Yazıcı çevrimiçi yapıldı: {0}", p.Name));
                    return Trf("✓ “{0}” çevrimiçi yapıldı. Hâlâ çevrimdışı görünüyorsa yazıcıyı kapatıp aç.", p.Name);
                }
        }
        catch (Exception ex) { return Trf("✗ Değiştirilemedi: {0}", ex.Message); }
        return Tr("✗ Yazıcı bulunamadı.");
    }

    private const string WinKey = @"Software\Microsoft\Windows NT\CurrentVersion\Windows";

    /// <summary>True when Windows picks the default printer itself (the last one used on this network).</summary>
    public static bool WindowsManagesDefault
    {
        get { try { using var k = Registry.CurrentUser.OpenSubKey(WinKey); return k?.GetValue("LegacyDefaultPrinterMode") is not int v || v == 0; } catch { return false; } }
    }

    public static string StopWindowsManaging()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(WinKey);
            k.SetValue("LegacyDefaultPrinterMode", 1, RegistryValueKind.DWord);
            ActionLog.Add(ActionKind.Tweak, Tr("Windows varsayılan yazıcıyı artık kendisi değiştirmiyor"));
            return Tr("✓ Varsayılan yazıcın artık kendiliğinden değişmeyecek.");
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    public static void OpenQueue(PrinterInfo p) => Diags.Open2("rundll32.exe", $"printui.dll,PrintUIEntry /o /n \"{p.Name}\"");

    public static List<Diag> Check()
    {
        var list = new List<Diag> { Diags.Service("Spooler", Tr("Yazdırma hizmeti (Biriktirici)"), Tr("Hiçbir şey yazdırılamaz, yazıcılar görünmez.")) };
        var all = Load();
        var real = all.Where(p => !p.Virtual).ToList();
        if (real.Count == 0)
        {
            list.Add(new Diag(Tr("Yazıcı"), HopState.Warn, all.Count == 0 ? Tr("Hiç yazıcı kurulu değil.") : Tr("Yalnızca sanal yazıcılar var (PDF, XPS). Gerçek yazıcı kurulu değil: yazıcıyı açıp aynı Wi-Fi'ye ya da USB'ye bağla, sonra “Yazıcı ekle”."),
                new DiagFix(Tr("Yazıcı ekle"), () => { Diags.Open("ms-settings:printers"); return Tr("Windows'un yazıcı ayarları açıldı: “Cihaz ekle”ye bas."); })));
        }
        else
        {
            var def = all.FirstOrDefault(p => p.Default);
            var best = real.OrderBy(p => p.Offline).ThenByDescending(p => p.Jobs).First();
            if (def == null || def.Virtual)
                list.Add(new Diag(Tr("Varsayılan yazıcı"), HopState.Warn, def == null ? Tr("Varsayılan yazıcı seçili değil.") : Trf("Varsayılan yazıcı “{0}”: Yazdır'a basınca kâğıda değil dosyaya yazdırılır.", def.Name),
                    new DiagFix(Trf("“{0}” yap", Short(best.Name)), () => SetDefault(best))));
            else list.Add(new Diag(Tr("Varsayılan yazıcı"), HopState.Ok, def.Name));
            if (real.Count > 1 && WindowsManagesDefault)
                list.Add(new Diag(Tr("Varsayılan yazıcı kendiliğinden değişiyor"), HopState.Warn, Tr("Windows varsayılan yazıcıyı en son kullandığına göre değiştiriyor; belgeler beklenmedik yazıcıdan çıkabilir."),
                    new DiagFix(Tr("Değişmesin"), StopWindowsManaging)));
            foreach (var p in real)
            {
                if (p.Offline)
                {
                    string why = p.Reachable == false ? Trf(" Ağda da yanıt vermiyor ({0}): yazıcı açık mı, aynı Wi-Fi'ye bağlı mı? Yazıcının IP adresi değişmiş olabilir.", p.Host)
                        : p.Port.StartsWith("USB", StringComparison.OrdinalIgnoreCase) ? Tr(" USB kablosu takılı ve yazıcı açık mı?") : "";
                    list.Add(new Diag(p.Name, HopState.Bad, Tr("Çevrimdışı görünüyor.") + why, p.WorkOffline ? new DiagFix(Tr("Çevrimiçi yap"), () => SetOnline(p)) : null));
                }
                else if (p.Reachable == false)
                    list.Add(new Diag(p.Name, HopState.Bad, Trf("Ağda yanıt vermiyor ({0}). Yazıcı kapalı olabilir ya da IP adresi değişmiş olabilir: yazıcıyı kaldırıp yeniden ekle.", p.Host)));
                else if (p.ErrorText is string err)
                    list.Add(new Diag(p.Name, p.Error is 3 or 5 ? HopState.Warn : HopState.Bad, Trf("Yazıcı bildiriyor: {0}.", err)));
                else
                    list.Add(new Diag(p.Name, HopState.Ok, $"{p.StateText} · {p.Connection}", new DiagFix(Tr("Deneme sayfası"), () => TestPage(p))));
                if (p.StuckJobs > 0)
                    list.Add(new Diag(Trf("{0}: takılı belgeler", p.Name), HopState.Bad, Trf("Kuyrukta {0} belge var, {1} tanesi takılı. Takılı bir belge arkasındaki her şeyi bekletir.", p.Jobs, p.StuckJobs),
                        new DiagFix(Tr("Kuyruğu temizle"), () => ClearQueue(p), Confirm: Trf("“{0}” kuyruğundaki {1} belge silinsin mi?", p.Name, p.Jobs))));
            }
        }
        foreach (var d in Diags.Devices("PNPClass='PrintQueue' OR PNPClass='Printer'").Where(d => d.Present && d.Problem))
            list.Add(new Diag(d.Name, HopState.Bad, d.CodeText, new DiagFix(Tr("Sürücüyü yeniden yükle"), () => Diags.ReinstallDevice(d), Admin: true)));
        return list;
    }

    private static string Short(string s) => s.Length > 28 ? s[..27] + "…" : s;
}
