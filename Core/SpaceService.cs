using System.IO;

namespace PCAsistan.Core;

/// <summary>A drive's fill trend from the daily record and when it will be full at that pace.</summary>
public record SpaceTrend(List<(DateTime day, double usedGb)> Points, double GbPerDay, int Days, DateTime? FullOn);

/// <summary>A well-known folder or system file and how much space it takes.</summary>
public record SpaceSlice(string Name, string Path, long Size, string Page);

/// <summary>Where the space on a drive goes and how fast it fills.</summary>
public static class SpaceService
{
    public static SpaceTrend Trend(VolumeInfo v)
    {
        var pts = History.Load().Where(e => e.Date >= DateTime.Today.AddDays(-90) && e.Used.ContainsKey(v.Name))
            .Select(e => (e.Date, e.Used[v.Name] / 1073741824.0)).OrderBy(p => p.Date).ToList();
        if (pts.Count == 0 || pts[^1].Date < DateTime.Today) pts.Add((DateTime.Today, v.Used / 1073741824.0));
        // Pace from the last 30 days: the day-to-day changes, leaving out one-off jumps (moving or deleting a big folder,
        // installing a game) so a single action doesn't look like a trend
        var recent = pts.Where(p => p.Item1 >= DateTime.Today.AddDays(-30)).ToList();
        int days = recent.Count < 2 ? 0 : (int)(recent[^1].Item1 - recent[0].Item1).TotalDays;
        double jump = Math.Max(5, v.Total / 1073741824.0 * 0.02);
        double steady = 0;
        for (int i = 1; i < recent.Count; i++)
        {
            double d = recent[i].Item2 - recent[i - 1].Item2;
            if (Math.Abs(d) <= jump * Math.Max(1, (recent[i].Item1 - recent[i - 1].Item1).TotalDays)) steady += d;
        }
        double slope = days >= 3 ? steady / days : 0;
        DateTime? full = null;
        double freeGb = v.Free / 1073741824.0;
        if (slope > 0.05 && days >= 7)
        {
            double d = freeGb / slope;
            if (d < 3650) full = DateTime.Today.AddDays(d);
        }
        return new SpaceTrend(pts, slope, days, full);
    }

    private static string K(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    /// <summary>Sizes of the usual big places on the system drive (each measured in parallel).</summary>
    public static List<SpaceSlice> Breakdown(CancellationToken ct = default)
    {
        var sys = System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var home = K(Environment.SpecialFolder.UserProfile);
        var downloads = System.IO.Path.Combine(home, "Downloads");
        var items = new List<(string name, string path, string page)>
        {
            (Tr("Windows"), K(Environment.SpecialFolder.Windows), ""),
            (Tr("Programlar"), K(Environment.SpecialFolder.ProgramFiles), "apps"),
            (Tr("Programlar (32 bit)"), K(Environment.SpecialFolder.ProgramFilesX86), "apps"),
            (Tr("Program verileri (ProgramData)"), K(Environment.SpecialFolder.CommonApplicationData), "storage"),
            (Tr("İndirilenler"), downloads, "downloads"),
            (Tr("Masaüstü"), K(Environment.SpecialFolder.DesktopDirectory), "storage"),
            (Tr("Belgeler"), K(Environment.SpecialFolder.MyDocuments), "storage"),
            (Tr("Resimler"), K(Environment.SpecialFolder.MyPictures), "photos"),
            (Tr("Videolar"), K(Environment.SpecialFolder.MyVideos), "storage"),
            (Tr("Uygulama verileri (AppData)"), System.IO.Path.Combine(home, "AppData"), "storage"),
        };
        var res = new List<SpaceSlice>();
        Parallel.ForEach(items.Where(i => i.path.Length > 0 && Directory.Exists(i.path) && i.path.StartsWith(sys, StringComparison.OrdinalIgnoreCase))
                              .GroupBy(i => i.path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            i =>
            {
                long s = Shell.FolderSize(i.path, ct);
                lock (res) res.Add(new SpaceSlice(i.name, i.path, s, i.page));
            });
        foreach (var (file, name) in new[] { ("hiberfil.sys", Tr("Hazırda bekletme dosyası")), ("pagefile.sys", Tr("Sanal bellek dosyası")), ("swapfile.sys", Tr("Takas dosyası")) })
            try
            {
                var f = new DirectoryInfo(sys).EnumerateFiles(file, new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }).FirstOrDefault();
                if (f != null && f.Length > 0) res.Add(new SpaceSlice(name, f.FullName, f.Length, ""));
            }
            catch { }
        var (rb, _) = RecycleBin.Query();
        if (rb > 0) res.Add(new SpaceSlice(Tr("Geri Dönüşüm Kutusu"), "", rb, "clean"));
        return res.OrderByDescending(s => s.Size).ToList();
    }

    /// <summary>Cleanup categories that are safe to clear without asking about each one.</summary>
    public static List<CleanItem> SafeCleanup()
    {
        var items = CleanupService.Analyze();
        return items.Where(i => i.Safe && i.Available && i.Size > 0 && !i.IsRecycleBin).OrderByDescending(i => i.Size).ToList();
    }

    public static long Clean(List<CleanItem> items)
    {
        long freed = 0;
        foreach (var i in items) freed += CleanupService.Clean(i);
        ActionLog.Add(ActionKind.Cleanup, Trf("Temizlik: {0} boşaltıldı", Fmt.Bytes(freed)), string.Join(", ", items.Select(i => i.Name)));
        try { History.Record(SystemInfo.Volumes()); } catch { }
        return freed;
    }
}
