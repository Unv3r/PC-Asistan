using System.IO;
using System.Security.Cryptography;

namespace PCAsistan.Core;

public class DupFile : Observable
{
    public FileEntry File { get; init; } = new();
    public string GroupKey { get; init; } = "";
    public string Path => File.Path;
    public string Name => File.Name;
    public string Folder => File.Folder;
    public string SizeText => File.SizeText;
    public string Modified => File.LastWrite.ToString("dd.MM.yyyy HH:mm");
    private bool _sel; public bool Selected { get => _sel; set => Set(ref _sel, value); }
}

public class DuplicateFinder
{
    public volatile string Status = "";
    private long _bytesDone, _bytesTotal;

    /// <summary>
    /// Aynı içeriğe sahip dosya gruplarını bulur: önce boyut, sonra baş+son 64 KB özeti, en son tam SHA-256.
    /// Bilgisayarı kasmaması için düşük öncelikli tek bir iş parçacığında çalışır.
    /// </summary>
    public List<List<FileEntry>> Find(IEnumerable<FileEntry> files, CancellationToken ct)
    {
        var oldPriority = Thread.CurrentThread.Priority;
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try { return FindCore(files, ct); }
        finally { Thread.CurrentThread.Priority = oldPriority; }
    }

    private List<List<FileEntry>> FindCore(IEnumerable<FileEntry> files, CancellationToken ct)
    {
        // Aynı yolu iki kez saymamak için (ör. aynı klasör iki kez taranmışsa)
        var bySize = files.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                          .GroupBy(f => f.Size)
                          .Select(g => g.ToList())
                          .Where(g => g.Count > 1)
                          .ToList();

        // 1) Kısmi özet: dosya başına en fazla 128 KB okunur. Bu adım küçük rastgele okumalardan
        //    oluştuğu için SSD'de birkaç paralel okuma çok daha hızlıdır (işlemciyi yormaz).
        var candidates = new List<List<FileEntry>>();
        const int partialSize = 128 * 1024;
        int done = 0;
        Parallel.ForEach(bySize,
            new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 },
            () => new byte[partialSize],
            (sizeGroup, _, buf) =>
            {
                var hashed = new Dictionary<string, List<FileEntry>>();
                foreach (var f in sizeGroup)
                {
                    var h = PartialHash(f.Path, buf);
                    if (h == null) continue;
                    if (!hashed.TryGetValue(h, out var l)) hashed[h] = l = new List<FileEntry>();
                    l.Add(f);
                }
                var dupes = hashed.Values.Where(l => l.Count > 1).ToList();
                if (dupes.Count > 0) lock (candidates) candidates.AddRange(dupes);
                int d = Interlocked.Increment(ref done);
                if (d % 25 == 0) Status = Trf("Ön eleme: {0:N0} / {1:N0} boyut grubu…", d, bySize.Count);
                return buf;
            },
            _ => { });
        var buf = new byte[partialSize];

        // 2) Tam özet: yalnızca hâlâ aynı görünen adaylar için
        _bytesTotal = candidates.Sum(g => g[0].Size * g.Count);
        _bytesDone = 0;
        var result = new List<List<FileEntry>>();
        var big = new byte[1024 * 1024];
        foreach (var group in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (group[0].Size <= buf.Length) { result.Add(group); _bytesDone += group[0].Size * group.Count; continue; }
            var hashed = new Dictionary<string, List<FileEntry>>();
            foreach (var f in group)
            {
                var h = FullHash(f, big, ct);
                if (h == null) continue;
                if (!hashed.TryGetValue(h, out var l)) hashed[h] = l = new List<FileEntry>();
                l.Add(f);
            }
            result.AddRange(hashed.Values.Where(l => l.Count > 1));
        }
        Status = "";
        return result.OrderByDescending(g => g[0].Size * (g.Count - 1)).ToList();
    }

    private static string? PartialHash(string path, byte[] buf)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
            int half = buf.Length / 2;
            int n = Fill(fs, buf, 0, half);
            if (fs.Length > buf.Length)
            {
                fs.Seek(-half, SeekOrigin.End);
                n += Fill(fs, buf, half, half);
            }
            else n += Fill(fs, buf, n, buf.Length - n);
            return Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, n)));
        }
        catch { return null; }
    }

    private string? FullHash(FileEntry f, byte[] buf, CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int n;
            long sinceStatus = 0;
            while ((n = fs.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.AppendData(buf, 0, n);
                _bytesDone += n; sinceStatus += n;
                if (sinceStatus >= 32L << 20)
                {
                    sinceStatus = 0;
                    Status = Trf("Karşılaştırılıyor: %{0}  ·  {1}", (_bytesTotal == 0 ? 100 : _bytesDone * 100 / _bytesTotal), f.Name);
                }
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static int Fill(Stream s, byte[] buf, int offset, int count)
    {
        int total = 0, n;
        while (total < count && (n = s.Read(buf, offset + total, count - total)) > 0) total += n;
        return total;
    }
}
