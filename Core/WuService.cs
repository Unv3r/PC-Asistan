using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class WuHistoryItem
{
    public DateTime Date { get; init; }
    public string Title { get; init; } = "";
    /// <summary>2 succeeded, 3 succeeded with errors, 4 failed, 5 aborted.</summary>
    public int Result { get; init; }
    public int HResult { get; init; }
    public bool Uninstall { get; init; }
    public string Kb => Regex.Match(Title, @"KB\d{6,8}") is { Success: true } m ? m.Value : "";

    public bool Failed => Result is 4 or 5;
    public string DateText => Date.ToString("d MMM yyyy HH:mm", Loc.Culture);
    public string ResultText => (Uninstall ? Tr("Kaldırma: ") : "") + Result switch { 2 => Tr("Kuruldu"), 3 => Tr("Kısmen kuruldu"), 4 => Tr("Başarısız"), 5 => Tr("İptal edildi"), 1 => Tr("Sürüyor"), _ => "?" };
    public string CodeText => HResult == 0 ? "" : $"0x{HResult:X8}";
    public string Meaning => HResult == 0 ? "" : WuService.Explain(HResult).text;
}

public class WuPending
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public long Size { get; init; }
    public bool Driver { get; init; }
    public bool Hidden { get; set; }
    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "";
    public string KindText => Driver ? Tr("Sürücü") : Tr("Güncelleme");
    public string HiddenText => Hidden ? Tr("Gizli (kurulmayacak)") : "";
}

/// <summary>Windows Update under control: pause, active hours, no surprise restarts, no driver updates, what an error code means,
/// remove or hide a bad update.</summary>
public static class WuService
{
    private const string Ux = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    private const string Pol = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string PolAu = Pol + @"\AU";
    private const string DriverSearch = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching";

    private static object? Get(string key, string name) { try { using var k = Registry.LocalMachine.OpenSubKey(key); return k?.GetValue(name); } catch { return null; } }

    private static void Set(string key, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord)
    {
        using var k = Registry.LocalMachine.CreateSubKey(key);
        k.SetValue(name, value, kind);
    }

    private static void Del(string key, string name) { try { using var k = Registry.LocalMachine.OpenSubKey(key, true); k?.DeleteValue(name, false); } catch { } }

    // ---------------- state ----------------
    public static bool RebootPending
    {
        get
        {
            try
            {
                using var a = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
                using var b = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
                return a != null || b != null;
            }
            catch { return false; }
        }
    }

    public static DateTime? PausedUntil
    {
        get
        {
            if (Get(Ux, "PauseUpdatesExpiryTime") is string s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t))
            {
                var local = t.ToLocalTime();
                return local > DateTime.Now ? local : null;
            }
            return null;
        }
    }

    public static (int start, int end) ActiveHours => (Get(Ux, "ActiveHoursStart") is int s ? s : 8, Get(Ux, "ActiveHoursEnd") is int e ? e : 17);
    public static bool SmartActiveHours => Get(Ux, "SmartActiveHoursState") is int v && v == 1;
    public static bool NoAutoReboot => Get(PolAu, "NoAutoRebootWithLoggedOnUsers") is int v && v == 1;
    public static bool RestartNotify => Get(Ux, "RestartNotificationsAllowed2") is int v && v == 1;
    public static bool NoDrivers => (Get(Pol, "ExcludeWUDriversInQualityUpdate") is int v && v == 1) || (Get(DriverSearch, "SearchOrderConfig") is int s && s == 0);

    // ---------------- changes (admin) ----------------
    public static string Pause(int weeks)
    {
        try
        {
            var now = DateTime.UtcNow;
            var until = now.AddDays(weeks * 7);
            string f(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            foreach (var (s, e) in new[] { ("PauseUpdatesStartTime", "PauseUpdatesExpiryTime"), ("PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime"), ("PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime") })
            {
                Set(Ux, s, f(now), RegistryValueKind.String);
                Set(Ux, e, f(until), RegistryValueKind.String);
            }
            ActionLog.Add(ActionKind.Tweak, Trf("Windows Update {0} hafta duraklatıldı", weeks));
            return Trf("✓ Güncellemeler {0} tarihine kadar duraklatıldı.", until.ToLocalTime().ToString("d MMMM", Loc.Culture));
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    public static string Resume()
    {
        foreach (var n in new[] { "PauseUpdatesStartTime", "PauseUpdatesExpiryTime", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime" })
            Del(Ux, n);
        ActionLog.Add(ActionKind.Tweak, Tr("Windows Update devam ettirildi"));
        return Tr("✓ Güncellemeler yeniden açıldı.");
    }

    public static string SetActiveHours(int start, int end)
    {
        try
        {
            Set(Ux, "ActiveHoursStart", start);
            Set(Ux, "ActiveHoursEnd", end);
            Set(Ux, "SmartActiveHoursState", 0);
            ActionLog.Add(ActionKind.Tweak, Trf("Etkin saatler: {0:00}:00 – {1:00}:00", start, end));
            return Trf("✓ Windows {0:00}:00 ile {1:00}:00 arasında güncelleme için yeniden başlatmaz.", start, end);
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    public static string SetNoAutoReboot(bool on)
    {
        try
        {
            if (on) { Set(PolAu, "NoAutoRebootWithLoggedOnUsers", 1); Set(Ux, "RestartNotificationsAllowed2", 1); }
            else Del(PolAu, "NoAutoRebootWithLoggedOnUsers");
            ActionLog.Add(ActionKind.Tweak, on ? Tr("Oturum açıkken güncelleme için kendiliğinden yeniden başlatma kapatıldı") : Tr("Güncelleme için kendiliğinden yeniden başlatma serbest"));
            return on ? Tr("✓ Sen oturumdayken Windows kendiliğinden yeniden başlatmayacak; yeniden başlatma gerekince bildirim gösterecek.") : Tr("✓ Varsayılana döndü.");
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    public static string SetRestartNotify(bool on)
    {
        try { Set(Ux, "RestartNotificationsAllowed2", on ? 1 : 0); return Tr("✓ Kaydedildi."); }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    public static string SetNoDrivers(bool on)
    {
        try
        {
            if (on) { Set(Pol, "ExcludeWUDriversInQualityUpdate", 1); Set(DriverSearch, "SearchOrderConfig", 0); }
            else { Del(Pol, "ExcludeWUDriversInQualityUpdate"); Set(DriverSearch, "SearchOrderConfig", 1); }
            ActionLog.Add(ActionKind.Tweak, on ? Tr("Windows Update artık sürücü güncellemesi yüklemiyor") : Tr("Windows Update sürücü güncellemelerini yeniden yüklüyor"));
            return on ? Tr("✓ Windows Update artık sürücüleri değiştirmeyecek (ekran kartı, ses kartı gibi sürücüleri kendin güncellersin).") : Tr("✓ Varsayılana döndü.");
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    // ---------------- history ----------------
    public static List<WuHistoryItem> History(int max = 400)
    {
        var list = new List<WuHistoryItem>();
        object? session = null, searcher = null;
        try
        {
            var t = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (t == null) return list;
            dynamic s = session = Activator.CreateInstance(t)!;
            dynamic q = searcher = s.CreateUpdateSearcher();
            int total = q.GetTotalHistoryCount();
            if (total == 0) return list;
            dynamic h = q.QueryHistory(0, Math.Min(total, max));
            int n = h.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic e = h.Item(i);
                try
                {
                    string title = e.Title ?? "";
                    if (title.Length == 0) continue;
                    list.Add(new WuHistoryItem { Date = ((DateTime)e.Date).ToLocalTime(), Title = title, Result = (int)e.ResultCode, HResult = (int)e.HResult, Uninstall = (int)e.Operation == 2 });
                }
                catch { }
                finally { try { Marshal.ReleaseComObject(e); } catch { } }
            }
        }
        catch { }
        finally
        {
            foreach (var o in new[] { searcher, session }) if (o != null) try { Marshal.ReleaseComObject(o); } catch { }
        }
        return list;
    }

    /// <summary>Failed updates that never got installed afterwards (a later success of the same update clears the failure).</summary>
    public static List<(WuHistoryItem last, int times)> OpenFailures(List<WuHistoryItem> hist, int days = 30)
    {
        string Key(WuHistoryItem i) => i.Kb.Length > 0 ? i.Kb : Regex.Replace(i.Title, @"\(.*?\)|\d{4}-\d{2}", "").Trim();
        var res = new List<(WuHistoryItem, int)>();
        foreach (var g in hist.Where(i => !i.Uninstall).GroupBy(Key))
        {
            var ordered = g.OrderByDescending(i => i.Date).ToList();
            var lastOk = ordered.FirstOrDefault(i => i.Result is 2 or 3)?.Date ?? DateTime.MinValue;
            var fails = ordered.Where(i => i.Failed && i.Date > lastOk && i.Date > DateTime.Now.AddDays(-days)).ToList();
            if (fails.Count > 0) res.Add((fails[0], fails.Count));
        }
        return res.OrderByDescending(r => r.Item1.Date).ToList();
    }

    /// <summary>Plain words for a Windows Update error code, and the page that fixes it.</summary>
    public static (string text, string? page) Explain(int hr)
    {
        uint u = unchecked((uint)hr);
        return u switch
        {
            0x800F0922 => (Tr("Güncelleme sistem bölümüne yazılamadı (bölüm dolu) ya da VPN/ağ sorunu. VPN'i kapatıp yeniden dene."), "winrepair"),
            0x80070002 or 0x80070003 => (Tr("Güncelleme dosyaları eksik ya da yarım indi. Çözüm: Windows Update'i sıfırla."), "winrepair"),
            0x800F081F or 0x800F0831 or 0x80073712 or 0x80073701 or 0x800F0988 => (Tr("Windows'un onarım deposu bozuk. Çözüm: Tam sistem onarımı (DISM + SFC)."), "winrepair"),
            0x8024402C or 0x8024401C or 0x80072EFD or 0x80072EE2 or 0x80072F8F or 0x80244022 or 0x8024402F => (Tr("Microsoft'un sunucusuna ulaşılamadı: internet, proxy, VPN ya da yanlış saat. Saati internetle eşitle ve yeniden dene."), "netfix"),
            0x80070643 => (Tr("Kurulum hatası. Çoğu zaman kurtarma bölümü (WinRE) küçük olduğu için olur ve zararsızdır; bir sonraki güncelleme genelde düzeltir."), null),
            0x80070070 or 0x80070027 => (Tr("Diskte yeterli boş yer yok. En az 10–20 GB boşalt."), "space"),
            0x8007000D or 0x80240034 or 0x80246007 or 0x80246008 or 0x80246017 => (Tr("İndirilen güncelleme bozuk. Çözüm: Windows Update'i sıfırla."), "winrepair"),
            0x800705B4 or 0x80240022 => (Tr("İşlem zaman aşımına uğradı. Bilgisayarı yeniden başlatıp tekrar dene."), null),
            0xC1900101 => (Tr("Bir sürücü uyumsuz (genelde ekran kartı, ses kartı ya da antivirüs). Harici aygıtları çıkar, sürücüleri güncelle, sonra yeniden dene."), "hwhealth"),
            0xC1900208 => (Tr("Uyumsuz bir program güncellemeyi engelliyor (çoğunlukla eski antivirüs)."), "apps"),
            0xC1900200 or 0xC1900202 => (Tr("Bilgisayar bu Windows sürümünün en düşük gereksinimlerini karşılamıyor."), null),
            0x80240017 => (Tr("Bu güncelleme bu bilgisayar için geçerli değil; sorun değil."), null),
            0x80070005 => (Tr("Erişim engellendi: antivirüs ya da izin sorunu. Windows Update'i sıfırla."), "winrepair"),
            0x8024200B or 0x8024200D or 0x80242016 => (Tr("Güncelleme yarıda kaldı. Bilgisayarı yeniden başlatıp tekrar dene; olmazsa Windows Update'i sıfırla."), "winrepair"),
            0x80073D02 => (Tr("Güncellenecek uygulama açıktı. Kapatıp yeniden dene."), null),
            _ => (Tr("Bilinen bir açıklaması yok. Önce Windows Update'i sıfırla, olmazsa Tam sistem onarımı."), "winrepair")
        };
    }

    /// <summary>Opens the standalone installer's uninstall for an update (it asks for confirmation itself). Admin.</summary>
    public static string UninstallKb(string kb)
    {
        var num = kb.Replace("KB", "", StringComparison.OrdinalIgnoreCase);
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("wusa.exe", $"/uninstall /kb:{num}") { UseShellExecute = true });
            ActionLog.Add(ActionKind.Uninstall, Trf("Güncelleme kaldırma başlatıldı: {0}", kb));
            return Trf("Windows “{0}” güncellemesini kaldırmak için onay isteyecek. Kaldırılamıyorsa bu güncelleme Windows'un kalıcı bir parçasıdır.", kb);
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    // ---------------- pending / hide ----------------
    public static List<WuPending> Pending(bool hidden, out string? error)
    {
        error = null;
        var list = new List<WuPending>();
        object? session = null;
        try
        {
            var t = Type.GetTypeFromProgID("Microsoft.Update.Session")!;
            dynamic s = session = Activator.CreateInstance(t)!;
            dynamic q = s.CreateUpdateSearcher();
            dynamic r = q.Search(hidden ? "IsInstalled=0 and IsHidden=1" : "IsInstalled=0 and IsHidden=0");
            int n = r.Updates.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic u = r.Updates.Item(i);
                long size = 0;
                try { size = (long)(decimal)u.MaxDownloadSize; } catch { }
                list.Add(new WuPending { Id = u.Identity.UpdateID, Title = u.Title, Size = size, Driver = (int)u.Type == 2, Hidden = u.IsHidden });
            }
        }
        catch (Exception ex) { error = ex.Message; }
        finally { if (session != null) try { Marshal.ReleaseComObject(session); } catch { } }
        return list;
    }

    /// <summary>Hides (or shows again) an update so Windows doesn't install it. Admin.</summary>
    public static string Hide(WuPending p, bool hide)
    {
        object? session = null;
        try
        {
            var t = Type.GetTypeFromProgID("Microsoft.Update.Session")!;
            dynamic s = session = Activator.CreateInstance(t)!;
            dynamic q = s.CreateUpdateSearcher();
            dynamic r = q.Search($"UpdateID='{p.Id}'");
            if (r.Updates.Count == 0) return Tr("✗ Güncelleme bulunamadı.");
            dynamic u = r.Updates.Item(0);
            u.IsHidden = hide;
            p.Hidden = hide;
            ActionLog.Add(ActionKind.Tweak, hide ? Trf("Güncelleme gizlendi: {0}", p.Title) : Trf("Güncelleme yeniden gösterildi: {0}", p.Title));
            return hide ? Trf("✓ “{0}” gizlendi; Windows onu kurmayacak.", p.Title) : Trf("✓ “{0}” yeniden kurulabilir.", p.Title);
        }
        catch (COMException ex) when (unchecked((uint)ex.HResult) == 0x80070005) { return Tr("✗ Yönetici modu gerekir."); }
        catch (Exception ex) { return "✗ " + ex.Message; }
        finally { if (session != null) try { Marshal.ReleaseComObject(session); } catch { } }
    }

    // ---------------- checks ----------------
    public static List<Diag> Check(List<WuHistoryItem> hist)
    {
        var list = new List<Diag>();
        var mode = Get(@"SYSTEM\CurrentControlSet\Services\wuauserv", "Start") is int st ? st : 3;
        list.Add(mode == 4
            ? new Diag(Tr("Windows Update hizmeti"), HopState.Bad, Tr("Kapatılmış (devre dışı): güvenlik güncellemeleri gelmiyor."), new DiagFix(Tr("Aç"), () =>
            {
                var err = ServicesService.SetStartMode("wuauserv", "demand", "disabled", log: true);
                return err == null ? Tr("✓ Windows Update hizmeti açıldı.") : "✗ " + err;
            }, Admin: true))
            : new Diag(Tr("Windows Update hizmeti"), HopState.Ok, Tr("Açık.")));

        if (RebootPending)
            list.Add(new Diag(Tr("Yeniden başlatma bekliyor"), HopState.Warn, Tr("Kurulan güncellemelerin tamamlanması için bilgisayarın yeniden başlatılması gerekiyor. Uygun bir zamanda yeniden başlat."),
                new DiagFix(Tr("Şimdi yeniden başlat"), () => { Shell.Run("shutdown.exe", "/r /t 5", null, 10_000); return Tr("Bilgisayar 5 saniye içinde yeniden başlıyor…"); },
                    Confirm: Tr("Bilgisayar şimdi yeniden başlatılsın mı? Açık belgelerini kaydet."))));

        if (PausedUntil is DateTime pu)
            list.Add(new Diag(Tr("Güncellemeler duraklatıldı"), (pu - DateTime.Now).TotalDays > 21 ? HopState.Warn : HopState.Ok, Trf("{0} tarihine kadar güncelleme gelmeyecek.", pu.ToString("d MMMM", Loc.Culture)),
                new DiagFix(Tr("Devam et"), Resume, Admin: true)));

        var fails = OpenFailures(hist);
        if (fails.Count == 0)
        {
            var lastOk = hist.Where(h => h.Result == 2 && !h.Uninstall && !h.Title.Contains("Defender", StringComparison.OrdinalIgnoreCase)).Select(h => (DateTime?)h.Date).FirstOrDefault();
            list.Add(new Diag(Tr("Başarısız güncelleme"), HopState.Ok, Tr("Son 30 günde kurulamayan güncelleme yok.") + (lastOk is DateTime d ? Trf(" Son kurulan: {0}.", Fmt.Ago(d)) : "")));
        }
        foreach (var (f, times) in fails.Take(5))
        {
            var (text, page) = Explain(f.HResult);
            list.Add(new Diag(Trf("Kurulamadı: {0}", Short(f.Title)), times >= 2 ? HopState.Bad : HopState.Warn,
                Trf("{0} kez denendi, son hata {1}. {2}", times, f.CodeText, text),
                page != null ? new DiagFix(page == "winrepair" ? Tr("Onarıma git") : Tr("Çözüme git"), () => Go(page)) : null));
        }

        var free = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").AvailableFreeSpace;
        if (free < 10L * 1073741824)
            list.Add(new Diag(Tr("Boş alan"), free < 5L * 1073741824 ? HopState.Bad : HopState.Warn, Trf("Sistem sürücüsünde {0} boş. Büyük güncellemeler için en az 10–20 GB gerekir.", Fmt.Bytes(free)),
                new DiagFix(Tr("Yer aç"), () => Go("clean"))));

        if (!NoAutoReboot)
            list.Add(new Diag(Tr("Habersiz yeniden başlatma"), HopState.Warn, Tr("Windows güncelleme için, sen bilgisayar başında değilken (örneğin gece) açık belgelerle birlikte yeniden başlatabilir."),
                new DiagFix(Tr("Engelle"), () => SetNoAutoReboot(true), Admin: true)));
        else list.Add(new Diag(Tr("Habersiz yeniden başlatma"), HopState.Ok, Tr("Engellendi: sen oturumdayken Windows kendiliğinden yeniden başlatmaz.")));
        return list;
    }

    private static string Go(string page)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() => { if (System.Windows.Application.Current.MainWindow is PCAsistan.MainWindow mw) mw.Open(page); });
        return "";
    }

    private static string Short(string s) => s.Length > 70 ? s[..69] + "…" : s;
}
