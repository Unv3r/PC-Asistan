using System.Diagnostics;
using System.IO;

namespace PCAsistan.Core;

/// <summary>One top-level folder in AppData (Local, Roaming or LocalLow).</summary>
public class AppDataFolder
{
    public string Root { get; init; } = "";
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public long Size { get; set; }
    public long CacheSize { get; set; }
    public List<string> CacheDirs { get; } = new();
    public DateTime LastWrite { get; set; }
    /// <summary>The installed program it belongs to, if one was found.</summary>
    public string Owner { get; set; } = "";
    /// <summary>Windows' own folder (never offered for removal).</summary>
    public bool System { get; set; }
    /// <summary>A page of PC Asistan that deals with this folder better (Docker, developer caches, AI models, temp files).</summary>
    public string Page { get; set; } = "";
    public string PageLabel { get; set; } = "";

    /// <summary>Small enough for the Recycle Bin (a bigger folder would be deleted for good without asking).</summary>
    public bool CanRecycle => !System && Size <= 4L * 1073741824;
    public bool Orphan => !System && Owner.Length == 0 && Page.Length == 0 && (DateTime.Now - LastWrite).TotalDays >= 90;
    public string SizeText => Fmt.Bytes(Size);
    public string CacheText => CacheSize > 0 ? Fmt.Bytes(CacheSize) : "–";
    public string LastWriteText => LastWrite.Year < 2000 ? "–" : Fmt.Ago(LastWrite);
    public double LastWriteSort => (DateTime.Now - LastWrite).TotalDays;
    public string OwnerText => System ? Tr("Windows") : Owner.Length > 0 ? Owner : Page.Length > 0 ? PageLabel : Tr("Bulunamadı");
    public string StateText => Orphan ? Tr("Sahibi yok, 90+ gündür değişmedi") : System ? Tr("Windows'a ait") : Owner.Length > 0 ? Tr("Program kurulu") : Page.Length > 0 ? Tr("Özel sayfası var") : Tr("Kullanımda");
}

/// <summary>What fills AppData: each program's folder, its cache, and folders left behind by removed programs.</summary>
public static class AppDataService
{
    public static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static string LocalLow => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");

    private static readonly HashSet<string> SystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Packages", "Programs", "Temp", "Comms", "ConnectedDevicesPlatform", "D3DSCache", "CrashDumps", "PeerDistRepub",
        "Publishers", "VirtualStore", "Microsoft_Corporation", "IconCache.db", "PlaceholderTileLogoFolder", "PCAsistan", "Intel", "Adobe",
        "History", "Application Data", "Temporary Internet Files", "GameDVR", "SquirrelTemp", "Windows", "MicrosoftEdge", "Sun", "NuGet",
        "pip", "npm-cache", "Package Cache", "fontconfig", "OneDrive", "Speech Graphics", "Mozilla", "Low"
    };

    /// <summary>Names of folders that only hold caches: safe to empty, the program rebuilds them.</summary>
    private static readonly HashSet<string> CacheNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "Caches", "Code Cache", "GPUCache", "GrShaderCache", "ShaderCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
        "CacheStorage", "Crashpad", "CrashDumps", "Crash Reports", "DXCache", "GLCache", "NV_Cache", "CachedData", "CachedExtensionVSIXs",
        "logs", "Logs", "blob_storage", "temp", "Temp", "tmp", "INetCache"
    };

    /// <summary>Folders a dedicated page handles (a delete here would break them or a better tool exists).</summary>
    private static readonly (string name, string page, string label)[] Pages =
    {
        ("Docker", "docker", "Docker"), ("Temp", "clean", "Gereksiz Dosyalar"), ("Android", "dev", "Geliştirici Temizliği"),
        ("uv", "dev", "Geliştirici Temizliği"), ("ms-playwright", "dev", "Geliştirici Temizliği"), ("pip", "dev", "Geliştirici Temizliği"),
        ("npm-cache", "dev", "Geliştirici Temizliği"), ("Yarn", "dev", "Geliştirici Temizliği"), ("pnpm", "dev", "Geliştirici Temizliği"),
        ("NuGet", "dev", "Geliştirici Temizliği"), ("Gradle", "dev", "Geliştirici Temizliği"), ("JetBrains", "dev", "Geliştirici Temizliği"),
        ("Ollama", "ai", "Yapay Zekâ Modelleri"), ("lm-studio", "ai", "Yapay Zekâ Modelleri"), ("LM Studio", "ai", "Yapay Zekâ Modelleri"),
        ("huggingface", "ai", "Yapay Zekâ Modelleri"), ("Packages", "apps", "Programlar"), ("Programs", "apps", "Programlar"),
        ("NVIDIA", "clean", "Gereksiz Dosyalar"), ("D3DSCache", "clean", "Gereksiz Dosyalar"), ("CrashDumps", "clean", "Gereksiz Dosyalar"),
    };

    public static List<AppDataFolder> Scan(Action<string>? progress, CancellationToken ct)
    {
        var folders = new List<AppDataFolder>();
        foreach (var (root, label) in new[] { (Local, "Local"), (Roaming, "Roaming"), (LocalLow, "LocalLow") })
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var d in new DirectoryInfo(root).EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    folders.Add(new AppDataFolder { Root = label, Name = d.Name, Path = d.FullName, System = SystemNames.Contains(d.Name) });
            }
            catch { }
        }

        progress?.Invoke(Tr("Klasörler ölçülüyor…"));
        int done = 0;
        Parallel.ForEach(folders, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, f =>
        {
            Measure(f, ct);
            int n = Interlocked.Increment(ref done);
            if (n % 10 == 0) progress?.Invoke(Trf("Klasörler ölçülüyor… {0}/{1}", n, folders.Count));
        });

        progress?.Invoke(Tr("Programlarla eşleştiriliyor…"));
        var programs = ProgramsService.Load();
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { foreach (var p in Process.GetProcesses()) { running.Add(p.ProcessName); p.Dispose(); } } catch { }
        foreach (var f in folders)
        {
            var page = Pages.FirstOrDefault(p => p.name.Equals(f.Name, StringComparison.OrdinalIgnoreCase));
            if (page.page != null) { f.Page = page.page; f.PageLabel = Tr(page.label); }
            f.Owner = OwnerOf(f.Name, programs, running);
        }
        return folders.Where(f => f.Size > 0).OrderByDescending(f => f.Size).ToList();
    }

    private static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string OwnerOf(string folder, List<InstalledProgram> programs, HashSet<string> running)
    {
        var n = Norm(folder);
        if (n.Length < 3) return "";
        // a folder named after the program, its publisher, or its install folder
        foreach (var p in programs)
        {
            var pn = Norm(p.Name);
            if (pn.StartsWith(n) || (n.Length >= 5 && pn.Contains(n)) || (pn.Length >= 5 && n.Contains(pn))) return p.Name;
            var loc = p.InstallLocation.Length > 3 ? Norm(System.IO.Path.GetFileName(p.InstallLocation.TrimEnd('\\'))) : "";
            if (loc.Length >= 3 && loc == n) return p.Name;
        }
        foreach (var p in programs)
        {
            var pub = Norm(p.Publisher);
            if (pub.Length >= 4 && (pub == n || pub.StartsWith(n) || n.StartsWith(pub))) return p.Name;
        }
        if (running.Any(r => Norm(r) == n)) return folder;
        return "";
    }

    private static readonly EnumerationOptions Opts = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static void Measure(AppDataFolder f, CancellationToken ct)
    {
        // Walk the folder once: total size, newest change, and the cache folders inside it (up to 5 levels down)
        var stack = new Stack<(DirectoryInfo dir, int depth, bool inCache)>();
        try { stack.Push((new DirectoryInfo(f.Path), 0, false)); } catch { return; }
        long size = 0, cache = 0;
        DateTime newest = DateTime.MinValue;
        while (stack.Count > 0)
        {
            if (ct.IsCancellationRequested) return;
            var (dir, depth, inCache) = stack.Pop();
            try
            {
                foreach (var fi in dir.EnumerateFiles("*", Opts))
                {
                    size += fi.Length;
                    if (inCache) cache += fi.Length;
                    if (fi.LastWriteTime > newest) newest = fi.LastWriteTime;
                }
                foreach (var sub in dir.EnumerateDirectories("*", Opts))
                {
                    bool c = inCache || (depth < 5 && CacheNames.Contains(sub.Name));
                    if (c && !inCache) lock (f.CacheDirs) f.CacheDirs.Add(sub.FullName);
                    stack.Push((sub, depth + 1, c));
                }
            }
            catch { }
        }
        f.Size = size;
        f.CacheSize = cache;
        f.LastWrite = newest;
    }

    /// <summary>Empties a folder's caches (files in use are skipped). Returns the bytes freed.</summary>
    public static long CleanCache(AppDataFolder f)
    {
        var item = new CleanItem { Name = Trf("{0} önbelleği", f.Name), Dirs = f.CacheDirs.ToList() };
        long freed = CleanupService.Clean(item);
        ActionLog.Add(ActionKind.Cleanup, Trf("{0} önbelleği temizlendi: {1}", f.Name, Fmt.Bytes(freed)), f.Path);
        f.Size -= freed;
        f.CacheSize = Math.Max(0, f.CacheSize - freed);
        return freed;
    }

    /// <summary>Moves a left-behind folder to the Recycle Bin (can be undone from Action History).</summary>
    public static bool Recycle(AppDataFolder f)
    {
        if (!f.CanRecycle || !Directory.Exists(f.Path)) return false;
        if (!RecycleBin.Send(new[] { f.Path }) || Directory.Exists(f.Path)) return false;
        ActionLog.Recycled(new[] { f.Path }, f.Size, Tr("AppData"));
        return true;
    }
}
