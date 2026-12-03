using System.IO;

namespace PCAsistan.Core;

public class CleanItem : Observable
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Group { get; init; } = "";
    /// <summary>Varsayılan olarak seçili gelsin mi (güvenle silinebilir).</summary>
    public bool Safe { get; init; } = true;
    public bool NeedsAdmin { get; init; }
    public bool IsRecycleBin { get; init; }
    /// <summary>Bu kadar saatten yeni dosyalar silinmez (çalışan kurulumları bozmamak için).</summary>
    public int MinAgeHours { get; init; }
    public List<string> Dirs { get; init; } = new();
    public List<(string dir, string pattern)> FilePatterns { get; init; } = new();

    private long _size; public long Size { get => _size; set { Set(ref _size, value); Raise(nameof(SizeText)); } }
    private long _count; public long Count { get => _count; set { Set(ref _count, value); Raise(nameof(CountText)); } }
    private bool _selected; public bool Selected { get => _selected; set => Set(ref _selected, value); }
    public string SizeText => Fmt.Bytes(Size);
    public string CountText => Count > 0 ? Trf("{0:N0} dosya", Count) : "";
    public bool Available => !NeedsAdmin || Sys.IsAdmin;
    public string AdminNote => Available ? "" : Tr("Yönetici modu gerekir");
}

public static class CleanupService
{
    private static readonly EnumerationOptions Rec = new()
    {
        IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint
    };

    private static string Env(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    private static List<string> BrowserCaches()
    {
        var local = Env(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Env(Environment.SpecialFolder.ApplicationData);
        var dirs = new List<string>();
        string[] chromium =
        {
            Path.Combine(local, @"Google\Chrome\User Data"),
            Path.Combine(local, @"Microsoft\Edge\User Data"),
            Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"),
            Path.Combine(local, @"Vivaldi\User Data"),
        };
        foreach (var ud in chromium.Where(Directory.Exists))
        {
            IEnumerable<string> profiles;
            try { profiles = Directory.EnumerateDirectories(ud).Where(p => File.Exists(Path.Combine(p, "Preferences"))); }
            catch { continue; }
            foreach (var p in profiles)
                foreach (var c in new[] { "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage" })
                    dirs.Add(Path.Combine(p, c));
            dirs.Add(Path.Combine(ud, "ShaderCache"));
            dirs.Add(Path.Combine(ud, "GrShaderCache"));
        }
        foreach (var opera in new[] { @"Opera Software\Opera Stable", @"Opera Software\Opera GX Stable" })
        {
            dirs.Add(Path.Combine(local, opera, "Cache"));
            dirs.Add(Path.Combine(roaming, opera, "Code Cache"));
        }
        var ff = Path.Combine(local, @"Mozilla\Firefox\Profiles");
        if (Directory.Exists(ff))
            try { dirs.AddRange(Directory.EnumerateDirectories(ff).Select(p => Path.Combine(p, "cache2"))); } catch { }
        return dirs;
    }

    public static List<CleanItem> Definitions()
    {
        var local = Env(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Env(Environment.SpecialFolder.ApplicationData);
        var progData = Env(Environment.SpecialFolder.CommonApplicationData);
        var win = Env(Environment.SpecialFolder.Windows);
        var home = Env(Environment.SpecialFolder.UserProfile);

        return new List<CleanItem>
        {
            new() { Group = Tr("Sistem"), Name = Tr("Geri Dönüşüm Kutusu"), IsRecycleBin = true,
                    Description = Tr("Sildiğin dosyalar burada yer kaplamaya devam eder. Boşaltınca geri alınamaz.") },
            new() { Group = Tr("Sistem"), Name = Tr("Kullanıcı geçici dosyaları"), MinAgeHours = 24,
                    Description = Tr("Programların bıraktığı geçici dosyalar (%TEMP%). Son 24 saattekiler korunur."),
                    Dirs = { Path.GetTempPath() } },
            new() { Group = Tr("Sistem"), Name = Tr("Windows geçici dosyaları"), MinAgeHours = 24, NeedsAdmin = true,
                    Description = Tr("Windows'un geçici klasörü. Son 24 saattekiler korunur."),
                    Dirs = { Path.Combine(win, "Temp") } },
            new() { Group = Tr("Sistem"), Name = Tr("Windows Update indirmeleri"), NeedsAdmin = true, MinAgeHours = 72,
                    Description = Tr("Kurulmuş güncellemelerin indirilen dosyaları. Gerekirse Windows yeniden indirir."),
                    Dirs = { Path.Combine(win, @"SoftwareDistribution\Download") } },
            new() { Group = Tr("Sistem"), Name = Tr("Teslim İyileştirme önbelleği"), NeedsAdmin = true,
                    Description = Tr("Güncellemeleri diğer bilgisayarlarla paylaşmak için tutulan kopyalar."),
                    Dirs = { Path.Combine(win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") } },
            new() { Group = Tr("Sistem"), Name = Tr("Hata raporları ve çökme dökümleri"),
                    Description = Tr("Program çökmelerinden kalan rapor ve döküm dosyaları."),
                    Dirs = { Path.Combine(local, "CrashDumps"), Path.Combine(progData, @"Microsoft\Windows\WER\ReportArchive"),
                             Path.Combine(progData, @"Microsoft\Windows\WER\ReportQueue"), Path.Combine(local, @"Microsoft\Windows\WER") } },
            new() { Group = Tr("Sistem"), Name = Tr("Küçük resim önbelleği"),
                    Description = Tr("Gezginin resim önizlemeleri. Gerektikçe yeniden oluşturulur. Kullanımdakiler atlanır."),
                    FilePatterns = { (Path.Combine(local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db"),
                                     (Path.Combine(local, @"Microsoft\Windows\Explorer"), "iconcache_*.db") } },
            new() { Group = Tr("Sistem"), Name = Tr("Ekran kartı gölgelendirici önbelleği"), Safe = false,
                    Description = Tr("DirectX / NVIDIA / AMD shader önbellekleri. Silinirse oyunlar ilk açılışta bir süre takılabilir; yeniden oluşturulur."),
                    Dirs = { Path.Combine(local, "D3DSCache"), Path.Combine(local, @"NVIDIA\DXCache"), Path.Combine(local, @"NVIDIA\GLCache"),
                             Path.Combine(local, @"AMD\DxCache"), Path.Combine(local, @"AMD\GLCache"), Path.Combine(local, @"AMD\VkCache") } },

            new() { Group = Tr("Tarayıcılar"), Name = Tr("Tarayıcı önbellekleri"),
                    Description = Tr("Chrome, Edge, Brave, Opera, Firefox önbellekleri. Şifreler, geçmiş ve çerezler SİLİNMEZ. Açık tarayıcının dosyaları atlanır."),
                    Dirs = BrowserCaches() },
            new() { Group = Tr("Uygulamalar"), Name = Tr("Discord / Teams önbelleği"),
                    Description = Tr("Sohbet uygulamalarının önbellek dosyaları. Mesajlar silinmez."),
                    Dirs = { Path.Combine(roaming, @"discord\Cache"), Path.Combine(roaming, @"discord\Code Cache"),
                             Path.Combine(roaming, @"discord\GPUCache"),
                             Path.Combine(local, @"Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\Default\Cache") } },

            new() { Group = Tr("Geliştirici"), Name = Tr("npm / pip / NuGet önbellekleri"), Safe = false,
                    Description = Tr("Paket yöneticilerinin indirme önbellekleri. Silinirse paketler tekrar indirilir."),
                    Dirs = { Path.Combine(local, "npm-cache"), Path.Combine(roaming, "npm-cache"), Path.Combine(local, @"pip\Cache"),
                             Path.Combine(local, @"NuGet\v3-cache"), Path.Combine(local, @"Yarn\Cache") } },
            new() { Group = Tr("Geliştirici"), Name = Tr("Eski günlük (log) dosyaları"), Safe = false, MinAgeHours = 24 * 30,
                    Description = Tr("Uygulamaların 30 günden eski .log dosyaları (AppData içinde)."),
                    FilePatterns = { (local, "*.log"), (roaming, "*.log") } },
        };
    }

    private static IEnumerable<FileInfo> Files(CleanItem item)
    {
        var cutoff = DateTime.Now.AddHours(-item.MinAgeHours);
        foreach (var d in item.Dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(d)) continue;
            IEnumerable<FileInfo> e;
            try { e = new DirectoryInfo(d).EnumerateFiles("*", Rec); } catch { continue; }
            foreach (var f in e)
                if (item.MinAgeHours == 0 || f.LastWriteTime < cutoff) yield return f;
        }
        foreach (var (d, pat) in item.FilePatterns)
        {
            if (!Directory.Exists(d)) continue;
            IEnumerable<FileInfo> e;
            try { e = new DirectoryInfo(d).EnumerateFiles(pat, pat.StartsWith("*.") ? Rec : new EnumerationOptions { IgnoreInaccessible = true }); }
            catch { continue; }
            foreach (var f in e)
                if (item.MinAgeHours == 0 || f.LastWriteTime < cutoff) yield return f;
        }
    }

    public static List<CleanItem> Analyze()
    {
        var items = Definitions();
        Parallel.ForEach(items, Measure);
        return items;
    }

    public static void Measure(CleanItem item)
    {
        if (item.IsRecycleBin)
        {
            var (s, c) = RecycleBin.Query();
            item.Size = s; item.Count = c;
        }
        else
        {
            long size = 0, count = 0;
            try { foreach (var f in Files(item)) { size += f.Length; count++; } } catch { }
            item.Size = size; item.Count = count;
        }
        item.Selected = item.Safe && item.Available && item.Size > 0;
    }

    /// <summary>Seçilen öğeyi temizler; boşaltılan bayt miktarını döndürür.</summary>
    public static long Clean(CleanItem item)
    {
        if (!item.Available) return 0;
        if (item.IsRecycleBin)
        {
            var before = RecycleBin.Query().size;
            RecycleBin.Empty();
            return Math.Max(0, before - RecycleBin.Query().size);
        }

        long freed = 0;
        foreach (var f in Files(item).ToList())
        {
            try
            {
                long len = f.Length;
                if (f.IsReadOnly) f.IsReadOnly = false;
                f.Delete();
                freed += len;
            }
            catch { /* kullanımda veya izin yok: atla */ }
        }
        // Boşalan alt klasörleri kaldır (kök klasörlere dokunma)
        foreach (var d in item.Dirs.Where(Directory.Exists))
        {
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(d, "*", Rec).OrderByDescending(s => s.Length))
                    try { if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub); } catch { }
            }
            catch { }
        }
        return freed;
    }
}
