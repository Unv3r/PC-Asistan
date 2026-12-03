using System.IO;
using System.Text.Json;

namespace PCAsistan.Core;

public class FolderSnapshot
{
    public string Root { get; set; } = "";
    public DateTime Time { get; set; }
    public long Total { get; set; }
    /// <summary>Klasör yolu → boyut (100 MB üzeri, en fazla 5 seviye derinlik)</summary>
    public Dictionary<string, long> Sizes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string Label => $"{Time:dd.MM.yyyy HH:mm} · {Fmt.Bytes(Total)}";
}

public class FolderDelta
{
    public string Path { get; init; } = "";
    public long Before { get; init; }
    public long After { get; init; }
    public long Delta => After - Before;
    public int Depth { get; init; }
    public string BeforeText => Before == 0 ? Tr("yok") : Fmt.Bytes(Before);
    public string AfterText => After == 0 ? Tr("silinmiş") : Fmt.Bytes(After);
    public string DeltaText => (Delta >= 0 ? "+" : "−") + Fmt.Bytes(Math.Abs(Delta));
    public string DeltaColor => Delta >= 0 ? "#FF8A4C" : "#3DD68C";
}

/// <summary>Her taramada klasör boyutlarının özetini saklar; iki tarama arasında hangi klasörün büyüdüğünü bulur.</summary>
public static class SnapshotService
{
    private static readonly string Dir = Path.Combine(History.Dir, "snapshots");
    private const long MinSize = 100L << 20;
    private const int MaxDepth = 5;

    private static string RootKey(string root) => string.Concat(root.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');

    public static void Save(ScanResult r)
    {
        try
        {
            var snap = new FolderSnapshot { Root = r.Root, Time = r.ScannedAt, Total = r.TotalSize };
            void Walk(DirNode n, int depth)
            {
                if (n.Size < MinSize) return;
                snap.Sizes[n.FullPath] = n.Size;
                if (depth >= MaxDepth) return;
                foreach (var c in n.Children) Walk(c, depth + 1);
            }
            Walk(r.Tree, 0);
            var dir = Path.Combine(Dir, RootKey(r.Root));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{snap.Time:yyyyMMdd-HHmmss}.json"), JsonSerializer.Serialize(snap));
            // En fazla 40 kayıt tut
            foreach (var old in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f).Skip(40)) File.Delete(old);
        }
        catch { }
    }

    public static List<string> Roots()
    {
        try
        {
            return Directory.Exists(Dir)
                ? Directory.GetDirectories(Dir).Select(d => List(d).FirstOrDefault()?.Root).Where(r => r != null).Cast<string>().ToList()
                : new();
        }
        catch { return new(); }
    }

    private static List<FolderSnapshot> List(string dir)
    {
        var list = new List<FolderSnapshot>();
        foreach (var f in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f))
        {
            try { if (JsonSerializer.Deserialize<FolderSnapshot>(File.ReadAllText(f)) is { } s) list.Add(s); } catch { }
        }
        return list;
    }

    public static List<FolderSnapshot> ForRoot(string root)
    {
        var dir = Path.Combine(Dir, RootKey(root));
        return Directory.Exists(dir) ? List(dir) : new();
    }

    public static DateTime? LastScan(string root) => ForRoot(root).FirstOrDefault()?.Time;

    /// <summary>İki kayıt arasındaki farklar. leavesOnly: değişimi büyük ölçüde bir alt klasörden gelen üst klasörleri gizler.</summary>
    public static List<FolderDelta> Compare(FolderSnapshot before, FolderSnapshot after, bool leavesOnly)
    {
        var keys = before.Sizes.Keys.Union(after.Sizes.Keys, StringComparer.OrdinalIgnoreCase);
        int rootDepth = before.Root.TrimEnd('\\').Count(c => c == '\\');
        var all = keys.Select(k => new FolderDelta
        {
            Path = k,
            Before = before.Sizes.GetValueOrDefault(k),
            After = after.Sizes.GetValueOrDefault(k),
            Depth = k.TrimEnd('\\').Count(c => c == '\\') - rootDepth
        })
        // Eşiğin altında kalan klasörler kayda girmez; o yüzden "yok" görünen ama aslında küçük olanları ayıkla
        .Where(d => Math.Abs(d.Delta) >= 50L << 20).ToList();

        if (leavesOnly)
        {
            var set = all.ToDictionary(d => d.Path, StringComparer.OrdinalIgnoreCase);
            all = all.Where(d =>
            {
                var children = all.Where(c => c.Depth == d.Depth + 1 && c.Path.StartsWith(d.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                                              && Math.Sign(c.Delta) == Math.Sign(d.Delta));
                return !children.Any(c => Math.Abs(c.Delta) >= Math.Abs(d.Delta) * 0.7);
            }).ToList();
        }
        return all.OrderByDescending(d => Math.Abs(d.Delta)).ToList();
    }
}
