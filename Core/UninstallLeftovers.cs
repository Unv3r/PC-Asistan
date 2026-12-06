using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// After a program's own uninstaller has run, finds what it left behind: its install folder, data folders named after it,
/// its registry settings keys, and shortcuts/tasks/services/firewall rules pointing into it.
/// Only exact name matches are considered, anything another installed program still uses is skipped,
/// and folders that may hold the user's own files (saves, documents) are listed but never preselected.
/// </summary>
public static class UninstallLeftovers
{
    public enum Kind { Folder, Registry, Entry }

    /// <summary>What we know about the program, captured before its uninstaller runs (its files are gone afterwards).</summary>
    public record Snapshot(string Name, string Publisher, string InstallDir, List<string> Names, List<string> Exes);

    public record Hit(Kind Kind, string Path, bool Machine, bool Strong, string Reason, long Size, BrokenEntries.Item? Entry = null);

    /// <summary>Folder and key names that are never treated as belonging to one program.</summary>
    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "Microsoft Corporation", "Common Files", "Programs", "Program Files", "Packages", "Temp", "Tmp",
        "Classes", "Policies", "Wow6432Node", "Clients", "RegisteredApplications", "AppDataLow", "System", "ODBC",
        "Google", "Intel", "AMD", "NVIDIA", "NVIDIA Corporation", "Realtek", "Apple", "Adobe", "Oracle", "Mozilla", "Package Cache",
        "App", "Apps", "Application", "Applications", "Launcher", "Bin", "Data", "Tools", "Tool", "Uninstall", "Uninstaller",
        "Installer", "Install", "Setup", "Update", "Updater", "Program", "Software", "Driver", "Drivers", "Runtime", "Client",
        "Service", "Services", "Helper", "Cache", "Config", "Settings", "Logs", "Log", "Plugins", "Common", "Shared", "Default",
        "User", "Users", "Local", "Roaming", "LocalLow", "Desktop", "Documents", "Downloads", "Games", "Game", "Studio",
        "Community", "Professional", "Enterprise", "Release", "Debug", "x64", "x86", "Current", "Latest", "Installer2"
    };

    /// <summary>Inner folders a program's icon often sits in; the product folder is the one above.</summary>
    private static readonly HashSet<string> SubFolders = new(StringComparer.OrdinalIgnoreCase) { "bin", "Application", "app", "x64", "x86", "current" };

    /// <summary>Words that say nothing about which product a folder belongs to.</summary>
    private static readonly HashSet<string> FillerWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "for", "with", "and", "of", "app", "apps", "games", "game", "launcher", "studio", "software", "client", "desktop",
        "system", "service", "tools", "update", "microsoft", "windows", "inc", "ltd", "llc", "corporation", "sürümü", "version"
    };

    private static HashSet<string> Words(string s) =>
        Regex.Split(s.ToLowerInvariant(), @"[^\p{L}\p{N}+]+").Where(w => w.Length >= 3 && !FillerWords.Contains(w) && !w.All(char.IsDigit)).ToHashSet();

    // ---------------- Before uninstall ----------------

    public static Snapshot Capture(InstalledProgram p)
    {
        var dir = InstallDirOf(p);
        var exes = ProgramsService.CandidateExes(p.DisplayIcon, p.InstallLocation);
        var names = new List<string>();
        void AddName(string? n)
        {
            n = n?.Trim();
            if (string.IsNullOrEmpty(n) || n.Length < 3 || Generic.Contains(n) || names.Contains(n, StringComparer.OrdinalIgnoreCase)) return;
            if (n.Contains('{') || n.StartsWith('_') || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
            names.Add(n);
        }
        AddName(CleanName(p.Name));
        // The install folder's name counts only if it shares a real word with the program or vendor name
        // ("D:\Epic Games" registered by the Rockstar launcher must not make "Epic Games" a leftover name)
        if (dir.Length > 0)
        {
            var leaf = Path.GetFileName(dir.TrimEnd('\\'));
            if (Words(leaf).Overlaps(Words(p.Name + " " + p.Publisher))) AddName(leaf);
        }
        // Exe names only when they look like the product (Discord.exe, obs64.exe → not "obs64")
        foreach (var e in exes.Take(5))
        {
            var n = Path.GetFileNameWithoutExtension(e);
            if (names.Any(x => x.Replace(" ", "").Equals(n, StringComparison.OrdinalIgnoreCase))) AddName(n);
        }
        return new Snapshot(p.Name, CleanPublisher(p.Publisher), dir, names, exes.Select(Path.GetFileName).OfType<string>().ToList());
    }

    private static string InstallDirOf(InstalledProgram p)
    {
        var d = Environment.ExpandEnvironmentVariables(p.InstallLocation).TrimEnd('\\');
        if (d.Length <= 3 && p.DisplayIcon.Length > 3 && !p.DisplayIcon.Contains("Installer", StringComparison.OrdinalIgnoreCase))
            d = Path.GetDirectoryName(p.DisplayIcon)?.TrimEnd('\\') ?? "";
        // ...\Android Studio\bin, ...\Chrome\Application → the product folder above
        while (d.Length > 3 && SubFolders.Contains(Path.GetFileName(d)) && Path.GetDirectoryName(d) is string up) d = up.TrimEnd('\\');
        return SafeDir(d) ? d : "";
    }

    /// <summary>"7-Zip 24.08 (x64)" → "7-Zip", "Unity 6000.6.11f1" → "Unity".</summary>
    public static string CleanName(string name)
    {
        var n = Regex.Replace(name, @"\(.*?\)|\[.*?\]", " ");
        n = Regex.Replace(n, @"(?<=\s|^)v?\d+(\.\d+)+[\w\-]*(?=\s|$)", " ", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"(?<=\s|^)(x64|x86|64-bit|32-bit|amd64|arm64|win64|win32)(?=\s|$)", " ", RegexOptions.IgnoreCase);
        return Regex.Replace(n, @"\s+", " ").Trim(' ', '-', '_', ',', '–');
    }

    private static string CleanPublisher(string pub)
    {
        var n = Regex.Replace(pub, @"[,.]?\s*(Inc\.?|Ltd\.?|LLC|GmbH|Corp\.?|Corporation|Co\.?|S\.?A\.?|B\.?V\.?|Limited|Software|Technologies|AB|AG|s\.r\.o\.)$", "", RegexOptions.IgnoreCase);
        n = n.Trim(' ', ',', '.');
        return n.Length >= 3 && !Generic.Contains(n) && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? n : "";
    }

    // ---------------- After uninstall ----------------

    private static string Norm(string p) => p.TrimEnd('\\').ToLowerInvariant();

    private static string Known(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    private static readonly Lazy<HashSet<string>> ProtectedSet = new(BuildProtected);
    private static HashSet<string> Protected() => ProtectedSet.Value;

    /// <summary>Folders that must never be offered themselves (only things inside them).</summary>
    private static HashSet<string> BuildProtected()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Environment.SpecialFolder f in Enum.GetValues(typeof(Environment.SpecialFolder)))
        {
            try { var p = Environment.GetFolderPath(f); if (p.Length > 0) set.Add(Norm(p)); } catch { }
        }
        var local = Known(Environment.SpecialFolder.LocalApplicationData);
        set.Add(Norm(Path.Combine(local, "Programs")));
        set.Add(Norm(Path.Combine(Path.GetDirectoryName(local)!, "LocalLow")));
        set.Add(Norm(Path.Combine(Known(Environment.SpecialFolder.UserProfile), "Saved Games")));
        foreach (var d in DriveInfo.GetDrives()) set.Add(Norm(d.Name));
        return set;
    }

    private static bool SafeDir(string d)
    {
        if (d.Length <= 3 || !Path.IsPathRooted(d)) return false;
        var n = Norm(d);
        if (Protected().Contains(n)) return false;
        var win = Norm(Known(Environment.SpecialFolder.Windows));
        if (n == win || n.StartsWith(win + "\\")) return false;
        return true;
    }

    /// <summary>Where other installed programs live and what they're called: none of that is ever touched.</summary>
    private static (List<string> dirs, HashSet<string> names) OthersInUse(Snapshot s)
    {
        var dirs = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in ProgramsService.Load())
        {
            if (p.Name == s.Name) continue;   // still listed (uninstall cancelled or not finished)
            names.Add(CleanName(p.Name));
            var loc = Environment.ExpandEnvironmentVariables(p.InstallLocation).TrimEnd('\\');
            if (loc.Length > 3) dirs.Add(Norm(loc));
            if (p.DisplayIcon.Length > 3 && Path.GetDirectoryName(p.DisplayIcon) is string icoDir && icoDir.Length > 3) dirs.Add(Norm(icoDir));
        }
        return (dirs, names);
    }

    public static List<Hit> Scan(Snapshot s, Action<string> progress)
    {
        var hits = new List<Hit>();
        var (otherDirs, otherNames) = OthersInUse(s);
        var names = s.Names.Where(n => !otherNames.Contains(n)).ToList();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool UsedByOther(string dir)
        {
            var n = Norm(dir);
            return otherDirs.Any(o => o == n || o.StartsWith(n + "\\") || n.StartsWith(o + "\\"));
        }

        void AddFolder(string dir, bool machine, bool strong, string reason)
        {
            if (!Directory.Exists(dir) || !SafeDir(dir) || UsedByOther(dir)) return;
            try { if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) return; } catch { return; }
            // A vendor folder that still holds another installed product (Epic Games\Epic Online Services…) isn't a leftover
            try { if (Directory.EnumerateDirectories(dir).Any(sd => otherNames.Contains(Path.GetFileName(sd)))) return; } catch { return; }
            var n = Norm(dir);
            if (seenPaths.Any(p => n == p || n.StartsWith(p + "\\"))) return;   // already covered by a parent
            // Still full of programs (games in a launcher's library, a cancelled uninstall…) → list it, but don't preselect
            if (strong && HasPrograms(dir)) { strong = false; reason = Tr("İçinde hâlâ program dosyaları var; içine bakmadan silme"); }
            seenPaths.RemoveWhere(p => p.StartsWith(n + "\\"));
            hits.RemoveAll(h => h.Kind == Kind.Folder && Norm(h.Path).StartsWith(n + "\\"));
            seenPaths.Add(n);
            hits.Add(new Hit(Kind.Folder, dir, machine, strong, reason, WinUtil.FolderSize(dir)));
        }

        // 1. The install folder itself
        progress(Tr("Kurulum klasörü kontrol ediliyor…"));
        if (s.InstallDir.Length > 0)
            AddFolder(s.InstallDir, !s.InstallDir.StartsWith(Known(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase), true,
                Tr("Kurulum klasöründe kalanlar"));

        // 2. Folders named after the program (or Publisher\Program)
        progress(Tr("Program verisi klasörleri aranıyor…"));
        var local = Known(Environment.SpecialFolder.LocalApplicationData);
        var docs = Known(Environment.SpecialFolder.MyDocuments);
        var roots = new (string dir, bool machine, bool userData)[]
        {
            (Known(Environment.SpecialFolder.ApplicationData), false, false),
            (local, false, false),
            (Path.Combine(local, "Programs"), false, false),
            (Path.Combine(Path.GetDirectoryName(local)!, "LocalLow"), false, false),
            (Known(Environment.SpecialFolder.CommonApplicationData), true, false),
            (Known(Environment.SpecialFolder.ProgramFiles), true, false),
            (Known(Environment.SpecialFolder.ProgramFilesX86), true, false),
            (Known(Environment.SpecialFolder.Programs), false, false),
            (Known(Environment.SpecialFolder.CommonPrograms), true, false),
            (docs, false, true),
            (Path.Combine(docs, "My Games"), false, true),
            (Path.Combine(Known(Environment.SpecialFolder.UserProfile), "Saved Games"), false, true),
        };
        foreach (var (root, machine, userData) in roots)
        {
            if (root.Length == 0 || !Directory.Exists(root)) continue;
            var reason = userData ? Tr("Kayıtlar veya belgeler olabilir; emin değilsen bırak") : Tr("Programın adını taşıyan veri klasörü");
            foreach (var name in names)
            {
                AddFolder(Path.Combine(root, name), machine, !userData, reason);
                if (s.Publisher.Length == 0) continue;
                var pubDir = Path.Combine(root, s.Publisher);
                var inPub = Path.Combine(pubDir, name);
                if (!Directory.Exists(inPub)) continue;
                // The vendor folder holds only this program → offer the vendor folder itself
                bool onlyThis;
                try { onlyThis = Directory.EnumerateFileSystemEntries(pubDir).All(e => Path.GetFileName(e).Equals(name, StringComparison.OrdinalIgnoreCase)); }
                catch { onlyThis = false; }
                if (onlyThis && !otherNames.Contains(s.Publisher)) AddFolder(pubDir, machine, !userData, reason);
                else AddFolder(inPub, machine, !userData, reason);
            }
        }

        // 3. Registry settings keys
        progress(Tr("Kayıt defteri anahtarları aranıyor…"));
        foreach (var (machine, basePath) in new[] { (false, "Software"), (true, "SOFTWARE"), (true, @"SOFTWARE\WOW6432Node") })
        {
            using var root = RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64).OpenSubKey(basePath);
            if (root == null) continue;
            foreach (var name in names)
            {
                AddKey(root, basePath, name, machine);
                if (s.Publisher.Length == 0 || Generic.Contains(s.Publisher)) continue;
                using var pub = root.OpenSubKey(s.Publisher);
                if (pub == null) continue;
                using var inPub = pub.OpenSubKey(name);
                if (inPub == null) continue;
                bool onlyThis = pub.ValueCount == 0 && pub.GetSubKeyNames().All(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (onlyThis && !otherNames.Contains(s.Publisher)) AddKey(root, basePath, s.Publisher, machine);
                else AddKey(root, basePath, s.Publisher + "\\" + name, machine);
            }
        }

        void AddKey(RegistryKey root, string basePath, string sub, bool machine)
        {
            if (Generic.Contains(sub)) return;
            using var k = root.OpenSubKey(sub);
            if (k == null) return;
            var path = basePath + "\\" + sub;
            if (hits.Any(h => h.Kind == Kind.Registry && h.Machine == machine && (h.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || path.StartsWith(h.Path + "\\", StringComparison.OrdinalIgnoreCase)))) return;
            if (PointsToOther(k, otherDirs)) return;
            hits.Add(new Hit(Kind.Registry, path, machine, true, Tr("Programın ayarları"), 0));
        }

        // 4. Shortcuts, tasks, services, firewall rules that now point to nothing
        foreach (var it in BrokenEntries.Scan(progress))
        {
            if (it.Kind == BrokenEntries.Kind.Network) continue;
            bool mine = (s.InstallDir.Length > 0 && it.Target.StartsWith(s.InstallDir + "\\", StringComparison.OrdinalIgnoreCase))
                        || s.Exes.Contains(Path.GetFileName(it.Target), StringComparer.OrdinalIgnoreCase)
                        || names.Any(n => it.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || it.Target.Contains("\\" + n + "\\", StringComparison.OrdinalIgnoreCase));
            if (!mine) continue;
            if (it.Kind == BrokenEntries.Kind.Shortcut && seenPaths.Any(p => Norm(it.Key).StartsWith(p + "\\"))) continue;   // inside a folder already listed
            hits.Add(new Hit(Kind.Entry, it.Key, it.Machine, it.Kind != BrokenEntries.Kind.Service,
                Trf("Artık olmayan dosyayı gösteriyor: {0}", it.Target), 0, it));
        }
        return hits;
    }

    private static bool HasPrograms(string dir)
    {
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return Directory.EnumerateFiles(dir, "*.exe", opts).Take(200)
                .Any(f => !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).Contains("uninstall", StringComparison.OrdinalIgnoreCase));
        }
        catch { return true; }
    }

    /// <summary>A settings key whose values point into another installed program's folder isn't ours to delete.</summary>
    private static bool PointsToOther(RegistryKey k, List<string> otherDirs)
    {
        try
        {
            foreach (var v in k.GetValueNames().Take(100))
                if (k.GetValue(v) is string s && s.Length > 3 && Path.IsPathRooted(s.Trim('"')))
                {
                    var n = Norm(s.Trim('"'));
                    if (otherDirs.Any(o => n == o || n.StartsWith(o + "\\"))) return true;
                }
        }
        catch { }
        return false;
    }

    // ---------------- Removal ----------------

    public static FixResult Remove(IEnumerable<Hit> hits, string programName)
    {
        var list = hits.ToList();
        var errors = new List<string>();
        int done = 0;

        // Folders → Recycle Bin, one by one so a locked folder doesn't block the rest
        var recycled = new List<string>();
        long bytes = 0;
        foreach (var h in list.Where(h => h.Kind == Kind.Folder))
        {
            if (h.Machine && !Sys.IsAdmin) { errors.Add(Trf("{0}: yönetici modu gerekir", h.Path)); continue; }
            if (RecycleBin.Send(new[] { h.Path }) && !Directory.Exists(h.Path)) { recycled.Add(h.Path); bytes += h.Size; }
            else errors.Add(Trf("{0}: silinemedi (bir program kullanıyor olabilir)", h.Path));
        }
        if (recycled.Count > 0)
        {
            ActionLog.Add(ActionKind.Recycled, Trf("“{0}” kalıntıları: {1} klasör Geri Dönüşüm Kutusu'na taşındı ({2})", programName, recycled.Count, Fmt.Bytes(bytes)),
                string.Join(", ", recycled.Take(4)), recycled);
            done += recycled.Count;
        }

        // Registry keys → exported, then deleted (RegistryLeftovers handles backup + undo)
        var keys = list.Where(h => h.Kind == Kind.Registry)
            .Select(h => new LeftoverItem { Kind = LeftoverKind.SoftwareKey, Machine = h.Machine, Key = h.Path, Name = Path.GetFileName(h.Path) }).ToList();
        if (keys.Count > 0)
        {
            var (deleted, errs) = RegistryLeftovers.Delete(keys);
            done += deleted;
            errors.AddRange(errs);
        }

        // Shortcuts, tasks, services, firewall rules
        var entries = list.Where(h => h.Entry != null).Select(h => h.Entry!).ToList();
        if (entries.Count > 0)
        {
            var r = BrokenEntries.Remove(entries);
            done += r.Done;
            errors.AddRange(r.Errors);
        }
        return new FixResult(done, errors, done > 0 ? Trf("✓ {0} kalıntı kaldırıldı, {1} yer açıldı. İşlem Geçmişi'nden geri alınabilir.", done, Fmt.Bytes(bytes)) : null);
    }
}
