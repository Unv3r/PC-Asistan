using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>Extensions installed in Chrome, Edge, Brave, Vivaldi and Firefox: what they can do, whether they're on, where they came from.</summary>
public static class BrowserExtensions
{
    public enum Risk { Low, Medium, High }

    public record Ext(string Browser, string Profile, string Id, string Name, string Version, bool Enabled, bool FromStore,
        DateTime? Installed, List<string> Powers, bool AllSites, Risk Level, string Folder, string Exe, string PageUrl);

    private record Chromium(string Name, string UserData, string Exe, string Scheme);

    private static readonly Chromium[] Browsers =
    {
        new("Chrome", @"Google\Chrome\User Data", "chrome.exe", "chrome"),
        new("Edge", @"Microsoft\Edge\User Data", "msedge.exe", "edge"),
        new("Brave", @"BraveSoftware\Brave-Browser\User Data", "brave.exe", "brave"),
        new("Vivaldi", @"Vivaldi\User Data", "vivaldi.exe", "vivaldi"),
    };

    /// <summary>Permission → plain-language description, and whether it's sensitive.</summary>
    private static readonly Dictionary<string, (string text, bool sensitive)> Perms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["history"] = ("Tarama geçmişini okur", true),
        ["cookies"] = ("Çerezlere erişir (oturumlar)", true),
        ["webRequest"] = ("Ağ trafiğini izler", true),
        ["webRequestBlocking"] = ("Ağ trafiğini değiştirir", true),
        ["proxy"] = ("Proxy ayarlarını değiştirir", true),
        ["nativeMessaging"] = ("Bilgisayardaki programlarla konuşur", true),
        ["debugger"] = ("Hata ayıklayıcıyı kullanır (sayfaları tamamen kontrol eder)", true),
        ["management"] = ("Diğer eklentileri yönetir", true),
        ["clipboardRead"] = ("Panoyu okur", true),
        ["privacy"] = ("Gizlilik ayarlarını değiştirir", true),
        ["downloads"] = ("İndirilenleri yönetir", false),
        ["tabs"] = ("Açık sekmelerin adresini görür", false),
        ["scripting"] = ("Sayfalara kod ekler", false),
        ["geolocation"] = ("Konumu kullanır", false),
        ["bookmarks"] = ("Yer işaretlerini okur", false),
        ["topSites"] = ("En çok ziyaret edilen siteleri görür", false),
        ["declarativeNetRequest"] = ("Sayfa isteklerini engeller (reklam engelleyiciler)", false),
    };

    private static readonly string[] AllUrls = { "<all_urls>", "*://*/*", "http://*/*", "https://*/*", "*://*/", "http://*/", "https://*/" };

    public static List<Ext> Scan(Action<string> progress)
    {
        var list = new List<Ext>();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var b in Browsers)
        {
            var root = Path.Combine(local, b.UserData);
            if (!Directory.Exists(root)) continue;
            progress(Trf("{0} eklentileri okunuyor…", b.Name));
            var profileNames = ProfileNames(root);
            foreach (var dir in Directory.GetDirectories(root))
            {
                var prof = Path.GetFileName(dir);
                if (!File.Exists(Path.Combine(dir, "Preferences"))) continue;
                try { ReadChromium(b, dir, profileNames.GetValueOrDefault(prof, prof), list); } catch { }
            }
        }
        progress(Tr("Firefox eklentileri okunuyor…"));
        try { ReadFirefox(list); } catch { }
        return list;
    }

    private static Dictionary<string, string> ProfileNames(string root)
    {
        var map = new Dictionary<string, string>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "Local State")));
            if (doc.RootElement.TryGetProperty("profile", out var p) && p.TryGetProperty("info_cache", out var ic))
                foreach (var e in ic.EnumerateObject())
                    if (e.Value.TryGetProperty("name", out var n)) map[e.Name] = n.GetString() ?? e.Name;
        }
        catch { }
        return map;
    }

    private static void ReadChromium(Chromium b, string profileDir, string profile, List<Ext> list)
    {
        // Extension state lives in Secure Preferences (Chrome) or Preferences (others); merge both
        var settings = new Dictionary<string, JsonElement>();
        foreach (var file in new[] { "Preferences", "Secure Preferences" })
        {
            var path = Path.Combine(profileDir, file);
            if (!File.Exists(path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("extensions", out var ex) && ex.TryGetProperty("settings", out var s))
                    foreach (var e in s.EnumerateObject()) settings[e.Name] = e.Value.Clone();
            }
            catch { }
        }
        var exe = BrowserExe(b.Exe);
        foreach (var (id, s) in settings)
        {
            int location = s.TryGetProperty("location", out var l) && l.TryGetInt32(out var li) ? li : 0;
            if (location is 5 or 10) continue;   // built into the browser
            string? folder = null;
            if (s.TryGetProperty("path", out var p) && p.GetString() is string ps && ps.Length > 0)
                folder = Path.IsPathRooted(ps) ? ps : Path.Combine(profileDir, "Extensions", ps);
            if (folder == null || !Directory.Exists(folder))
            {
                var baseDir = Path.Combine(profileDir, "Extensions", id);
                folder = Directory.Exists(baseDir) ? Directory.GetDirectories(baseDir).OrderByDescending(d => d).FirstOrDefault() : null;
            }
            if (folder == null || !File.Exists(Path.Combine(folder, "manifest.json"))) continue;

            JsonElement manifest;
            try { using var md = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json"))); manifest = md.RootElement.Clone(); }
            catch { continue; }
            if (manifest.TryGetProperty("theme", out _) && !manifest.TryGetProperty("permissions", out _)) continue;   // a theme, not an extension

            var name = Localize(Str(manifest, "name") ?? id, folder, Str(manifest, "default_locale"));
            bool enabled = true;
            if (s.TryGetProperty("disable_reasons", out var dr))
                enabled = dr.ValueKind switch { JsonValueKind.Number => dr.GetInt32() == 0, JsonValueKind.Array => dr.GetArrayLength() == 0, _ => true };
            if (s.TryGetProperty("state", out var st) && st.TryGetInt32(out var sti) && sti == 0) enabled = false;
            bool fromStore = location == 1 || (s.TryGetProperty("from_webstore", out var fw) && fw.ValueKind == JsonValueKind.True);
            DateTime? installed = null;
            if ((s.TryGetProperty("first_install_time", out var it) || s.TryGetProperty("install_time", out it)) && long.TryParse(it.GetString(), out var micros) && micros > 0)
                try { installed = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(micros * 10).ToLocalTime(); } catch { }

            var perms = new List<string>();
            foreach (var key in new[] { "permissions", "optional_permissions", "host_permissions" })
                if (manifest.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array)
                    perms.AddRange(arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));
            if (manifest.TryGetProperty("content_scripts", out var cs) && cs.ValueKind == JsonValueKind.Array)
                foreach (var c in cs.EnumerateArray())
                    if (c.TryGetProperty("matches", out var m) && m.ValueKind == JsonValueKind.Array)
                        perms.AddRange(m.EnumerateArray().Select(x => x.GetString() ?? ""));
            list.Add(Make(b.Name, profile, id, name, Str(manifest, "version") ?? "", enabled, fromStore, installed, perms, folder, exe,
                $"{b.Scheme}://extensions/?id={id}"));
        }
    }

    private static void ReadFirefox(List<Ext> list)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Mozilla\Firefox\Profiles");
        if (!Directory.Exists(root)) return;
        var exe = BrowserExe("firefox.exe");
        foreach (var prof in Directory.GetDirectories(root))
        {
            var file = Path.Combine(prof, "extensions.json");
            if (!File.Exists(file)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("addons", out var addons)) continue;
            var profName = Path.GetFileName(prof);
            int dot = profName.IndexOf('.');
            if (dot >= 0) profName = profName[(dot + 1)..];
            foreach (var a in addons.EnumerateArray())
            {
                if (Str(a, "type") != "extension") continue;
                var loc = Str(a, "location") ?? "";
                if (loc.StartsWith("app-builtin") || loc.StartsWith("app-system")) continue;   // shipped with Firefox
                var name = a.TryGetProperty("defaultLocale", out var dl) ? Str(dl, "name") : null;
                var perms = new List<string>();
                if (a.TryGetProperty("userPermissions", out var up) && up.ValueKind == JsonValueKind.Object)
                    foreach (var key in new[] { "permissions", "origins" })
                        if (up.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array)
                            perms.AddRange(arr.EnumerateArray().Select(x => x.GetString() ?? ""));
                DateTime? installed = a.TryGetProperty("installDate", out var idt) && idt.TryGetInt64(out var ms) && ms > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null;
                bool signed = a.TryGetProperty("signedState", out var ss) && ss.TryGetInt32(out var ssi) && ssi >= 2;
                list.Add(Make("Firefox", profName, Str(a, "id") ?? "", name ?? Str(a, "id") ?? "?", Str(a, "version") ?? "",
                    a.TryGetProperty("active", out var act) && act.ValueKind == JsonValueKind.True, signed, installed, perms,
                    Str(a, "path") ?? prof, exe, "about:addons"));
            }
        }
    }

    private static Ext Make(string browser, string profile, string id, string name, string version, bool enabled, bool fromStore,
        DateTime? installed, List<string> perms, string folder, string? exe, string page)
    {
        bool allSites = perms.Any(p => AllUrls.Contains(p) || p.StartsWith("*://*", StringComparison.Ordinal) || p == "file:///*");
        var powers = new List<string>();
        if (allSites) powers.Add(Tr("Tüm sitelerdeki verileri okuyup değiştirebilir"));
        bool sensitive = false;
        foreach (var p in perms.Distinct())
            if (Perms.TryGetValue(p, out var d)) { powers.Add(Tr(d.text)); sensitive |= d.sensitive; }
        var level = (allSites && sensitive) || !fromStore ? Risk.High
            : allSites || sensitive ? Risk.Medium : Risk.Low;
        return new Ext(browser, profile, id, name, version, enabled, fromStore, installed, powers, allSites, level, folder, exe ?? "", page);
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Resolves "__MSG_appName__" from the extension's _locales folder.</summary>
    private static string Localize(string text, string folder, string? defaultLocale)
    {
        if (!text.StartsWith("__MSG_") || !text.EndsWith("__")) return text;
        var key = text[6..^2];
        var langs = new[] { System.Globalization.CultureInfo.CurrentUICulture.Name.Replace('-', '_'), System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, defaultLocale ?? "en", "en", "en_US" };
        foreach (var lang in langs.Distinct())
        {
            var f = Path.Combine(folder, "_locales", lang, "messages.json");
            if (!File.Exists(f)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Name.Equals(key, StringComparison.OrdinalIgnoreCase) && Str(p.Value, "message") is string msg) return msg;
            }
            catch { }
        }
        return key;
    }

    private static string? BrowserExe(string exe)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (k?.GetValue("") is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch { }
        }
        return null;
    }

    /// <summary>Opens the browser's own page for the extension, where it can be turned off or removed.</summary>
    public static bool Open(Ext e)
    {
        if (e.Exe.Length == 0) return false;
        try { Process.Start(new ProcessStartInfo(e.Exe, e.PageUrl) { UseShellExecute = false }); return true; }
        catch { return false; }
    }
}
