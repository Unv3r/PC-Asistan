using System.IO;

namespace PCAsistan.Core;

public class DevItem : Observable
{
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Location { get; init; } = "";
    /// <summary>Silinecek klasör ve dosyalar.</summary>
    public List<string> Targets { get; init; } = new();
    public DateTime? LastActivity { get; init; }
    public string Note { get; init; } = "";
    public bool IsCache { get; init; }
    private long _size; public long Size { get => _size; set { Set(ref _size, value); Raise(nameof(SizeText)); } }
    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "…";
    private bool _sel; public bool Selected { get => _sel; set => Set(ref _sel, value); }
    public string LastActivityText => Fmt.Ago(LastActivity);
    public DateTime LastSort => LastActivity ?? DateTime.MinValue;
    public string TargetsText => string.Join(", ", Targets.Select(t => Path.GetFileName(t.TrimEnd('\\'))).Distinct());
}

/// <summary>Projelerdeki yeniden oluşturulabilir klasörleri ve geliştirici önbelleklerini bulur.</summary>
public static class DevCleanupService
{
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppData", "node_modules", ".git", "Windows", "Program Files", "Program Files (x86)", "ProgramData",
        "$Recycle.Bin", "System Volume Information", "SteamLibrary", "steamapps", "Epic Games", ".gradle", ".nuget",
        ".android", ".cache", ".m2", ".cargo", ".rustup", ".vscode", ".ollama", "OneDrive", "Library", "bin", "obj",
        "build", "target", ".venv", "venv", "Recovery", "$WinREAgent", "Games"
    };

    private static readonly EnumerationOptions Shallow = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };

    public static List<string> DefaultRoots()
    {
        var roots = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed && !d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase)))
            roots.Add(d.RootDirectory.FullName);
        return roots;
    }

    public static List<DevItem> FindProjects(IEnumerable<string> roots, Action<string>? progress, CancellationToken ct)
    {
        var list = new List<DevItem>();
        foreach (var root in roots) Walk(new DirectoryInfo(root), 0, list, progress, ct);
        return list;
    }

    private static void Walk(DirectoryInfo dir, int depth, List<DevItem> list, Action<string>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (depth > 7) return;
        List<DirectoryInfo> subs;
        HashSet<string> files;
        try
        {
            subs = dir.EnumerateDirectories("*", Shallow).ToList();
            files = dir.EnumerateFiles("*", Shallow).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch { return; }
        if (depth <= 3) progress?.Invoke(dir.FullName);

        var subNames = subs.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var item = Detect(dir, files, subNames);
        if (item != null)
        {
            list.Add(item);
            // İç içe projeler için alt klasörlere de bak (monorepo), ama artefakt klasörlerine girme
        }

        foreach (var s in subs)
        {
            if (SkipDirs.Contains(s.Name) || s.Name.StartsWith('.') && depth > 0) continue;
            Walk(s, depth + 1, list, progress, ct);
        }
    }

    private static DevItem? Detect(DirectoryInfo dir, HashSet<string> files, HashSet<string> subs)
    {
        var targets = new List<string>();
        var kinds = new List<string>();
        void T(string name) { if (subs.Contains(name)) targets.Add(Path.Combine(dir.FullName, name)); }

        if (files.Contains("package.json"))
        {
            kinds.Add("Node.js");
            T("node_modules"); T(".next"); T(".nuxt"); T(".turbo"); T(".parcel-cache"); T(".svelte-kit");
            var ang = Path.Combine(dir.FullName, ".angular", "cache");
            if (Directory.Exists(ang)) targets.Add(ang);
        }
        if (files.Any(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)))
        {
            kinds.Add(".NET"); T("bin"); T("obj");
        }
        if (files.Contains("build.gradle") || files.Contains("build.gradle.kts") || files.Contains("settings.gradle") || files.Contains("settings.gradle.kts"))
        {
            kinds.Add("Gradle / Android"); T("build"); T(".gradle");
            var appBuild = Path.Combine(dir.FullName, "app", "build");
            if (Directory.Exists(appBuild)) targets.Add(appBuild);
        }
        if (subs.Contains("Assets") && subs.Contains("ProjectSettings"))
        {
            kinds.Add("Unity"); T("Library"); T("Temp"); T("obj"); T("Logs");
        }
        if (files.Contains("Cargo.toml")) { kinds.Add("Rust"); T("target"); }
        if (files.Contains("pubspec.yaml")) { kinds.Add("Flutter"); T("build"); T(".dart_tool"); }
        foreach (var v in new[] { ".venv", "venv", "env" })
            if (subs.Contains(v) && File.Exists(Path.Combine(dir.FullName, v, "pyvenv.cfg")))
            {
                kinds.Add("Python"); targets.Add(Path.Combine(dir.FullName, v));
            }

        if (targets.Count == 0) return null;
        return new DevItem
        {
            Name = dir.Name,
            Kind = string.Join(" + ", kinds.Distinct()),
            Location = dir.FullName,
            Targets = targets.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            LastActivity = LastActivity(dir, targets),
        };
    }

    /// <summary>Kaynak dosyalarda (artefaktlar hariç) en son değişiklik zamanı.</summary>
    private static DateTime? LastActivity(DirectoryInfo dir, List<string> targets)
    {
        var skip = targets.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        DateTime best = DateTime.MinValue;
        int budget = 3000;
        void Scan(DirectoryInfo d, int depth)
        {
            if (budget <= 0 || depth > 4) return;
            try
            {
                foreach (var f in d.EnumerateFiles("*", Shallow))
                {
                    if (--budget <= 0) return;
                    if (f.LastWriteTime > best) best = f.LastWriteTime;
                }
                foreach (var s in d.EnumerateDirectories("*", Shallow))
                    if (!skip.Contains(s.Name) && !SkipDirs.Contains(s.Name) && !s.Name.StartsWith('.')) Scan(s, depth + 1);
            }
            catch { }
        }
        Scan(dir, 0);
        return best == DateTime.MinValue ? null : best;
    }

    public static List<DevItem> FindCaches()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var list = new List<DevItem>();
        void C(string name, string note, bool selected, params string[] paths)
        {
            var existing = paths.Where(Directory.Exists).ToList();
            if (existing.Count == 0) return;
            list.Add(new DevItem { Name = name, Kind = Tr("Önbellek"), Location = existing[0], Targets = existing, Note = note, IsCache = true, Selected = selected });
        }

        C(Tr("Gradle önbelleği"), Tr("İndirilen bağımlılıklar ve derleme dönüşümleri. Sonraki derlemede yeniden indirilir."), true,
          Path.Combine(home, @".gradle\caches"));
        C(Tr("Gradle sürümleri (wrapper)"), Tr("Projelerin indirdiği Gradle dağıtımları. Gerekince yeniden indirilir."), false,
          Path.Combine(home, @".gradle\wrapper\dists"));
        C(Tr("npm önbelleği"), Tr("Paket indirme önbelleği."), true, Path.Combine(local, "npm-cache"), Path.Combine(roaming, "npm-cache"));
        C(Tr("pnpm deposu"), Tr("pnpm paket deposu. Silinirse projeler paketleri yeniden indirir."), false, Path.Combine(local, @"pnpm\store"), Path.Combine(local, "pnpm-store"));
        C(Tr("Yarn önbelleği"), Tr("Paket indirme önbelleği."), true, Path.Combine(local, @"Yarn\Cache"));
        C(Tr("pip önbelleği"), Tr("Python paket indirme önbelleği."), true, Path.Combine(local, @"pip\Cache"));
        C(Tr("NuGet paketleri"), Tr(".NET paketleri. Sonraki derlemede yeniden indirilir."), false, Path.Combine(home, @".nuget\packages"));
        C(Tr("NuGet HTTP önbelleği"), Tr("İndirme önbelleği."), true, Path.Combine(local, @"NuGet\v3-cache"), Path.Combine(local, @"NuGet\plugins-cache"));
        C(Tr("Maven deposu"), Tr("Java bağımlılıkları. Yeniden indirilir."), false, Path.Combine(home, @".m2\repository"));
        C(Tr("Cargo kayıt önbelleği"), Tr("Rust paket önbelleği."), false, Path.Combine(home, @".cargo\registry\cache"));
        C(Tr("Unity önbellekleri"), Tr("Unity paket ve asset önbellekleri."), true, Path.Combine(local, @"Unity\cache"), Path.Combine(roaming, @"Unity\Asset Store-5.x"));
        C(Tr("Expo / React Native önbelleği"), Tr("İndirilen Expo Go ve şablonlar."), true, Path.Combine(home, ".expo"));
        C(Tr("VS Code eski eklenti önbelleği"), Tr("Eklenti indirme önbelleği."), true, Path.Combine(roaming, @"Code\CachedExtensionVSIXs"), Path.Combine(roaming, @"Code\Cache"), Path.Combine(roaming, @"Code\CachedData"));

        // Android emülatörleri: her biri ayrı
        var avdDir = Path.Combine(home, @".android\avd");
        if (Directory.Exists(avdDir))
            foreach (var avd in Directory.EnumerateDirectories(avdDir, "*.avd"))
            {
                var name = Path.GetFileNameWithoutExtension(avd);
                var ini = Path.Combine(avdDir, name + ".ini");
                list.Add(new DevItem
                {
                    Name = Trf("Android emülatörü: {0}", name.Replace('_', ' ')), Kind = Tr("Emülatör"), Location = avd,
                    Targets = File.Exists(ini) ? new() { avd, ini } : new() { avd },
                    Note = Tr("Emülatör ve içindeki veriler silinir. Android Studio'dan yeniden oluşturabilirsin."),
                    IsCache = true, LastActivity = new DirectoryInfo(avd).LastWriteTime
                });
            }
        var sdkImages = Path.Combine(local, @"Android\Sdk\system-images");
        C(Tr("Android sistem görüntüleri"), Tr("Emülatörlerin kullandığı Android imajları. Silinirse emülatörler açılmaz."), false, sdkImages);
        return list;
    }

    public static long Measure(DevItem item, CancellationToken ct) =>
        item.Targets.Sum(t => File.Exists(t) ? new FileInfo(t).Length : Shell.FolderSize(t, ct));

    public static (long freed, int failed) Delete(DevItem item)
    {
        long before = item.Size;
        int fail = 0;
        foreach (var t in item.Targets)
        {
            if (File.Exists(t)) { try { File.Delete(t); } catch { fail++; } }
            else fail += Shell.DeleteFolder(t);
        }
        long left = item.Targets.Sum(t => Directory.Exists(t) ? Shell.FolderSize(t) : File.Exists(t) ? new FileInfo(t).Length : 0);
        item.Size = left;
        return (Math.Max(0, before - left), fail);
    }
}
