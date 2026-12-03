using System.Collections.Concurrent;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCAsistan.Core;

public class Photo : Observable
{
    public string Path { get; init; } = "";
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public long Size { get; init; }
    public DateTime Date { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public ulong Hash { get; init; }
    public string Info => $"{Width}×{Height} · {Fmt.Bytes(Size)}";
    public string DateText => Date.ToString("dd.MM.yyyy");
    private bool _selected; public bool Selected { get => _selected; set => Set(ref _selected, value); }
    private bool _best; public bool IsBest { get => _best; set { Set(ref _best, value); Raise(nameof(BestText)); } }
    public string BestText => _best ? Tr("En iyi kopya") : "";
    private ImageSource? _thumb; public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }
}

public class PhotoGroup
{
    public string Title { get; init; } = "";
    public List<Photo> Photos { get; init; } = new();
    public long Wasted => Photos.Where(p => !p.IsBest).Sum(p => p.Size);
    public string Summary => Trf("{0} benzer fotoğraf · {1} kazanılabilir", Photos.Count, Fmt.Bytes(Wasted));
}

/// <summary>
/// Birebir aynı olmasa da görsel olarak çok benzeyen fotoğrafları "fark karması" (dHash) ile bulur:
/// yeniden boyutlandırılmış, yeniden kaydedilmiş, hafif düzenlenmiş kopyalar ve seri çekimler.
/// </summary>
public static class PhotoService
{
    public static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".heic", ".heif", ".tif", ".tiff", ".jfif" };

    private static readonly string CacheFile = System.IO.Path.Combine(History.Dir, "photo-hashes.json");
    private record CacheEntry(long Size, long Ticks, ulong Hash, int W, int H);

    public static string DefaultFolder => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    public static List<string> Collect(IEnumerable<string> roots, CancellationToken ct)
    {
        var list = new List<string>();
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var f in Directory.EnumerateFiles(root, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System }))
            {
                ct.ThrowIfCancellationRequested();
                if (Exts.Contains(System.IO.Path.GetExtension(f)) && !PathFilters.IsDev(f)) list.Add(f);
            }
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<Photo> Hash(List<string> files, Action<int, int> progress, CancellationToken ct)
    {
        Dictionary<string, CacheEntry> cache;
        try { cache = JsonSerializer.Deserialize<Dictionary<string, CacheEntry>>(File.ReadAllText(CacheFile)) ?? new(); }
        catch { cache = new(); }
        var newCache = new ConcurrentDictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        var result = new ConcurrentBag<Photo>();
        int done = 0;

        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = ct }, f =>
        {
            try
            {
                var fi = new FileInfo(f);
                if (fi.Length < 8 * 1024) return; // simgeler, küçük görseller
                CacheEntry? e = cache.TryGetValue(f, out var c) && c.Size == fi.Length && c.Ticks == fi.LastWriteTimeUtc.Ticks ? c : null;
                if (e == null)
                {
                    var h = Compute(f);
                    if (h == null) return;
                    e = new CacheEntry(fi.Length, fi.LastWriteTimeUtc.Ticks, h.Value.hash, h.Value.w, h.Value.h);
                }
                newCache[f] = e;
                if (e.W < 64 || e.H < 64) return;
                result.Add(new Photo { Path = f, Size = fi.Length, Date = fi.LastWriteTime, Width = e.W, Height = e.H, Hash = e.Hash });
            }
            catch { }
            finally
            {
                int d = Interlocked.Increment(ref done);
                if (d % 25 == 0) progress(d, files.Count);
            }
        });

        try
        {
            Directory.CreateDirectory(History.Dir);
            // Önceki taramalardaki diğer klasörlerin kayıtlarını da koru
            foreach (var (k, v) in cache) if (!newCache.ContainsKey(k) && File.Exists(k)) newCache[k] = v;
            File.WriteAllText(CacheFile, JsonSerializer.Serialize(newCache));
        }
        catch { }
        return result.ToList();
    }

    /// <summary>64 bitlik fark karması: 9×8 gri ölçekli küçük kopyada yan yana piksellerin karşılaştırması.</summary>
    private static (ulong hash, int w, int h)? Compute(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = dec.Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight;
        fs.Position = 0;
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.StreamSource = fs;
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bi.DecodePixelWidth = 72;   // JPEG'de ölçekli çözme çok hızlıdır
        bi.EndInit();
        bi.Freeze();
        var gray = new FormatConvertedBitmap(bi, PixelFormats.Gray8, null, 0);
        int gw = gray.PixelWidth, gh = gray.PixelHeight;
        var px = new byte[gw * gh];
        gray.CopyPixels(px, gw, 0);

        // 9×8 hücreye alan ortalaması
        var cells = new double[8, 9];
        for (int cy = 0; cy < 8; cy++)
            for (int cx = 0; cx < 9; cx++)
            {
                int x0 = cx * gw / 9, x1 = Math.Max(x0 + 1, (cx + 1) * gw / 9);
                int y0 = cy * gh / 8, y1 = Math.Max(y0 + 1, (cy + 1) * gh / 8);
                double sum = 0; int n = 0;
                for (int y = y0; y < y1 && y < gh; y++)
                    for (int x = x0; x < x1 && x < gw; x++) { sum += px[y * gw + x]; n++; }
                cells[cy, cx] = n == 0 ? 0 : sum / n;
            }
        ulong hash = 0; int bit = 0;
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++, bit++)
                if (cells[y, x] > cells[y, x + 1]) hash |= 1UL << bit;
        return (hash, w, h);
    }

    /// <summary>Karma farkı en fazla maxDistance olan fotoğrafları gruplar.</summary>
    public static List<PhotoGroup> Group(List<Photo> photos, int maxDistance)
    {
        // Tamamen düz renkli (karma 0 / tüm bitler 1) görselleri dışla: hepsi birbirine benzer görünür
        var list = photos.Where(p => p.Hash != 0 && p.Hash != ulong.MaxValue && BitOperations.PopCount(p.Hash) is > 4 and < 60).ToList();
        int n = list.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
        var hashes = list.Select(p => p.Hash).ToArray();
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                if (BitOperations.PopCount(hashes[i] ^ hashes[j]) <= maxDistance)
                {
                    // En-boy oranı çok farklıysa (kırpılmış başka fotoğraf) eşleştirme
                    double ra = (double)list[i].Width / list[i].Height, rb = (double)list[j].Width / list[j].Height;
                    if (Math.Abs(ra - rb) > 0.12 && Math.Abs(ra - 1 / rb) > 0.12) continue;
                    parent[Find(i)] = Find(j);
                }

        var groups = Enumerable.Range(0, n).GroupBy(Find).Where(g => g.Count() > 1)
            .Select(g => g.Select(i => list[i]).ToList()).ToList();
        var result = new List<PhotoGroup>();
        int gi = 0;
        foreach (var g in groups.OrderByDescending(g => g.Sum(p => p.Size) - g.Max(p => p.Size)))
        {
            var best = g.OrderByDescending(p => (long)p.Width * p.Height).ThenByDescending(p => p.Size).ThenBy(p => p.Date).First();
            foreach (var p in g) { p.IsBest = p == best; p.Selected = p != best; }
            result.Add(new PhotoGroup { Title = Trf("Grup {0}", ++gi), Photos = g.OrderByDescending(p => p.IsBest).ThenByDescending(p => (long)p.Width * p.Height).ToList() });
        }
        return result;
    }

    public static ImageSource? Thumbnail(string path)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(path);
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.DecodePixelHeight = 120;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }
}
