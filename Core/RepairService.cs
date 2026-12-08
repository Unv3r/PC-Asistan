using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>A Windows repair the user can run from the Windows Repair page.</summary>
public record WinRepair(string Key, string Icon, string Title, string Text, string Duration, bool Admin);

/// <summary>One result of the quick health check.</summary>
public record RepairCheck(string Title, HopState State, string Detail, string? Suggest);

/// <summary>
/// Windows repairs (system files, component store, disk, Windows Update, icon cache, search index, print queue, clock)
/// with live output. One repair at a time; its state lives here so the page can come and go while it runs.
/// </summary>
public static class RepairService
{
    public static readonly WinRepair[] Repairs =
    {
        new("full", "\uE90F", Tr("Tam sistem onarımı (DISM + SFC)"), Tr("Önce Windows'un onarım kaynağını (bileşen deposu) düzeltir, sonra bozuk ya da eksik sistem dosyalarını onunla değiştirir. Garip hatalar, açılmayan ayarlar, çöken Windows bileşenleri için ilk adım."), Tr("20–40 dk"), true),
        new("sfc", "\uE9F5", Tr("Sistem dosyalarını denetle (SFC)"), Tr("Korunan Windows dosyalarını tek tek kontrol eder, bozuk olanları onarır."), Tr("10–20 dk"), true),
        new("dism", "\uE895", Tr("Windows görüntüsünü onar (DISM)"), Tr("Bileşen deposundaki bozulmaları Windows Update'ten indirerek düzeltir. İnternet gerekir."), Tr("10–30 dk"), true),
        new("chkdsk", "\uEDA2", Tr("Diski denetle"), Tr("Sistem sürücüsündeki dosya sistemi hatalarını Windows çalışırken tarar. Onarım gerekirse bir sonraki açılışa planlar."), Tr("2–10 dk"), true),
        new("wu", "\uE895", Tr("Windows Update'i sıfırla"), Tr("Güncellemeler takılıyor ya da hata veriyorsa: güncelleme hizmetlerini durdurur, indirme önbelleğini (SoftwareDistribution, catroot2) yeniden oluşturur ve hizmetleri başlatır."), Tr("1 dk"), true),
        new("icons", "\uE8B9", Tr("Simge ve küçük resim önbelleğini yenile"), Tr("Boş ya da yanlış görünen simgeler, eski küçük resimler için. Gezgin birkaç saniye kapanıp açılır."), Tr("10 sn"), false),
        new("search", "\uE721", Tr("Windows Arama dizinini yeniden oluştur"), Tr("Başlat menüsü ya da Gezgin araması dosyaları bulamıyorsa. Dizin arka planda baştan oluşturulur (birkaç saat sürebilir, bu sırada arama eksik sonuç verir)."), Tr("1 dk"), true),
        new("spool", "\uE749", Tr("Yazdırma kuyruğunu temizle"), Tr("Yazıcıda takılı kalan, silinmeyen belgeler için. Kuyruktaki bütün işler silinir."), Tr("10 sn"), true),
        new("time", "\uE823", Tr("Saati internetle eşitle"), Tr("Saat yanlışsa web siteleri “bağlantınız gizli değil” hatası verir, oturum açma bozulur."), Tr("10 sn"), true),
        new("store", "\uE719", Tr("Microsoft Store önbelleğini sıfırla"), Tr("Store açılmıyor ya da uygulama indirmiyorsa. Kurulu uygulamalara dokunmaz."), Tr("30 sn"), false),
    };

    // ---------------- running state ----------------
    private static readonly StringBuilder _log = new();
    private static readonly object Gate = new();
    public static string? Running { get; private set; }
    public static double? Percent { get; private set; }
    public static string Log { get { lock (Gate) return _log.ToString(); } }
    /// <summary>A new output line (or null when only the state changed).</summary>
    public static event Action<string?>? Output;

    private static void Line(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return;
        s = s.TrimEnd();
        // DISM/SFC redraw a progress bar on one line: take the percentage, don't flood the log
        // "[====   18.4%   ]" (DISM), "Verification 45% complete." / "Doğrulama %45 tamamlandı." (SFC)
        var m = Regex.Match(s, @"(\d{1,3}(?:[.,]\d)?)\s*%|%\s*(\d{1,3})");
        bool progress = m.Success && (s.Contains('[') || s.Length < 70);
        if (progress && double.TryParse((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace(',', '.'),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pct))
        {
            Percent = Math.Clamp(pct, 0, 100);
            Output?.Invoke(null);
            return;
        }
        lock (Gate) _log.AppendLine(s);
        Output?.Invoke(s);
    }

    private static void Say(string s) => Line("» " + s);

    private static int Exec(string exe, string args, Encoding? enc = null, int timeoutMin = 90)
    {
        Say($"{Path.GetFileName(exe)} {args}");
        var r = Shell.Run(exe, args, enc, timeoutMin * 60_000, l => Line(l.Replace("\0", "")));
        return r.ExitCode;
    }

    /// <summary>Runs a repair; returns a one-line summary. Only one at a time.</summary>
    public static async Task<string> Run(WinRepair r)
    {
        lock (Gate)
        {
            if (Running != null) return Tr("Başka bir onarım sürüyor.");
            Running = r.Key; Percent = null;
            _log.Clear();
        }
        Output?.Invoke(null);
        string result;
        try { result = await Task.Run(() => Do(r.Key)); }
        catch (Exception ex) { result = ex.Message; }
        lock (Gate) { Running = null; Percent = null; }
        Line("");
        Say(result);
        ActionLog.Add(ActionKind.Other, r.Title, result);
        Output?.Invoke(null);
        return result;
    }

    private static string Sys32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    private static string Do(string key)
    {
        switch (key)
        {
            case "full":
            {
                var d = Dism();
                Line("");
                var s = Sfc();
                return d + " " + s;
            }
            case "sfc": return Sfc();
            case "dism": return Dism();
            case "chkdsk":
            {
                var drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
                int code = Exec(Sys32("chkdsk.exe"), $"{drive} /scan");
                return code == 0 ? Tr("✓ Diskte hata bulunmadı.") : code == 1 ? Tr("Hatalar bulundu ve düzeltildi.")
                    : Tr("Diskte düzeltilmesi gereken hatalar var. Bilgisayarı yeniden başlatınca Windows onarır (ya da komut isteminde “chkdsk C: /spotfix” çalıştır).");
            }
            case "wu": return ResetUpdate();
            case "icons": return Icons();
            case "search": return Search();
            case "spool":
            {
                Exec(Sys32("net.exe"), "stop spooler /y");
                int n = 0;
                var dir = Path.Combine(Environment.SystemDirectory, @"spool\PRINTERS");
                try { foreach (var f in Directory.EnumerateFiles(dir)) try { File.Delete(f); n++; } catch { } } catch { }
                Exec(Sys32("net.exe"), "start spooler");
                return Trf("✓ Yazdırma kuyruğu temizlendi ({0} dosya).", n);
            }
            case "time":
            {
                Exec(Sys32("net.exe"), "start w32time");
                Exec(Sys32("w32tm.exe"), "/config /update");
                int code = Exec(Sys32("w32tm.exe"), "/resync /force");
                return code == 0 ? Trf("✓ Saat eşitlendi: {0:HH:mm:ss}.", DateTime.Now) : Tr("Saat eşitlenemedi; internet bağlantısını kontrol et.");
            }
            case "store":
            {
                Say("wsreset.exe");
                try { Process.Start(new ProcessStartInfo("wsreset.exe") { UseShellExecute = true }); } catch (Exception ex) { return ex.Message; }
                return Tr("✓ Store önbelleği sıfırlanıyor; bitince Store kendiliğinden açılır.");
            }
        }
        return "";
    }

    private static string Sfc()
    {
        // sfc writes UTF-16 when its output is redirected
        int code = Exec(Sys32("sfc.exe"), "/scannow", Encoding.Unicode);
        var log = Log;
        if (Regex.IsMatch(log, @"(?i)did not find any integrity violations|bütünlük ihlali bulmadı|herhangi bir bütünlük")) return Tr("✓ SFC: sistem dosyaları sağlam.");
        if (Regex.IsMatch(log, @"(?i)successfully repaired|başarıyla onardı")) return Tr("✓ SFC: bozuk dosyalar bulundu ve onarıldı. Bilgisayarı yeniden başlat.");
        if (Regex.IsMatch(log, @"(?i)unable to fix|bazılarını düzeltemedi|onaramadı")) return Tr("✗ SFC bazı dosyaları onaramadı: önce “Windows görüntüsünü onar (DISM)”, sonra SFC'yi tekrar çalıştır.");
        if (Regex.IsMatch(log, @"(?i)pending repair|bekleyen bir sistem onarımı")) return Tr("Bekleyen bir onarım var: bilgisayarı yeniden başlatıp tekrar dene.");
        return code == 0 ? Tr("SFC tamamlandı.") : Trf("SFC tamamlandı (kod {0}).", code);
    }

    private static string Dism()
    {
        int code = Exec(Sys32("dism.exe"), "/Online /Cleanup-Image /RestoreHealth /English");
        return code == 0 ? Tr("✓ DISM: Windows görüntüsü sağlam / onarıldı.")
            : Trf("✗ DISM onarımı tamamlayamadı (kod {0}). İnternet bağlantısını kontrol edip tekrar dene.", code);
    }

    private static string ResetUpdate()
    {
        string[] services = { "wuauserv", "bits", "cryptsvc", "msiserver", "usosvc" };
        foreach (var s in services) Exec(Sys32("net.exe"), $"stop {s} /y");
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        int moved = 0;
        foreach (var (dir, label) in new[] { (Path.Combine(win, "SoftwareDistribution"), "SoftwareDistribution"), (Path.Combine(Environment.SystemDirectory, "catroot2"), "catroot2") })
        {
            try
            {
                var old = dir + ".old";
                if (Directory.Exists(old)) { Say(Trf("{0}.old siliniyor", label)); Shell.DeleteFolder(old); }
                if (Directory.Exists(dir)) { Directory.Move(dir, old); moved++; Say(Trf("{0} → {0}.old", label)); }
            }
            catch (Exception ex) { Say(Trf("{0} taşınamadı: {1}", label, ex.Message)); }
        }
        foreach (var s in services.Reverse()) Exec(Sys32("net.exe"), $"start {s}");
        return moved > 0 ? Tr("✓ Windows Update sıfırlandı. Ayarlar > Windows Update'ten “Güncellemeleri denetle”ye bas; ilk arama biraz uzun sürebilir.")
            : Tr("Windows Update önbelleği taşınamadı (dosyalar kullanımda olabilir). Bilgisayarı yeniden başlatıp tekrar dene.");
    }

    private static string Icons()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Say(Tr("Windows Gezgini kapatılıyor"));
        foreach (var p in Process.GetProcessesByName("explorer")) using (p) try { p.Kill(); } catch { }
        Thread.Sleep(1000);
        int n = 0;
        var files = new List<string> { Path.Combine(local, "IconCache.db") };
        var exp = Path.Combine(local, @"Microsoft\Windows\Explorer");
        try { files.AddRange(Directory.EnumerateFiles(exp, "iconcache_*.db")); files.AddRange(Directory.EnumerateFiles(exp, "thumbcache_*.db")); } catch { }
        foreach (var f in files) try { if (File.Exists(f)) { File.Delete(f); n++; } } catch { }
        Say(Trf("{0} önbellek dosyası silindi", n));
        Thread.Sleep(500);
        if (Process.GetProcessesByName("explorer").Length == 0)
            try { Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true }); } catch { }
        return Tr("✓ Simge önbelleği yenilendi. Bazı simgeler ilk açılışta birkaç saniye geç görünebilir.");
    }

    private static string Search()
    {
        Exec(Sys32("net.exe"), "stop wsearch /y");
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Search", true);
            k?.SetValue("SetupCompletedSuccessfully", 0, RegistryValueKind.DWord);
            Say(Tr("Dizin sıfırlama işaretlendi"));
        }
        catch (Exception ex) { Say(ex.Message); }
        int code = Exec(Sys32("net.exe"), "start wsearch");
        return code == 0 ? Tr("✓ Arama dizini baştan oluşturuluyor; arka planda birkaç saat sürebilir.") : Tr("Windows Arama hizmeti başlatılamadı.");
    }

    // ---------------- quick health check ----------------
    /// <summary>How many Windows updates failed to install in the last given days.</summary>
    public static int FailedUpdates(int days)
    {
        int failed = 0;
        try
        {
            using var rd = new System.Diagnostics.Eventing.Reader.EventLogReader(new System.Diagnostics.Eventing.Reader.EventLogQuery("System",
                System.Diagnostics.Eventing.Reader.PathType.LogName, $"*[System[Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and EventID=20 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            // Store app updates that failed because the app was open (0x80073D02) are not Windows Update failures
            for (System.Diagnostics.Eventing.Reader.EventRecord? e; failed < 500 && (e = rd.ReadEvent()) != null; e.Dispose())
            {
                string code = "", title = "";
                try { code = e.Properties[0].Value?.ToString() ?? ""; title = e.Properties[1].Value?.ToString() ?? ""; } catch { }
                if (code == "-2147009278" || Regex.IsMatch(title, @"^[0-9A-Z]{12}-")) continue;
                failed++;
            }
        }
        catch { }
        return failed;
    }

    public static List<RepairCheck> Check()
    {
        var list = new List<RepairCheck>();
        bool admin = Sys.IsAdmin;

        // component store
        if (admin)
        {
            var r = Shell.Run(Sys32("dism.exe"), "/Online /Cleanup-Image /CheckHealth /English", null, 120_000);
            if (Regex.IsMatch(r.Output, "No component store corruption detected", RegexOptions.IgnoreCase))
                list.Add(new(Tr("Windows bileşen deposu"), HopState.Ok, Tr("Bozulma kaydı yok."), null));
            else if (Regex.IsMatch(r.Output, "repairable", RegexOptions.IgnoreCase))
                list.Add(new(Tr("Windows bileşen deposu"), HopState.Bad, Tr("Bozulma var ama onarılabilir."), "full"));
            else
                list.Add(new(Tr("Windows bileşen deposu"), HopState.Warn, Tr("Durum okunamadı."), "dism"));
        }
        else list.Add(new(Tr("Windows bileşen deposu"), HopState.Skipped, Tr("Kontrol için yönetici modu gerekir."), null));

        // disk dirty bit
        var drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
        if (admin)
        {
            var r = Shell.Run(Sys32("fsutil.exe"), $"dirty query {drive}", null, 20_000);
            bool dirty = Regex.IsMatch(r.Output, @"(?i)\bis dirty\b|kirli\b(?!\s*değil)") && !Regex.IsMatch(r.Output, @"(?i)not dirty|kirli değil");
            list.Add(new(Trf("{0} dosya sistemi", drive), dirty ? HopState.Bad : HopState.Ok,
                dirty ? Tr("Windows bu sürücüyü “onarılmalı” olarak işaretlemiş.") : Tr("Onarım işareti yok."), dirty ? "chkdsk" : null));
        }

        // Windows Update services
        string? Start(string svc)
        {
            try { using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{svc}"); return k?.GetValue("Start")?.ToString(); } catch { return null; }
        }
        var off = new[] { ("wuauserv", "Windows Update"), ("bits", "BITS"), ("cryptsvc", Tr("Şifreleme")) }.Where(s => Start(s.Item1) == "4").Select(s => s.Item2).ToList();
        list.Add(new(Tr("Güncelleme hizmetleri"), off.Count > 0 ? HopState.Bad : HopState.Ok,
            off.Count > 0 ? Trf("Devre dışı bırakılmış: {0}. Güncellemeler gelmez.", string.Join(", ", off)) : Tr("Çalışabilir durumda."), off.Count > 0 ? "wu" : null));

        // failed updates in the last 30 days
        int failed = FailedUpdates(30);
        list.Add(new(Tr("Windows Update"), failed >= 3 ? HopState.Warn : HopState.Ok,
            failed > 0 ? Trf("Son 30 günde {0} güncelleme kurulamadı.", failed) : Tr("Son 30 günde başarısız güncelleme yok."), failed >= 3 ? "wu" : null));

        // pending reboot
        bool pending = false;
        try { pending = SecurityService.RebootPending(); } catch { }
        list.Add(new(Tr("Yeniden başlatma"), pending ? HopState.Warn : HopState.Ok,
            pending ? Tr("Bir güncelleme yeniden başlatma bekliyor; onarımlardan önce yeniden başlatmak iyi olur.") : Tr("Bekleyen yok."), null));

        // clock: compare with an internet server's Date header
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            using var resp = http.Send(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Head, "https://www.microsoft.com"));
            if (resp.Headers.Date is DateTimeOffset d)
            {
                var diff = Math.Abs((DateTimeOffset.UtcNow - d).TotalSeconds);
                list.Add(new(Tr("Sistem saati"), diff > 120 ? HopState.Bad : diff > 30 ? HopState.Warn : HopState.Ok,
                    diff > 30 ? Trf("Saat {0:0} saniye kaymış.", diff) : Tr("Doğru."), diff > 30 ? "time" : null));
            }
        }
        catch { }
        return list;
    }
}
