using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>When a tweak takes effect.</summary>
public enum TweakEffect { Immediate, Explorer, SignOut, Restart }

/// <summary>One registry value a tweak sets. On/Off: int (DWORD) or string (REG_SZ); null means "value absent".</summary>
public record TweakValue(bool Machine, string Key, string Name, object? On, object? Off)
{
    public string Hive => Machine ? "HKLM" : "HKCU";
    public string Path => $"{Hive}\\{Key}";
    public bool NeedsAdmin => Machine || Key.StartsWith(@"Software\Policies", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A named, explained registry change that can be switched on and off.</summary>
public class Tweak
{
    public string Id { get; init; } = "";
    public string Group { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public TweakEffect Effect { get; init; }
    public bool Caution { get; init; }
    public int MinBuild { get; init; }
    public TweakValue[] Values { get; init; } = Array.Empty<TweakValue>();
    /// <summary>Key (HKCU) removed when the tweak is turned off, for tweaks that work by the key's mere existence.</summary>
    public string? OffDeleteKey { get; init; }

    public bool NeedsAdmin => Values.Any(v => v.NeedsAdmin);
    public bool Supported => Environment.OSVersion.Version.Build >= MinBuild;
}

/// <summary>Old state of one value, for undo and the .reg backup.</summary>
public record SavedValue(bool Machine, string Key, string Name, string? Kind, string? Old);

public static class TweakService
{
    private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string ClassicMenu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

    public static string BackupDir => System.IO.Path.Combine(History.Dir, "registry-backups");

    /// <summary>The catalog. Titles say what the switch does when it is ON.</summary>
    public static List<Tweak> All() => new()
    {
        // ---------- Görünüm ----------
        new() { Id = "ext", Group = Tr("Dosya Gezgini ve görünüm"), Title = Tr("Dosya uzantılarını göster"),
            Description = Tr("“fatura.pdf.exe” gibi sahte dosyaları fark etmeyi kolaylaştırır. Gezgin pencereleri yenilenince geçerli olur."),
            Effect = TweakEffect.Explorer, Values = new[] { new TweakValue(false, Adv, "HideFileExt", 0, 1) } },
        new() { Id = "hidden", Group = Tr("Dosya Gezgini ve görünüm"), Title = Tr("Gizli dosya ve klasörleri göster"),
            Description = Tr("AppData gibi gizli klasörler Gezgin'de soluk olarak görünür. Windows'un korunan sistem dosyaları yine gizli kalır."),
            Effect = TweakEffect.Explorer, Values = new[] { new TweakValue(false, Adv, "Hidden", 1, 2) } },
        new() { Id = "thispc", Group = Tr("Dosya Gezgini ve görünüm"), Title = Tr("Gezgin “Bu bilgisayar” ile açılsın"),
            Description = Tr("Dosya Gezgini açılınca son dosyalar yerine sürücüler görünür."),
            Effect = TweakEffect.Explorer, Values = new[] { new TweakValue(false, Adv, "LaunchTo", 1, null) } },
        new() { Id = "recent", Group = Tr("Dosya Gezgini ve görünüm"), Title = Tr("Son açılan dosyaları Gezgin'de gösterme"),
            Description = Tr("Giriş / Hızlı Erişim sayfasındaki son dosyalar ve sık kullanılan klasörler listesi gizlenir. Ekranını başkasına gösterirken işe yarar."),
            Effect = TweakEffect.Explorer, Values = new[]
            {
                new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowRecent", 0, 1),
                new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowFrequent", 0, 1),
            } },
        new() { Id = "classicmenu", Group = Tr("Dosya Gezgini ve görünüm"), Title = Tr("Klasik (tam) sağ tık menüsü"),
            Description = Tr("Windows 11'deki kısaltılmış menü yerine tüm seçenekler doğrudan çıkar; “Daha fazla seçenek göster”e tıklamak gerekmez."),
            Effect = TweakEffect.Explorer, MinBuild = 22000, OffDeleteKey = ClassicMenu,
            Values = new[] { new TweakValue(false, ClassicMenu + @"\InprocServer32", "", "", null) } },
        new() { Id = "taskbarleft", Group = Tr("Dosya Gezgini ve görünüm"), Title = Tr("Görev çubuğu simgelerini sola al"),
            Description = Tr("Başlat düğmesi ve simgeler Windows 10'daki gibi sol köşede durur."),
            Effect = TweakEffect.Immediate, MinBuild = 22000, Values = new[] { new TweakValue(false, Adv, "TaskbarAl", 0, 1) } },
        new() { Id = "taskview", Group = Tr("Dosya Gezgini ve görünüm"), Title = Tr("Görev çubuğundaki “Görev görünümü” düğmesini gizle"),
            Description = Tr("Win+Tab kısayolu çalışmaya devam eder."),
            Effect = TweakEffect.Immediate, Values = new[] { new TweakValue(false, Adv, "ShowTaskViewButton", 0, 1) } },

        // ---------- Başlat, arama ve öneriler ----------
        new() { Id = "bing", Group = Tr("Başlat, arama ve öneriler"), Title = Tr("Başlat aramasında web (Bing) sonuçlarını kapat"),
            Description = Tr("Başlat menüsünde yazınca yalnızca bilgisayardaki uygulama, dosya ve ayarlar aranır; arama daha hızlı ve sade olur."),
            Effect = TweakEffect.Explorer, Values = new[]
            {
                new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, null),
                new TweakValue(false, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null),
            } },
        new() { Id = "startads", Group = Tr("Başlat, arama ve öneriler"), Title = Tr("Başlat menüsündeki önerileri ve reklamları kapat"),
            Description = Tr("Önerilen uygulamalar, “şunu deneyin” kutuları ve önerilen dosyalar gösterilmez."),
            Effect = TweakEffect.Explorer, Values = new[]
            {
                new TweakValue(false, Cdm, "SystemPaneSuggestionsEnabled", 0, 1),
                new TweakValue(false, Cdm, "SubscribedContent-338388Enabled", 0, 1),
                new TweakValue(false, Adv, "Start_IrisRecommendations", 0, null),
            } },
        new() { Id = "tips", Group = Tr("Başlat, arama ve öneriler"), Title = Tr("“İpuçları ve öneriler” bildirimlerini kapat"),
            Description = Tr("Windows'un zaman zaman gösterdiği ipucu, öneri ve tanıtım bildirimleri gelmez."),
            Values = new[]
            {
                new TweakValue(false, Cdm, "SubscribedContent-338389Enabled", 0, 1),
                new TweakValue(false, Cdm, "SoftLandingEnabled", 0, 1),
            } },
        new() { Id = "settingsads", Group = Tr("Başlat, arama ve öneriler"), Title = Tr("Ayarlar uygulamasındaki önerilen içeriği kapat"),
            Description = Tr("Ayarlar'da çıkan Microsoft hesabı, OneDrive, Game Pass gibi tanıtımlar gizlenir."),
            Values = new[]
            {
                new TweakValue(false, Cdm, "SubscribedContent-338393Enabled", 0, 1),
                new TweakValue(false, Cdm, "SubscribedContent-353694Enabled", 0, 1),
                new TweakValue(false, Cdm, "SubscribedContent-353696Enabled", 0, 1),
            } },
        new() { Id = "lockads", Group = Tr("Başlat, arama ve öneriler"), Title = Tr("Kilit ekranındaki eğlenceli bilgi ve ipuçlarını kapat"),
            Description = Tr("Kilit ekranında yalnızca resim, saat ve bildirimler görünür."),
            Values = new[]
            {
                new TweakValue(false, Cdm, "RotatingLockScreenOverlayEnabled", 0, 1),
                new TweakValue(false, Cdm, "SubscribedContent-338387Enabled", 0, 1),
            } },
        new() { Id = "scoobe", Group = Tr("Başlat, arama ve öneriler"), Title = Tr("“Cihazını kurmayı bitirelim” ekranını kapat"),
            Description = Tr("Güncellemelerden sonra açılan ve Microsoft hizmetlerini öneren tam ekran sayfa bir daha gelmez."),
            Values = new[] { new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, null) } },
        new() { Id = "widgets", Group = Tr("Başlat, arama ve öneriler"), Title = Tr("Pencere Öğeleri'ni (haberler, hava durumu) kapat"),
            Description = Tr("Görev çubuğundaki haber/hava durumu paneli kaldırılır ve arka planda çalışmaz. Bilgisayardaki tüm kullanıcılar için geçerlidir."),
            Effect = TweakEffect.Explorer, Values = new[] { new TweakValue(true, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null) } },

        // ---------- Gizlilik ----------
        new() { Id = "adid", Group = Tr("Gizlilik"), Title = Tr("Reklam kimliğini kapat"),
            Description = Tr("Uygulamalar, sana göre reklam göstermek için kullanılan kimliği okuyamaz. Reklamlar yine çıkar ama kişiselleştirilmez."),
            Values = new[] { new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1) } },
        new() { Id = "tailored", Group = Tr("Gizlilik"), Title = Tr("Tanılama verisine göre “uyarlanmış deneyimleri” kapat"),
            Description = Tr("Microsoft, Windows'tan gönderilen tanılama verilerini sana özel ipucu ve reklam için kullanmaz."),
            Values = new[] { new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1) } },
        new() { Id = "lang", Group = Tr("Gizlilik"), Title = Tr("Web sitelerinin dil listeme erişimini kapat"),
            Description = Tr("Siteler yerel içerik göstermek için Windows'taki dil listesini okuyamaz."),
            Values = new[] { new TweakValue(false, @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1, null) } },
        new() { Id = "telemetry", Group = Tr("Gizlilik"), Title = Tr("Tanılama verisini en aza indir"),
            Description = Tr("Windows yalnızca güncelleme ve güvenlik için gerekli tanılama verisini gönderir (“Gerekli” düzey). Ayarlar'da “Kuruluşunuz tarafından yönetiliyor” yazısı görünebilir; bu normaldir."),
            Caution = true, Values = new[] { new TweakValue(true, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1, null) } },
        new() { Id = "copilot", Group = Tr("Gizlilik"), Title = Tr("Windows Copilot'u kapat"),
            Description = Tr("Görev çubuğundaki Copilot düğmesi ve Win+C kısayolu kapanır. Ayrı yüklenen Copilot uygulamasını Programlar sayfasından kaldırabilirsin."),
            Effect = TweakEffect.Explorer, Values = new[]
            {
                new TweakValue(false, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null),
                new TweakValue(false, Adv, "ShowCopilotButton", 0, null),
            } },
        new() { Id = "recall", Group = Tr("Gizlilik"), Title = Tr("Recall'ın ekran görüntüsü kaydetmesini kapat"),
            Description = Tr("Copilot+ bilgisayarlarda Recall, ekranın anlık görüntülerini kaydedip aranabilir yapar. Bu ayar kaydı durdurur; Recall olmayan bilgisayarlarda etkisi yoktur."),
            Values = new[] { new TweakValue(false, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, null) } },

        // ---------- Kullanım kolaylığı ----------
        new() { Id = "sticky", Group = Tr("Kullanım kolaylığı"), Title = Tr("Erişilebilirlik kısayol pencerelerini kapat"),
            Description = Tr("Oyunda ya da yazarken 5 kez Shift'e basınca (Yapışkan Tuşlar), sağ Shift'i 8 saniye basılı tutunca (Filtre Tuşları) veya Num Lock'u 5 saniye basılı tutunca (Geçiş Tuşları) çıkan pencereler gelmez. Özellikleri Ayarlar'dan yine açabilirsin."),
            Effect = TweakEffect.SignOut, Values = new[]
            {
                new TweakValue(false, @"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510"),
                new TweakValue(false, @"Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126"),
                new TweakValue(false, @"Control Panel\Accessibility\ToggleKeys", "Flags", "58", "62"),
            } },
        new() { Id = "mouseaccel", Group = Tr("Kullanım kolaylığı"), Title = Tr("Fare ivmesini kapat (işaretçi hassasiyetini artırma)"),
            Description = Tr("İmleç, fareyi ne kadar hızlı hareket ettirdiğine göre değil yalnızca ne kadar hareket ettirdiğine göre gider. Oyunlarda ve tasarımda daha tutarlıdır."),
            Effect = TweakEffect.SignOut, Values = new[]
            {
                new TweakValue(false, @"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                new TweakValue(false, @"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                new TweakValue(false, @"Control Panel\Mouse", "MouseThreshold2", "0", "10"),
            } },
        new() { Id = "longpaths", Group = Tr("Kullanım kolaylığı"), Title = Tr("Uzun dosya yollarını etkinleştir"),
            Description = Tr("260 karakterden uzun yollar (derin node_modules klasörleri gibi) destekleyen programlarda hata vermez. Geliştiriciler için yararlıdır."),
            Effect = TweakEffect.Restart, Values = new[] { new TweakValue(true, @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, 0) } },

        // ---------- Performans ve oyun ----------
        new() { Id = "startdelay", Group = Tr("Performans ve oyun"), Title = Tr("Başlangıç programlarının bekletilmesini kaldır"),
            Description = Tr("Windows, açılışta başlangıç programlarını birkaç saniye bekletir. Bu ayarla hemen başlarlar; hızlı SSD'lerde masaüstü daha çabuk kullanılır hale gelir."),
            Effect = TweakEffect.Restart, Values = new[] { new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, null) } },
        new() { Id = "menudelay", Group = Tr("Performans ve oyun"), Title = Tr("Menülerin açılma gecikmesini azalt"),
            Description = Tr("Alt menüler fareyle üzerine gelince 0,4 yerine 0,1 saniyede açılır."),
            Effect = TweakEffect.SignOut, Values = new[] { new TweakValue(false, @"Control Panel\Desktop", "MenuShowDelay", "100", "400") } },
        new() { Id = "gamedvr", Group = Tr("Performans ve oyun"), Title = Tr("Arka planda oyun kaydını kapat (Game DVR)"),
            Description = Tr("Xbox Game Bar'ın oyunları arka planda kaydetmesi durur; bazı oyunlarda FPS artar. Game Bar'ı Win+G ile yine açabilirsin."),
            Values = new[]
            {
                new TweakValue(false, @"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                new TweakValue(false, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1),
            } },
        new() { Id = "faststartup", Group = Tr("Performans ve oyun"), Title = Tr("Hızlı başlatmayı kapat"),
            Description = Tr("“Kapat” dediğinde bilgisayar gerçekten kapanır. Güncelleme, sürücü ve çift işletim sistemi sorunlarını azaltır; açılış birkaç saniye uzayabilir."),
            Caution = true, Effect = TweakEffect.Restart,
            Values = new[] { new TweakValue(true, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1) } },
    };

    public static string[] GroupOrder => new[]
    {
        Tr("Dosya Gezgini ve görünüm"), Tr("Başlat, arama ve öneriler"), Tr("Gizlilik"), Tr("Kullanım kolaylığı"), Tr("Performans ve oyun")
    };

    // ---------------- Reading ----------------

    private static RegistryKey Root(bool machine) => machine
        ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
        : Registry.CurrentUser;

    public static object? Read(TweakValue v)
    {
        try
        {
            using var k = Root(v.Machine).OpenSubKey(v.Key);
            return k?.GetValue(v.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch { return null; }
    }

    private static bool Same(object? actual, object? wanted)
    {
        if (wanted == null) return actual == null;
        if (actual == null) return false;
        return wanted is int w
            ? actual is int a && a == w
            : actual is string s && s == (string)wanted;
    }

    public static bool IsOn(Tweak t) => t.Values.All(v => Same(Read(v), v.On));

    public static string Show(object? value) => value switch
    {
        null => Tr("(yok)"),
        string s when s.Length == 0 => "\"\"",
        string s => $"\"{s}\"",
        int i => i.ToString(),
        byte[] b => BitConverter.ToString(b),
        _ => value.ToString() ?? ""
    };

    // ---------------- Writing ----------------

    /// <summary>Turns a tweak on or off. Logs the change with the old values (undoable) and writes a .reg backup. Returns an error or null.</summary>
    public static string? Set(Tweak t, bool on)
    {
        if (t.NeedsAdmin && !Sys.IsAdmin) return Tr("Bu ayar için yönetici modu gerekir.");
        var saved = Snapshot(t);
        bool keyExisted = t.OffDeleteKey != null && KeyExists(t.OffDeleteKey);
        string? backup = WriteBackup(t, saved);
        try
        {
            if (!on && t.OffDeleteKey != null)
                Registry.CurrentUser.DeleteSubKeyTree(t.OffDeleteKey, false);
            else
                foreach (var v in t.Values) Write(v.Machine, v.Key, v.Name, on ? v.On : v.Off);
        }
        catch (Exception ex)
        {
            Restore(saved);   // leave nothing half-done
            return ex is UnauthorizedAccessException or System.Security.SecurityException
                ? Tr("Windows bu ayarın değiştirilmesine izin vermedi (yönetici modu gerekebilir).")
                : ex.Message;
        }
        Notify();
        // Data: old values, the key that works by existence (if any), and whether it existed before
        var data = new List<string> { JsonSerializer.Serialize(saved), t.OffDeleteKey ?? "", keyExisted ? "1" : "0" };
        ActionLog.Add(ActionKind.Tweak, Trf("İnce ayar: “{0}” {1}", t.Title, on ? Tr("açıldı") : Tr("kapatıldı")),
            backup != null ? Tr("Yedek: ") + backup : "", data);
        return null;
    }

    private static List<SavedValue> Snapshot(Tweak t) => t.Values.Select(v =>
    {
        try
        {
            using var k = Root(v.Machine).OpenSubKey(v.Key);
            var old = k?.GetValue(v.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (old == null) return new SavedValue(v.Machine, v.Key, v.Name, null, null);
            var kind = k!.GetValueKind(v.Name);
            string text = old switch
            {
                byte[] b => Convert.ToBase64String(b),
                string[] arr => string.Join("\0", arr),
                _ => Convert.ToString(old, System.Globalization.CultureInfo.InvariantCulture) ?? ""
            };
            return new SavedValue(v.Machine, v.Key, v.Name, kind.ToString(), text);
        }
        catch { return new SavedValue(v.Machine, v.Key, v.Name, null, null); }
    }).ToList();

    private static bool KeyExists(string key)
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(key); return k != null; } catch { return false; }
    }

    private static void Write(bool machine, string key, string name, object? value)
    {
        if (value == null)
        {
            using var k = Root(machine).OpenSubKey(key, true);
            k?.DeleteValue(name, false);
            return;
        }
        using var w = Root(machine).CreateSubKey(key, true);
        if (value is int i) w.SetValue(name, i, RegistryValueKind.DWord);
        else w.SetValue(name, (string)value, RegistryValueKind.String);
    }

    private static void Restore(List<SavedValue> saved)
    {
        foreach (var s in saved)
        {
            try
            {
                if (s.Old == null || s.Kind == null) { Write(s.Machine, s.Key, s.Name, null); continue; }
                var kind = Enum.Parse<RegistryValueKind>(s.Kind);
                object val = kind switch
                {
                    RegistryValueKind.DWord => int.Parse(s.Old, System.Globalization.CultureInfo.InvariantCulture),
                    RegistryValueKind.QWord => long.Parse(s.Old, System.Globalization.CultureInfo.InvariantCulture),
                    RegistryValueKind.Binary => Convert.FromBase64String(s.Old),
                    RegistryValueKind.MultiString => s.Old.Split('\0'),
                    _ => s.Old
                };
                using var k = Root(s.Machine).CreateSubKey(s.Key, true);
                k.SetValue(s.Name, val, kind);
            }
            catch { }
        }
    }

    /// <summary>Undo from Action History: puts back the values saved before the change.</summary>
    public static string? Undo(List<string> data)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<List<SavedValue>>(data[0]) ?? new();
            if (saved.Any(s => (s.Machine || s.Key.StartsWith(@"Software\Policies", StringComparison.OrdinalIgnoreCase)) && !Sys.IsAdmin))
                return Tr("Bu ayarı geri almak için yönetici modu gerekir.");
            Restore(saved);
            // Tweaks that work by a key's existence: if the key wasn't there before, remove it again
            if (data.Count > 2 && data[1].Length > 0 && data[2] == "0")
                Registry.CurrentUser.DeleteSubKeyTree(data[1], false);
            Notify();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Writes the old values to a .reg file that can be double-clicked to restore them.</summary>
    private static string? WriteBackup(Tweak t, List<SavedValue> saved)
    {
        try
        {
            Directory.CreateDirectory(BackupDir);
            var file = System.IO.Path.Combine(BackupDir, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{t.Id}.reg");
            var sb = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
            sb.Append("\r\n; PC Asistan — ").Append(t.Title).Append(" (").Append(Tr("önceki değerler")).Append(")\r\n");
            foreach (var g in saved.GroupBy(s => (s.Machine, s.Key)))
            {
                sb.Append("\r\n[").Append(g.Key.Machine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER").Append('\\').Append(g.Key.Key).Append("]\r\n");
                foreach (var s in g)
                {
                    var name = s.Name.Length == 0 ? "@" : "\"" + Esc(s.Name) + "\"";
                    sb.Append(name).Append('=');
                    if (s.Old == null) sb.Append('-');
                    else if (s.Kind == nameof(RegistryValueKind.DWord)) sb.Append("dword:").Append(((uint)int.Parse(s.Old, System.Globalization.CultureInfo.InvariantCulture)).ToString("x8"));
                    else if (s.Kind == nameof(RegistryValueKind.String)) sb.Append('"').Append(Esc(s.Old)).Append('"');
                    else { sb.Length -= name.Length + 1; sb.Append("; ").Append(name).Append(" (").Append(s.Kind).Append("): ").Append(s.Old); }
                    sb.Append("\r\n");
                }
            }
            File.WriteAllText(file, sb.ToString(), Encoding.Unicode);
            return file;
        }
        catch { return null; }
    }

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    // ---------------- Applying ----------------

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>Tells open windows that settings changed (taskbar picks up some changes right away).</summary>
    private static void Notify() => Task.Run(() =>
    {
        // Broadcast waits on every top-level window; never do it on the UI thread
        try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "TraySettings", 2, 200, out _); } catch { }
        try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Policy", 2, 200, out _); } catch { }
    });

    /// <summary>Restarts Windows Explorer (taskbar and folder windows close and reopen).</summary>
    public static void RestartExplorer()
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("explorer"))
            using (p)
                try { p.Kill(); p.WaitForExit(5000); } catch { }
        // Windows usually restarts the shell by itself; start it if it didn't
        Thread.Sleep(2500);
        if (System.Diagnostics.Process.GetProcessesByName("explorer").Length == 0)
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true }); } catch { }
    }
}
