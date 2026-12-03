using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace PCAsistan.Core;

public class BackupVersion
{
    public string RelPath { get; init; } = "";
    public string Original { get; init; } = "";
    public string BackupPath { get; init; } = "";
    public bool IsCurrent { get; init; }
    public DateTime? Stamp { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public bool DeletedFromSource { get; init; }
    public string Name => Path.GetFileName(RelPath);
    public string VersionText => IsCurrent ? Tr("Son yedek") : Trf("Eski sürüm ({0:dd.MM.yyyy HH:mm} öncesi)", Stamp);
    public string SizeText => Fmt.Bytes(Size);
    public string ModifiedText => Modified.ToString("dd.MM.yyyy HH:mm");
    public string StateText => DeletedFromSource ? Tr("Bilgisayardan silinmiş") : "";
    public DateTime SortTime => Stamp ?? Modified;
}

public record BackupResult(int Copied, int Updated, int Removed, int Errors, long Bytes, TimeSpan Took, string? Error);

/// <summary>
/// Seçilen klasörlerin artımlı yedeği. Hedefte "Güncel" klasörü kaynağın birebir kopyasıdır;
/// değişen ya da silinen dosyaların eski hâlleri "Önceki\tarih" altına taşınır ve belirlenen gün sayısı kadar saklanır.
/// </summary>
public static class BackupService
{
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", ".gradle", ".vs", "__pycache__", ".venv", "venv", "target", ".next", ".nuxt", ".cache", ".dart_tool", "Pods", "DerivedData"
    };
    public const long MaxFileSize = 4L << 30;
    public static bool Running { get; private set; }

    private class Manifest { public Dictionary<string, string> Sources { get; set; } = new(); }

    public static List<string> DefaultSources() => new()
    {
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
    };

    public static string DefaultTarget()
    {
        var sys = Path.GetPathRoot(Environment.SystemDirectory)!;
        var d = DriveInfo.GetDrives().Where(x => x.IsReady && x.DriveType == DriveType.Fixed && !x.Name.Equals(sys, StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(x => x.AvailableFreeSpace).FirstOrDefault();
        return d == null ? "" : Path.Combine(d.RootDirectory.FullName, "PC Asistan", Tr("Yedek"));
    }

    public static string Target => string.IsNullOrWhiteSpace(AppSettings.Current.BackupTarget) ? DefaultTarget() : AppSettings.Current.BackupTarget;
    public static List<string> Sources => AppSettings.Current.BackupSources.Count > 0 ? AppSettings.Current.BackupSources : DefaultSources();
    private static string CurrentDir(string target) => Path.Combine(target, Tr("Güncel"));
    private static string OldDir(string target) => Path.Combine(target, Tr("Önceki"));

    private static Manifest LoadManifest(string target)
    {
        try { return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(target, "yedek.json"))) ?? new(); }
        catch { return new(); }
    }
    private static void SaveManifest(string target, Manifest m) =>
        File.WriteAllText(Path.Combine(target, "yedek.json"), JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Kaynak yolu için hedefteki klasör adı (ör. "Documents", aynı ad varsa "Documents (2)").</summary>
    private static string KeyFor(Manifest m, string source)
    {
        var existing = m.Sources.FirstOrDefault(kv => kv.Value.Equals(source, StringComparison.OrdinalIgnoreCase)).Key;
        if (existing != null) return existing;
        var baseName = Path.GetFileName(source.TrimEnd('\\'));
        if (string.IsNullOrEmpty(baseName)) baseName = source[..1] + Tr(" sürücüsü");
        var key = baseName; int n = 2;
        while (m.Sources.ContainsKey(key)) key = $"{baseName} ({n++})";
        m.Sources[key] = source;
        return key;
    }

    public static BackupResult Run(Action<string>? progress, CancellationToken ct)
    {
        if (Running) return new(0, 0, 0, 0, 0, TimeSpan.Zero, Tr("Yedekleme zaten çalışıyor."));
        Running = true;
        var sw = Stopwatch.StartNew();
        int copied = 0, updated = 0, removed = 0, errors = 0; long bytes = 0;
        try
        {
            var target = Target;
            if (target == "") return new(0, 0, 0, 0, 0, sw.Elapsed, Tr("Yedek için ikinci bir sürücü bulunamadı. Hedef klasörü elle seç."));
            var root = Path.GetPathRoot(target);
            if (root == null || !Directory.Exists(root)) return new(0, 0, 0, 0, 0, sw.Elapsed, Trf("Hedef sürücü ({0}) takılı değil.", root));
            Directory.CreateDirectory(target);
            var m = LoadManifest(target);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HHmm");
            var cur = CurrentDir(target); var old = Path.Combine(OldDir(target), stamp);

            foreach (var src in Sources.Where(Directory.Exists))
            {
                ct.ThrowIfCancellationRequested();
                // Yedek hedefi kaynağın içindeyse kendi kendini kopyalamasın
                var key = KeyFor(m, src);
                var dstRoot = Path.Combine(cur, key);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                progress?.Invoke(Trf("{0} yedekleniyor…", src));
                foreach (var f in Walk(src, target))
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = Path.GetRelativePath(src, f.FullName);
                    seen.Add(rel);
                    var dst = Path.Combine(dstRoot, rel);
                    try
                    {
                        var di = new FileInfo(dst);
                        if (di.Exists && di.Length == f.Length && Math.Abs((di.LastWriteTimeUtc - f.LastWriteTimeUtc).TotalSeconds) < 2) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        if (di.Exists)
                        {
                            var o = Path.Combine(old, key, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(o)!);
                            File.Move(dst, o, true);
                            updated++;
                        }
                        else copied++;
                        File.Copy(f.FullName, dst, true);
                        bytes += f.Length;
                        if ((copied + updated) % 50 == 0) progress?.Invoke(Trf("{0:N0} dosya kopyalandı ({1})…", copied + updated, Fmt.Bytes(bytes)));
                    }
                    catch (IOException) { errors++; }
                    catch (UnauthorizedAccessException) { errors++; }
                }
                // Kaynakta silinenleri "Önceki"ye taşı
                if (Directory.Exists(dstRoot))
                {
                    foreach (var d in Directory.EnumerateFiles(dstRoot, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList())
                    {
                        var rel = Path.GetRelativePath(dstRoot, d);
                        if (seen.Contains(rel)) continue;
                        // Atlanan (çok büyük / klasör dışı bırakılan) dosyalar kaynakta hâlâ varsa dokunma
                        if (File.Exists(Path.Combine(src, rel))) continue;
                        try
                        {
                            var o = Path.Combine(old, key, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(o)!);
                            File.Move(d, o, true);
                            removed++;
                        }
                        catch { errors++; }
                    }
                    RemoveEmptyDirs(dstRoot);
                }
            }
            SaveManifest(target, m);
            Prune(target);
            var s = AppSettings.Current;
            s.LastBackup = DateTime.Now;
            s.LastBackupSummary = Trf("{0:N0} yeni, {1:N0} değişen, {2:N0} silinen dosya", copied, updated, removed) + (errors > 0 ? Trf(", {0} dosya kullanımda olduğu için atlandı", errors) : "");
            s.Save();
            return new(copied, updated, removed, errors, bytes, sw.Elapsed, null);
        }
        catch (OperationCanceledException) { return new(copied, updated, removed, errors, bytes, sw.Elapsed, Tr("Durduruldu.")); }
        catch (Exception ex) { return new(copied, updated, removed, errors, bytes, sw.Elapsed, ex.Message); }
        finally { Running = false; }
    }

    private static IEnumerable<FileInfo> Walk(string src, string target)
    {
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(src));
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d.FullName.StartsWith(target, StringComparison.OrdinalIgnoreCase)) continue;
            IEnumerable<FileSystemInfo> items;
            try { items = d.EnumerateFileSystemInfos().ToList(); } catch { continue; }
            foreach (var i in items)
            {
                // Bağlantılar ve bulutta duran (indirilmemiş) dosyalar atlanır: okumak indirmeyi tetikler
                if (i.Attributes.HasFlag(FileAttributes.ReparsePoint) || ((int)i.Attributes & 0x400000) != 0 || ((int)i.Attributes & 0x40000) != 0 || i.Attributes.HasFlag(FileAttributes.Offline)) continue;
                if (i is DirectoryInfo sub) { if (!SkipDirs.Contains(sub.Name)) stack.Push(sub); }
                else if (i is FileInfo f && f.Length <= MaxFileSize && !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && !f.Name.StartsWith("~$")) yield return f;
            }
        }
    }

    private static void RemoveEmptyDirs(string dir)
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir)) RemoveEmptyDirs(d);
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch { }
    }

    /// <summary>Saklama süresi geçmiş eski sürümleri siler.</summary>
    private static void Prune(string target)
    {
        var od = OldDir(target);
        if (!Directory.Exists(od)) return;
        var cutoff = DateTime.Now.AddDays(-Math.Max(1, AppSettings.Current.BackupKeepDays));
        foreach (var d in Directory.EnumerateDirectories(od))
            if (ParseStamp(Path.GetFileName(d)) is DateTime t && t < cutoff) Shell.DeleteFolder(d);
    }

    private static DateTime? ParseStamp(string s) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd HHmm", null, System.Globalization.DateTimeStyles.None, out var t) ? t : null;

    public static (long current, long old, int versions) Stats()
    {
        var t = Target;
        if (t == "" || !Directory.Exists(t)) return (0, 0, 0);
        long c = Directory.Exists(CurrentDir(t)) ? Shell.FolderSize(CurrentDir(t)) : 0;
        long o = Directory.Exists(OldDir(t)) ? Shell.FolderSize(OldDir(t)) : 0;
        int v = Directory.Exists(OldDir(t)) ? Directory.GetDirectories(OldDir(t)).Length : 0;
        return (c, o, v);
    }

    /// <summary>Yedekte adı aramaya uyan dosyaların tüm sürümleri.</summary>
    public static List<BackupVersion> Search(string query, bool deletedOnly, CancellationToken ct, int limit = 500)
    {
        var res = new List<BackupVersion>();
        var t = Target;
        if (t == "" || !Directory.Exists(t)) return res;
        var m = LoadManifest(t);
        query = query.Trim();
        bool Match(string rel) => query == "" || rel.Contains(query, StringComparison.OrdinalIgnoreCase);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };

        void Scan(string root, DateTime? stamp)
        {
            foreach (var kv in m.Sources)
            {
                var dir = Path.Combine(root, kv.Key);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = Path.GetRelativePath(dir, f.FullName);
                    if (!Match(rel)) continue;
                    var orig = Path.Combine(kv.Value, rel);
                    bool deleted = !File.Exists(orig);
                    if (deletedOnly && !deleted) continue;
                    res.Add(new BackupVersion
                    {
                        RelPath = Path.Combine(kv.Key, rel), Original = orig, BackupPath = f.FullName, IsCurrent = stamp == null,
                        Stamp = stamp, Size = f.Length, Modified = f.LastWriteTime, DeletedFromSource = deleted
                    });
                    if (res.Count >= limit * 3) return;
                }
            }
        }
        Scan(CurrentDir(t), null);
        if (Directory.Exists(OldDir(t)))
            foreach (var d in Directory.EnumerateDirectories(OldDir(t)).OrderByDescending(x => x))
            {
                if (res.Count >= limit * 3) break;
                Scan(d, ParseStamp(Path.GetFileName(d)));
            }
        return res.OrderBy(v => v.RelPath, StringComparer.OrdinalIgnoreCase).ThenByDescending(v => v.IsCurrent).ThenByDescending(v => v.SortTime).Take(limit).ToList();
    }

    /// <summary>Sürümü asıl yerine geri koyar. Oradaki dosya Geri Dönüşüm Kutusu'na gider.</summary>
    public static string? Restore(BackupVersion v)
    {
        try
        {
            if (!File.Exists(v.BackupPath)) return Tr("Yedekteki dosya bulunamadı.");
            Directory.CreateDirectory(Path.GetDirectoryName(v.Original)!);
            if (File.Exists(v.Original))
            {
                if (!RecycleBin.Send(new[] { v.Original })) return Tr("Mevcut dosya kenara alınamadı (açık olabilir).");
            }
            File.Copy(v.BackupPath, v.Original, false);
            ActionLog.Add(ActionKind.Other, Trf("Yedekten geri yüklendi: {0}", Path.GetFileName(v.Original)), $"{v.VersionText} → {v.Original}");
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
