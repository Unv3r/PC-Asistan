namespace PCAsistan.Core;

/// <summary>A warning found in the background: shown as a notification that opens the page that fixes it.</summary>
public record Alert(string Kind, string Subject, string Title, string Text, string Page);

/// <summary>
/// Watches the computer in the background and warns before a problem gets serious: a drive about to fill up,
/// a failing disk, a program wearing the computer out, updates that keep failing, hardware errors, a new device problem,
/// protection turned off. Each kind can be turned off; the same warning isn't repeated for a while.
/// </summary>
public static class AlertService
{
    /// <summary>Kinds of warnings, for the settings list.</summary>
    public static readonly (string key, string title, string text)[] Kinds =
    {
        ("spacefill", "Disk yakında dolacak", "Dolma hızına göre bir hafta içinde dolacak bir sürücü olursa"),
        ("disk", "Disk sağlığı bozuldu", "Bir diskin kalan ömrü azalırsa ya da okuma/yazma hatası verirse (SMART)"),
        ("hog", "Bir program bilgisayarı yoruyor", "Aynı program 15 dakika boyunca işlemciyi ya da belleği doldurursa"),
        ("updates", "Güncellemeler kurulamıyor", "Son bir haftada Windows güncellemeleri tekrar tekrar kurulamazsa"),
        ("hwerr", "Mavi ekran ve donanım hataları", "Mavi ekran, beklenmedik kapanma ya da donanım hatası olursa"),
        ("devices", "Aygıt sorunu", "Windows'un çalıştıramadığı yeni bir aygıt çıkarsa"),
        ("protect", "Koruma kapandı", "Virüs koruması ya da güvenlik duvarı kapanırsa"),
    };

    public static bool IsOn(string kind) => AppSettings.Current.AlertsEnabled && !AppSettings.Current.AlertsOff.Contains(kind);

    public static void SetOn(string kind, bool on)
    {
        var l = AppSettings.Current.AlertsOff;
        l.Remove(kind);
        if (!on) l.Add(kind);
        AppSettings.Current.Save();
    }

    private static readonly Dictionary<string, DateTime> LastRun = new();

    /// <summary>Is a check due (each has its own pace: cheap ones often, slow ones a few times a day).</summary>
    private static bool Due(string kind, double minutes)
    {
        if (!IsOn(kind)) return false;
        if (LastRun.TryGetValue(kind, out var t) && (DateTime.Now - t).TotalMinutes < minutes) return false;
        LastRun[kind] = DateTime.Now;
        return true;
    }

    /// <summary>Has this exact warning been shown within the given hours? If not, remember it as shown now.</summary>
    private static bool Fresh(string kind, string subject, double hours)
    {
        var key = kind + "|" + subject;
        var last = AppSettings.Current.AlertLast;
        if (last.TryGetValue(key, out var t) && (DateTime.Now - t).TotalHours < hours) return false;
        last[key] = DateTime.Now;
        // drop old entries so the settings file doesn't grow
        foreach (var k in last.Where(p => (DateTime.Now - p.Value).TotalDays > 60).Select(p => p.Key).ToList()) last.Remove(k);
        AppSettings.Current.Save();
        return true;
    }

    /// <summary>Runs the checks that are due. Call from a background thread every few minutes.</summary>
    public static List<Alert> Check()
    {
        var res = new List<Alert>();
        if (!AppSettings.Current.AlertsEnabled) return res;
        void Try(Action a) { try { a(); } catch (Exception ex) { CrashLog.Write("alert", ex); } }

        if (Due("hog", 5)) Try(() => Hog(res));
        if (Due("spacefill", 360)) Try(() => SpaceFill(res));
        if (Due("disk", 720)) Try(() => Disk(res));
        if (Due("updates", 720)) Try(() => Updates(res));
        if (Due("hwerr", 60)) Try(() => HwErrors(res));
        if (Due("devices", 120)) Try(() => Devices(res));
        if (Due("protect", 30)) Try(() => Protection(res));
        return res;
    }

    private static void Hog(List<Alert> res)
    {
        if (!PerfService.Running || GameModeService.ActiveGame != null) return;
        var mins = PerfService.Minutes(DateTime.Now.AddMinutes(-16), DateTime.Now);
        if (mins.Count < 12) return;
        bool Skip(string n) => n.Length == 0 || PerfService.IsWindowsBackground(n) || n.Equals("PCAsistan", StringComparison.OrdinalIgnoreCase);
        // the same program on top of a busy processor for most of the last 15 minutes
        var cpu = mins.Where(m => m.Cpu >= 70 && m.TopCpuPct >= 35 && !Skip(m.TopCpu)).GroupBy(m => m.TopCpu, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).FirstOrDefault();
        if (cpu != null && cpu.Count() >= 12)
        {
            if (Fresh("hog", cpu.Key, 3))
                res.Add(new("hog", cpu.Key, Trf("{0} bilgisayarı yoruyor", cpu.Key),
                    Trf("15 dakikadır işlemcinin yaklaşık %{0:0}'ini kullanıyor. Neden Yavaş? sayfasından kapatabilirsin.", cpu.Average(m => m.TopCpuPct)), "slow"));
            return;
        }
        var mem = mins.Where(m => m.Ram >= 90 && !Skip(m.TopMem)).GroupBy(m => m.TopMem, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).FirstOrDefault();
        if (mem != null && mem.Count() >= 12 && Fresh("hog", "mem:" + mem.Key, 3))
            res.Add(new("hog", mem.Key, Tr("Bellek dolu"),
                Trf("15 dakikadır bellek %{0:0} dolu; en çok {1} kullanıyor ({2}).", mem.Average(m => m.Ram), mem.Key, Fmt.Bytes(mem.Max(m => m.TopMemBytes))), "slow"));
    }

    private static void SpaceFill(List<Alert> res)
    {
        foreach (var v in SystemInfo.Volumes())
        {
            var t = SpaceService.Trend(v);
            if (t.FullOn is not DateTime full) continue;
            int days = Math.Max(0, (int)(full - DateTime.Today).TotalDays);
            if (days > 7 || !Fresh("spacefill", v.Name, 72)) continue;
            res.Add(new("spacefill", v.Name, Trf("{0} yakında dolacak", v.Title),
                Trf("Günde yaklaşık {0:0.#} GB doluyor; bu hızla {1} gün içinde yer kalmayacak ({2} boş).", t.GbPerDay, days, Fmt.Bytes(v.Free)), "space"));
        }
    }

    private static void Disk(List<Alert> res)
    {
        foreach (var d in HwHealthService.Disks().Where(d => d.State is HopState.Bad or HopState.Warn))
        {
            var why = new List<string>();
            if (d.Status == 2) why.Add(Tr("Windows diski sağlıksız olarak işaretledi"));
            else if (d.Status == 1) why.Add(Tr("Windows disk için uyarı veriyor"));
            if (d.ReadErrors > 0 || d.WriteErrors > 0) why.Add(Trf("{0:0} okuma / {1:0} yazma hatası", d.ReadErrors ?? 0, d.WriteErrors ?? 0));
            if (d.Wear >= 70) why.Add(Trf("ömrünün %{0:0}'i kullanılmış", d.Wear));
            if (d.Temp >= 65) why.Add(Trf("{0:0} °C", d.Temp));
            if (why.Count == 0 || !Fresh("disk", d.Name + string.Join(",", why.Count), 48)) continue;
            res.Add(new("disk", d.Name, Trf("Disk uyarısı: {0}", d.Name),
                string.Join(", ", why) + (d.State == HopState.Bad ? Tr(". Önemli dosyalarını hemen yedekle.") : "."), "hwhealth"));
        }
    }

    private static void Updates(List<Alert> res)
    {
        int n = RepairService.FailedUpdates(7);
        if (n >= 3 && Fresh("updates", "", 72))
            res.Add(new("updates", "", Tr("Windows güncellemeleri kurulamıyor"),
                Trf("Son bir haftada {0} güncelleme kurulamadı. Windows Onarımı'ndaki “Windows Update'i sıfırla” genelde çözer.", n), "winrepair"));
    }

    private static void HwErrors(List<Alert> res)
    {
        var e = HwHealthService.Events(1);
        var parts = new List<string>();
        if (e.BlueScreens > 0) parts.Add(Trf("{0} mavi ekran", e.BlueScreens));
        if (e.Shutdowns > 0) parts.Add(Trf("{0} beklenmedik kapanma", e.Shutdowns));
        if (e.Whea > 0) parts.Add(Trf("{0} donanım hatası", e.Whea));
        if (e.DiskErrors > 0) parts.Add(Trf("{0} disk hatası", e.DiskErrors));
        if (parts.Count == 0 || !Fresh("hwerr", "", 20)) return;
        res.Add(new("hwerr", "", Tr("Son 24 saatte sorun yaşandı"), string.Join(", ", parts) + Tr(". Ayrıntılar Donanım Sağlığı'nda."), "hwhealth"));
    }

    private static void Devices(List<Alert> res)
    {
        // Only devices that weren't already broken before (no warning for something the user has lived with for months)
        var last = AppSettings.Current.AlertLast;
        bool first = !last.ContainsKey("devices|init");
        foreach (var d in HwHealthService.Devices())
        {
            var key = "devices|" + d.Id;
            bool known = last.ContainsKey(key);
            last[key] = DateTime.Now;   // still broken: keep it known (a device fixed and broken again later warns again)
            if (first || known) continue;
            res.Add(new("devices", d.Id, Trf("Aygıt çalışmıyor: {0}", d.Name), d.CodeText + Tr(". Donanım Sağlığı'ndan yeniden başlatabilirsin."), "hwhealth"));
        }
        last["devices|init"] = DateTime.Now;
        AppSettings.Current.Save();
    }

    private static void Protection(List<Alert> res)
    {
        foreach (var c in SecurityService.Checks().Where(c => c.Level == 2 && (c.Title == Tr("Virüs koruması") || c.Title == Tr("Gerçek zamanlı koruma") || c.Title == Tr("Güvenlik duvarı"))))
            if (Fresh("protect", c.Title, 12))
                res.Add(new("protect", c.Title, Trf("{0} kapalı", c.Title), c.Detail, "security"));
    }
}
