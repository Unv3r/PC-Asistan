using System.Diagnostics;
using System.IO;

namespace PCAsistan.Core;

public class FileEntry
{
    public string Path { get; init; } = "";
    public long Size { get; init; }
    public DateTime LastWrite { get; init; }
    public DateTime LastAccess { get; init; }
    public DateTime Created { get; init; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string Ext => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public string Category => FileCategories.Of(Ext);
    public string SizeText => Fmt.Bytes(Size);
    /// <summary>Dosyaya en son ne zaman dokunulduğu (açma veya değiştirme).</summary>
    public DateTime LastUsed => LastAccess > LastWrite ? LastAccess : LastWrite;
    public string LastUsedText => Fmt.Ago(LastUsed);
    public string LastWriteText => LastWrite.ToString("dd.MM.yyyy");
}

public class DirNode
{
    public string Name { get; init; } = "";
    public string FullPath { get; init; } = "";
    public DirNode? Parent { get; init; }
    public long Size { get; set; }
    public long FileCount { get; set; }
    public long OwnFilesSize { get; set; }
    public List<DirNode> Children { get; } = new();
}

public class CatStat
{
    public string Name { get; init; } = "";
    public long Size { get; set; }
    public long Count { get; set; }
    public double Percent { get; set; }
    public string Color => FileCategories.Color(Name);
    public string SizeText => Fmt.Bytes(Size);
    public string CountText => Trf("{0:N0} dosya", Count);
}

public class ScanResult
{
    public string Root { get; init; } = "";
    public DirNode Tree { get; set; } = new();
    public long TotalSize { get; set; }
    public long FileCount { get; set; }
    public long FolderCount { get; set; }
    public long Inaccessible { get; set; }
    public TimeSpan Duration { get; set; }
    public DateTime ScannedAt { get; set; } = DateTime.Now;
    public List<CatStat> Categories { get; set; } = new();
    public List<CatStat> Extensions { get; set; } = new();
    /// <summary>1 MB ve üzeri tüm dosyalar (büyük/eski/kopya analizleri için).</summary>
    public List<FileEntry> BigFiles { get; set; } = new();
}

public static class ScanStore
{
    public static ScanResult? Last { get; private set; }
    public static event Action? Changed;
    public static void Set(ScanResult r) { Last = r; Changed?.Invoke(); Task.Run(() => SnapshotService.Save(r)); }
}

public class DiskScanner
{
    public const long BigFileThreshold = 1L << 20; // 1 MB

    public long FilesSeen;
    public long BytesSeen;
    public volatile string Current = "";

    private static readonly EnumerationOptions Opts = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint, // bağlantı/junction döngülerini atla
        ReturnSpecialDirectories = false
    };

    private class Local
    {
        public readonly Dictionary<string, CatStat> Cats = new();
        public readonly Dictionary<string, CatStat> Exts = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<FileEntry> Big = new();
        public long Folders, Denied;
    }

    public ScanResult Scan(string root, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var rootNode = new DirNode { Name = root, FullPath = root };
        var main = new Local();

        // Kök klasördeki dosyalar ve alt klasörler
        var subDirs = new List<DirectoryInfo>();
        try
        {
            foreach (var fsi in new DirectoryInfo(root).EnumerateFileSystemInfos("*", Opts))
            {
                if (fsi is DirectoryInfo di) subDirs.Add(di);
                else if (fsi is FileInfo fi) AddFile(fi, rootNode, main);
            }
        }
        catch { main.Denied++; }

        // Üst seviye klasörleri paralel tara
        var locals = new Local[subDirs.Count];
        var nodes = new DirNode[subDirs.Count];
        Parallel.For(0, subDirs.Count, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, i =>
        {
            var l = new Local();
            var n = new DirNode { Name = subDirs[i].Name, FullPath = subDirs[i].FullName, Parent = rootNode };
            Walk(subDirs[i], n, l, ct);
            locals[i] = l; nodes[i] = n;
        });

        foreach (var n in nodes) { rootNode.Children.Add(n); rootNode.Size += n.Size; rootNode.FileCount += n.FileCount; }
        foreach (var l in locals) Merge(main, l);
        rootNode.Children.Sort((a, b) => b.Size.CompareTo(a.Size));

        long total = rootNode.Size;
        var cats = main.Cats.Values.OrderByDescending(c => c.Size).ToList();
        foreach (var c in cats) c.Percent = total == 0 ? 0 : c.Size * 100.0 / total;
        var exts = main.Exts.Values.OrderByDescending(c => c.Size).Take(60).ToList();
        foreach (var c in exts) c.Percent = total == 0 ? 0 : c.Size * 100.0 / total;

        return new ScanResult
        {
            Root = root,
            Tree = rootNode,
            TotalSize = total,
            FileCount = rootNode.FileCount,
            FolderCount = main.Folders,
            Inaccessible = main.Denied,
            Duration = sw.Elapsed,
            Categories = cats,
            Extensions = exts,
            BigFiles = main.Big.OrderByDescending(f => f.Size).ToList()
        };
    }

    private void Walk(DirectoryInfo dir, DirNode node, Local l, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        l.Folders++;
        Current = dir.FullName;
        IEnumerable<FileSystemInfo> entries;
        try { entries = dir.EnumerateFileSystemInfos("*", Opts); }
        catch { l.Denied++; return; }

        try
        {
            foreach (var fsi in entries)
            {
                if (fsi is FileInfo fi) AddFile(fi, node, l);
                else if (fsi is DirectoryInfo di)
                {
                    var child = new DirNode { Name = di.Name, FullPath = di.FullName, Parent = node };
                    Walk(di, child, l, ct);
                    node.Children.Add(child);
                    node.Size += child.Size;
                    node.FileCount += child.FileCount;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { l.Denied++; }

        node.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
        // Bellek tasarrufu: çok küçük alt klasörleri listede tutma
        if (node.Children.Count > 400) node.Children.RemoveRange(400, node.Children.Count - 400);
    }

    private void AddFile(FileInfo fi, DirNode node, Local l)
    {
        long size;
        try { size = fi.Length; } catch { return; }
        node.Size += size; node.OwnFilesSize += size; node.FileCount++;
        Interlocked.Increment(ref FilesSeen);
        Interlocked.Add(ref BytesSeen, size);

        string ext = fi.Extension.ToLowerInvariant();
        string cat = FileCategories.Of(ext);
        if (!l.Cats.TryGetValue(cat, out var cs)) l.Cats[cat] = cs = new CatStat { Name = cat };
        cs.Size += size; cs.Count++;
        string ek = ext == "" ? Tr("(uzantısız)") : ext;
        if (!l.Exts.TryGetValue(ek, out var es)) l.Exts[ek] = es = new CatStat { Name = ek };
        es.Size += size; es.Count++;

        if (size >= BigFileThreshold)
        {
            try
            {
                l.Big.Add(new FileEntry
                {
                    Path = fi.FullName, Size = size,
                    LastWrite = fi.LastWriteTime, LastAccess = fi.LastAccessTime, Created = fi.CreationTime
                });
            }
            catch { }
        }
    }

    private static void Merge(Local into, Local from)
    {
        into.Folders += from.Folders; into.Denied += from.Denied;
        into.Big.AddRange(from.Big);
        foreach (var (k, v) in from.Cats)
        {
            if (!into.Cats.TryGetValue(k, out var t)) into.Cats[k] = t = new CatStat { Name = k };
            t.Size += v.Size; t.Count += v.Count;
        }
        foreach (var (k, v) in from.Exts)
        {
            if (!into.Exts.TryGetValue(k, out var t)) into.Exts[k] = t = new CatStat { Name = k };
            t.Size += v.Size; t.Count += v.Count;
        }
    }
}
