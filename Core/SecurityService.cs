using System.Management;
using System.Windows;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class SecurityCheck
{
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    /// <summary>0 = iyi, 1 = dikkat, 2 = sorun, -1 = bilinmiyor</summary>
    public int Level { get; init; }
    public string? Action { get; init; }
    public string? ActionText { get; init; }
    public string Color => Level switch { 0 => "#3DD68C", 1 => "#F5B83D", 2 => "#FF5D6C", _ => "#9AA0AE" };
    public string Icon => Level switch { 0 => "\uE73E", 1 => "\uE7BA", 2 => "\uE711", _ => "\uE9CE" };
    public Visibility ActionVisibility => Action == null ? Visibility.Collapsed : Visibility.Visible;
}

public class RestorePoint
{
    public DateTime Time { get; init; }
    public string Description { get; init; } = "";
    public string TimeText => Time.ToString("dd.MM.yyyy HH:mm");
    public string AgoText => Fmt.Ago(Time);
}

/// <summary>Windows güvenlik durumu özeti ve sistem geri yükleme noktaları.</summary>
public static class SecurityService
{
    private static IEnumerable<ManagementObject> Wmi(string ns, string q)
    {
        var list = new List<ManagementObject>();
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(ns), new ObjectQuery(q));
            foreach (ManagementObject o in s.Get()) list.Add(o);
        }
        catch { }
        return list;
    }

    public static List<SecurityCheck> Checks()
    {
        var list = new List<SecurityCheck>();

        // Virüs koruması
        var avs = Wmi(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct").ToList();
        var def = Wmi(@"root\Microsoft\Windows\Defender", "SELECT AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureLastUpdated, QuickScanEndTime, FullScanEndTime FROM MSFT_MpComputerStatus").FirstOrDefault();
        var activeAv = avs.FirstOrDefault(a => ((Convert.ToInt64(a["productState"] ?? 0) >> 12) & 0xF) == 1);
        bool rt = def != null && def["RealTimeProtectionEnabled"] is bool b && b;
        if (activeAv != null)
        {
            string name = activeAv["displayName"]?.ToString() ?? Tr("Virüs koruması");
            bool upToDate = ((Convert.ToInt64(activeAv["productState"] ?? 0) >> 4) & 0xF) == 0;
            list.Add(new SecurityCheck
            {
                Title = Tr("Virüs koruması"),
                Detail = Trf("{0} açık", name) + (upToDate ? Tr(" ve güncel.") : Tr(", ancak tanımları eski görünüyor.")),
                Level = upToDate ? 0 : 1, Action = "windowsdefender:", ActionText = Tr("Windows Güvenliği")
            });
        }
        else
        {
            list.Add(new SecurityCheck { Title = Tr("Virüs koruması"), Detail = avs.Count == 0 ? Tr("Durum okunamadı.") : Tr("Gerçek zamanlı koruma kapalı!"), Level = avs.Count == 0 ? -1 : 2, Action = "windowsdefender:", ActionText = Tr("Aç") });
        }

        if (def != null)
        {
            DateTime? sig = ToDate(def["AntivirusSignatureLastUpdated"]);
            DateTime? qs = ToDate(def["QuickScanEndTime"]), fs = ToDate(def["FullScanEndTime"]);
            var lastScan = new[] { qs, fs }.Where(d => d != null).Max();
            list.Add(new SecurityCheck
            {
                Title = Tr("Son virüs taraması"),
                Detail = lastScan is DateTime ls ? $"{Fmt.Ago(ls)} ({ls:dd.MM.yyyy HH:mm})" + (sig is DateTime sd ? Trf(" · tanımlar {0} güncellendi", Fmt.Ago(sd)) : "") : Tr("Hiç tarama yapılmamış."),
                Level = lastScan is DateTime l2 && (DateTime.Now - l2).TotalDays < 14 ? 0 : 1,
                Action = "windowsdefender://threat", ActionText = Tr("Tara")
            });
            if (!rt && activeAv?["displayName"]?.ToString()?.Contains("Defender") == true)
                list.Add(new SecurityCheck { Title = Tr("Gerçek zamanlı koruma"), Detail = Tr("Microsoft Defender gerçek zamanlı koruması kapalı."), Level = 2, Action = "windowsdefender://threatsettings", ActionText = Tr("Aç") });
        }

        // Güvenlik duvarı
        var fw = Wmi(@"root\StandardCimv2", "SELECT Name, Enabled FROM MSFT_NetFirewallProfile").ToList();
        if (fw.Count > 0)
        {
            var off = fw.Where(p => Convert.ToInt32(p["Enabled"] ?? 0) == 0).Select(p => p["Name"]?.ToString() switch
            {
                "Domain" => Tr("Etki alanı"), "Private" => Tr("Özel"), "Public" => Tr("Ortak"), var n => n
            }).ToList();
            list.Add(new SecurityCheck
            {
                Title = Tr("Güvenlik duvarı"),
                Detail = off.Count == 0 ? Tr("Tüm ağ profillerinde açık.") : Trf("Şu ağlarda kapalı: {0}", string.Join(", ", off)),
                Level = off.Count == 0 ? 0 : off.Contains(Tr("Ortak")) ? 2 : 1,
                Action = off.Count == 0 ? null : "windowsdefender://network", ActionText = Tr("Aç")
            });
        }

        // Windows Update
        try
        {
            var t = Type.GetTypeFromProgID("Microsoft.Update.Session")!;
            dynamic session = Activator.CreateInstance(t)!;
            dynamic searcher = session.CreateUpdateSearcher();
            int count = searcher.GetTotalHistoryCount();
            DateTime? last = null;
            if (count > 0)
            {
                foreach (dynamic h in searcher.QueryHistory(0, Math.Min(count, 50)))
                {
                    // Yalnızca başarılı yüklemeler (ResultCode 2) ve Defender tanımı olmayanlar
                    if ((int)h.ResultCode != 2) continue;
                    string title = h.Title ?? "";
                    if (title.Contains("KB2267602") || title.Contains("Security Intelligence") || title.Contains("Güvenlik Zekası")) continue;
                    DateTime d = h.Date;
                    last = d.ToLocalTime();
                    break;
                }
            }
            Marshal.FinalReleaseComObject(session);
            bool reboot = RebootPending();
            list.Add(new SecurityCheck
            {
                Title = "Windows Update",
                Detail = (last is DateTime l ? Trf("Son güncelleme {0} yüklendi.", Fmt.Ago(l)) : Tr("Son güncelleme tarihi bulunamadı.")) +
                         (reboot ? Tr(" Güncellemeleri tamamlamak için yeniden başlatma bekleniyor.") : ""),
                Level = reboot ? 1 : last is DateTime l3 && (DateTime.Now - l3).TotalDays < 45 ? 0 : 1,
                Action = "ms-settings:windowsupdate", ActionText = Tr("Denetle")
            });
        }
        catch { }

        // BitLocker
        int? bl = BitLocker("C:");
        if (bl != null)
            list.Add(new SecurityCheck
            {
                Title = Tr("Disk şifreleme (BitLocker)"),
                Detail = bl switch
                {
                    1 => Tr("C: sürücüsü şifreli. Laptop çalınsa bile dosyalarına erişilemez."),
                    3 => Tr("C: sürücüsü şifreleniyor…"),
                    _ => Tr("C: şifreli değil. Laptop kaybolursa diskteki dosyalar okunabilir. (Kurtarma anahtarını kaydetmeden açma!)")
                },
                Level = bl is 1 or 3 ? 0 : 1,
                Action = bl is 1 or 3 ? null : "ms-settings:deviceencryption", ActionText = Tr("Ayarlar")
            });

        // Kullanıcı Hesabı Denetimi
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"))
        {
            int lua = k?.GetValue("EnableLUA") is int v ? v : 1;
            int prompt = k?.GetValue("ConsentPromptBehaviorAdmin") is int p ? p : 5;
            list.Add(new SecurityCheck
            {
                Title = Tr("Kullanıcı Hesabı Denetimi (UAC)"),
                Detail = lua == 0 ? Tr("Kapalı! Programlar izin sormadan yönetici yetkisi alabilir.") : prompt == 0 ? Tr("Açık ama hiç sormuyor (en düşük seviye).") : Tr("Açık."),
                Level = lua == 0 ? 2 : prompt == 0 ? 1 : 0,
                Action = lua == 0 || prompt == 0 ? "UserAccountControlSettings.exe" : null, ActionText = Tr("Ayarla")
            });
        }

        // Güvenli Önyükleme
        using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
        {
            if (k?.GetValue("UEFISecureBootEnabled") is int sb)
                list.Add(new SecurityCheck
                {
                    Title = Tr("Güvenli Önyükleme (Secure Boot)"),
                    Detail = sb == 1 ? Tr("Açık; açılışta zararlı yazılım yüklenmesi engellenir.") : Tr("Kapalı. BIOS ayarlarından açılabilir."),
                    Level = sb == 1 ? 0 : 1
                });
        }

        // Sistem geri yükleme
        var sr = SystemRestoreEnabled();
        list.Add(new SecurityCheck
        {
            Title = Tr("Sistem Geri Yükleme"),
            Detail = sr switch
            {
                true => Tr("C: için açık. Bir şey bozulursa bilgisayarı önceki bir ana döndürebilirsin."),
                false => Tr("C: için kapalı. Bir sürücü veya güncelleme sorun çıkarırsa geri dönüş noktası olmaz."),
                _ => Tr("Durumu görmek için yönetici olarak başlat.")
            },
            Level = sr switch { true => 0, false => 1, _ => -1 },
            Action = sr == false ? "SystemPropertiesProtection.exe" : null, ActionText = Tr("Aç")
        });

        return list;
    }

    private static DateTime? ToDate(object? o)
    {
        if (o is string s && s.Length >= 14)
        {
            try { var d = ManagementDateTimeConverter.ToDateTime(s); return d.Year > 2000 ? d : null; } catch { }
        }
        return null;
    }

    public static bool RebootPending()
    {
        using var a = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        using var b = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        return a != null || b != null;
    }

    private static int? BitLocker(string drive)
    {
        try
        {
            var t = Type.GetTypeFromProgID("Shell.Application")!;
            dynamic sh = Activator.CreateInstance(t)!;
            var v = sh.NameSpace(17).ParseName(drive).ExtendedProperty("System.Volume.BitLockerProtection");
            Marshal.FinalReleaseComObject(sh);
            return v == null ? null : Convert.ToInt32(v);
        }
        catch { return null; }
    }

    // ---- Geri yükleme noktaları (yönetici gerekir) ----

    public static bool? SystemRestoreEnabled()
    {
        if (!Sys.IsAdmin) return null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients");
            var sysDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";
            foreach (var n in k?.GetValueNames() ?? Array.Empty<string>())
                if (k!.GetValue(n) is string[] vals && vals.Any(v => v.Contains($"%{sysDrive}", StringComparison.OrdinalIgnoreCase) || v.Contains($"({sysDrive})", StringComparison.OrdinalIgnoreCase)))
                    return true;
            return k?.GetValueNames().Length > 0;
        }
        catch { return null; }
    }

    public static List<RestorePoint> RestorePoints()
    {
        var list = new List<RestorePoint>();
        foreach (var o in Wmi(@"root\default", "SELECT CreationTime, Description FROM SystemRestore"))
        {
            try
            {
                list.Add(new RestorePoint
                {
                    Time = ManagementDateTimeConverter.ToDateTime(o["CreationTime"].ToString()),
                    Description = o["Description"]?.ToString() ?? ""
                });
            }
            catch { }
        }
        return list.OrderByDescending(r => r.Time).ToList();
    }

    /// <summary>Geri yükleme noktası oluşturur. Windows aynı gün içinde birden fazlasına izin vermeyebilir.</summary>
    public static string? CreateRestorePoint(string description)
    {
        if (!Sys.IsAdmin) return Tr("Yönetici izni gerekiyor.");
        try
        {
            // Windows varsayılan olarak 24 saatte bir noktaya izin verir; bu sınırı yalnızca bu işlem için aşmak üzere 0 yapılır
            using (var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore"))
                k.SetValue("SystemRestorePointCreationFrequency", 0, RegistryValueKind.DWord);
            using var mc = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
            var inp = mc.GetMethodParameters("CreateRestorePoint");
            inp["Description"] = description;
            inp["RestorePointType"] = 12;   // MODIFY_SETTINGS
            inp["EventType"] = 100;         // BEGIN_SYSTEM_CHANGE
            var r = mc.InvokeMethod("CreateRestorePoint", inp, null);
            uint code = Convert.ToUInt32(r?["ReturnValue"] ?? 1u);
            if (code == 0) { ActionLog.Add(ActionKind.Other, Tr("Geri yükleme noktası oluşturuldu: ") + description); return null; }
            return code == 1058 ? Tr("Sistem Geri Yükleme C: için kapalı. Önce Sistem Koruması'nı aç.") : Trf("Oluşturulamadı (kod {0}).", code);
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static DateTime _lastAuto = DateTime.MinValue;

    /// <summary>Büyük değişikliklerden önce (ayar açıksa) otomatik geri yükleme noktası. En fazla 6 saatte bir.</summary>
    public static void AutoRestorePoint(string what)
    {
        if (!AppSettings.Current.AutoRestorePoint || !Sys.IsAdmin) return;
        if ((DateTime.Now - _lastAuto).TotalHours < 6) return;
        _lastAuto = DateTime.Now;
        CreateRestorePoint("PC Asistan: " + what);
    }
}
