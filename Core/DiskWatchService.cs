using System.Collections.Concurrent;
using System.IO;

namespace PCAsistan.Core;

public class FolderWrite
{
    public string Folder { get; init; } = "";
    public long Size { get; init; }
    public int Files { get; init; }
    public string SizeText => Fmt.Bytes(Size);
}

/// <summary>
/// Sabit sürücülerdeki dosya yazmalarını (FileSystemWatcher) izler. İki işe yarar:
/// C: kısa sürede çok dolarsa hangi klasörün büyüdüğünü söylemek ve kurulum izleyicide bir programın diske ne bıraktığını bulmak.
/// </summary>
public static class DiskWatchService
{
    private record struct Hit(DateTime Time, bool Created, bool IsDir);
    private static readonly List<FileSystemWatcher> Watchers = new();
    private static readonly ConcurrentDictionary<string, Hit> Changes = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxEntries = 250_000;
    public static int Overflows { get; private set; }
    public static bool Running => Watchers.Count > 0;
    private static readonly string[] Ignore =
    {
        History.Dir, Path.Combine(Path.GetTempPath(), "PCAsistan")
    };

    public static void Start()
    {
        if (Running) return;
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed && d.DriveFormat == "NTFS"))
        {
            try
            {
                var w = new FileSystemWatcher(d.RootDirectory.FullName)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
                };
                w.Created += (_, e) => Record(e.FullPath, true);
                w.Changed += (_, e) => Record(e.FullPath, false);
                w.Renamed += (_, e) => Record(e.FullPath, true);
                w.Error += (_, _) => Overflows++;
                w.EnableRaisingEvents = true;
                Watchers.Add(w);
            }
            catch { }
        }
    }

    public static void Stop()
    {
        foreach (var w in Watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
        Watchers.Clear();
    }

    private static void Record(string path, bool created)
    {
        foreach (var ig in Ignore) if (path.StartsWith(ig, StringComparison.OrdinalIgnoreCase)) return;
        if (Changes.Count >= MaxEntries && !Changes.ContainsKey(path)) return;
        Changes.AddOrUpdate(path, _ => new Hit(DateTime.Now, created, false), (_, old) => new Hit(DateTime.Now, old.Created || created, false));
    }

    /// <summary>24 saatten eski kayıtları atar.</summary>
    public static void Prune()
    {
        var cutoff = DateTime.Now.AddHours(-24);
        foreach (var kv in Changes) if (kv.Value.Time < cutoff) Changes.TryRemove(kv.Key, out _);
    }

    /// <summary>Belirli bir andan sonra yazılan/oluşturulan yollar.</summary>
    public static List<(string path, bool created)> Since(DateTime t) =>
        Changes.Where(kv => kv.Value.Time >= t).Select(kv => (kv.Key, kv.Value.Created)).ToList();

    /// <summary>Son dönemde en çok veri yazılan klasörler (yazılan dosyaların şu anki boyutları toplamı).</summary>
    public static List<FolderWrite> TopWrites(DateTime since, string? drivePrefix = null, int depth = 4, int take = 15)
    {
        var groups = new Dictionary<string, (long size, int files)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, _) in Since(since))
        {
            if (drivePrefix != null && !path.StartsWith(drivePrefix, StringComparison.OrdinalIgnoreCase)) continue;
            long len;
            try { var fi = new FileInfo(path); if (!fi.Exists) continue; len = fi.Length; } catch { continue; }
            var key = FolderKey(path, depth);
            var g = groups.GetValueOrDefault(key);
            groups[key] = (g.size + len, g.files + 1);
        }
        return groups.OrderByDescending(kv => kv.Value.size).Take(take)
                     .Select(kv => new FolderWrite { Folder = kv.Key, Size = kv.Value.size, Files = kv.Value.files }).ToList();
    }

    /// <summary>Yolun ilk n bileşeni (ör. C:\Users\<ad>\AppData\Local). Kullanıcı klasörü altında bir seviye daha derine iner.</summary>
    public static string FolderKey(string path, int depth)
    {
        var dir = Path.GetDirectoryName(path) ?? path;
        var parts = dir.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        int n = depth;
        if (parts.Length > 2 && parts[1].Equals("Users", StringComparison.OrdinalIgnoreCase)) n++;
        if (parts.Length > 3 && parts[3].Equals("AppData", StringComparison.OrdinalIgnoreCase)) n++;
        return string.Join('\\', parts.Take(Math.Min(n, parts.Length))) + (parts.Length == 1 ? "\\" : "");
    }

    // ---- Ani dolma alarmı ----
    private static readonly List<(DateTime t, long free)> FreeHistory = new();
    private static DateTime _lastSurgeWarn = DateTime.MinValue;

    /// <summary>Tepsiden 5 dakikada bir çağrılır. Son bir saatte sistem sürücüsü eşikten fazla dolduysa (başlık, mesaj) döner.</summary>
    public static (string title, string message)? CheckSurge()
    {
        Prune();
        var s = AppSettings.Current;
        var sysRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        long free;
        try { free = new DriveInfo(sysRoot).AvailableFreeSpace; } catch { return null; }
        var now = DateTime.Now;
        FreeHistory.Add((now, free));
        FreeHistory.RemoveAll(x => (now - x.t).TotalMinutes > 70);
        if (!s.SurgeEnabled || FreeHistory.Count < 2) return null;
        var hourAgo = FreeHistory.Where(x => (now - x.t).TotalMinutes >= 50).Select(x => (long?)x.free).FirstOrDefault() ?? FreeHistory[0].free;
        long drop = hourAgo - free;
        if (drop < (long)s.SurgeGb << 30 || (now - _lastSurgeWarn).TotalHours < 2) return null;
        _lastSurgeWarn = now;
        var top = TopWrites(now.AddMinutes(-70), sysRoot, 4, 3);
        var who = top.Count == 0 ? "" : Tr(" En çok büyüyen: ") + string.Join(", ", top.Select(t => $"{Shorten(t.Folder)} ({t.SizeText})"));
        return (Trf("{0} son bir saatte {1} doldu", sysRoot.TrimEnd('\\'), Fmt.Bytes(drop)), Trf("Boş alan {0} kaldı.{1}", Fmt.Bytes(free), who));
    }

    public static string Shorten(string folder)
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return folder.StartsWith(user, StringComparison.OrdinalIgnoreCase) ? "~" + folder[user.Length..] : folder;
    }
}
