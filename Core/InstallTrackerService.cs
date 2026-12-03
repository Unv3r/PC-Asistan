using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class TrackedFolder
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public int Files { get; set; }
    /// <summary>Klasörün kendisi kurulum sırasında oluşturuldu (kaldırılabilir).</summary>
    public bool Created { get; set; }
    public string SizeText => Fmt.Bytes(Size);
    public string KindText => Created ? Tr("Yeni klasör") : Tr("Mevcut klasöre eklendi");
    public bool Exists => Directory.Exists(Path);
}

public class InstallRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public List<string> Programs { get; set; } = new();
    public List<string> Services { get; set; } = new();
    public List<string> Tasks { get; set; } = new();
    public List<string> Startup { get; set; } = new();
    public List<string> PathAdded { get; set; } = new();
    public List<TrackedFolder> Folders { get; set; } = new();
    public long TotalSize { get; set; }
    public int TotalFiles { get; set; }
    public string StartText => Start.ToString("dd.MM.yyyy HH:mm");
    public string Summary => $"{Fmt.Bytes(TotalSize)} · {TotalFiles:N0} dosya" + (Services.Count + Tasks.Count + Startup.Count > 0 ? Trf(" · {0} arka plan öğesi", Services.Count + Tasks.Count + Startup.Count) : "");
}

public class Leftover
{
    public string Kind { get; init; } = "";
    public string Name { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool CanRemove { get; init; }
    public bool Selected { get; set; }
    public TrackedFolder? Folder { get; init; }
}

/// <summary>Bir programın kurulumunu izler: diske ne yazdı, hangi hizmet/görev/başlangıç öğesini ekledi.</summary>
public static class InstallTrackerService
{
    private static readonly string Dir = System.IO.Path.Combine(History.Dir, "installs");
    private class Snapshot
    {
        public HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Services = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Tasks = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Startup = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Path = new(StringComparer.OrdinalIgnoreCase);
    }
    private static Snapshot? _before;
    private static string _name = "";
    public static DateTime? Started { get; private set; }
    public static bool Tracking => Started != null;

    private static Snapshot Take()
    {
        var s = new Snapshot();
        try { foreach (var p in ProgramsService.Load()) s.Programs.Add(p.Name); } catch { }
        foreach (var (id, display) in ServiceList()) s.Services.Add($"{id}|{display}");
        try { foreach (var t in TasksService.Load()) s.Tasks.Add(t.Path); } catch { }
        try { foreach (var e in StartupService.Load()) s.Startup.Add($"{e.Name}|{e.Command}"); } catch { }
        foreach (var target in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
            foreach (var p in (Environment.GetEnvironmentVariable("PATH", target) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                s.Path.Add(p.Trim().TrimEnd('\\'));
        return s;
    }

    /// <summary>Kayıtlı Windows hizmetleri (sürücüler hariç).</summary>
    private static List<(string id, string display)> ServiceList()
    {
        var list = new List<(string, string)>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root == null) return list;
            foreach (var n in root.GetSubKeyNames())
            {
                try
                {
                    using var k = root.OpenSubKey(n);
                    if (k?.GetValue("Type") is not int type || (type & 0x30) == 0 || k.GetValue("ImagePath") == null) continue;
                    var d = k.GetValue("DisplayName") as string ?? n;
                    list.Add((n, d.StartsWith('@') ? n : d));
                }
                catch { }
            }
        }
        catch { }
        return list;
    }

    public static void Begin(string name)
    {
        DiskWatchService.Start();
        _name = string.IsNullOrWhiteSpace(name) ? Tr("Adsız kurulum") : name.Trim();
        _before = Take();
        Started = DateTime.Now;
    }

    public static void Cancel() { _before = null; Started = null; }

    public static InstallRecord Finish()
    {
        var start = Started ?? DateTime.Now;
        var before = _before ?? new Snapshot();
        var after = Take();
        var rec = new InstallRecord
        {
            Id = start.ToString("yyyyMMdd-HHmmss"), Name = _name, Start = start, End = DateTime.Now,
            Programs = after.Programs.Except(before.Programs).OrderBy(x => x).ToList(),
            Services = after.Services.Except(before.Services).Select(x => x.Split('|') is var p && p.Length > 1 ? $"{p[1]} ({p[0]})" : x).OrderBy(x => x).ToList(),
            Tasks = after.Tasks.Except(before.Tasks).OrderBy(x => x).ToList(),
            Startup = after.Startup.Except(before.Startup).Select(x => x.Split('|')[0]).OrderBy(x => x).ToList(),
            PathAdded = after.Path.Except(before.Path).ToList()
        };

        // Dosyalar: kurulum süresince yazılanlar, geçici klasörler hariç
        var temp = System.IO.Path.GetTempPath().TrimEnd('\\');
        var winTemp = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
        var noise = new[] { temp, winTemp, @"C:\$Recycle.Bin", @"C:\Windows\Prefetch", @"C:\Windows\SoftwareDistribution", @"C:\ProgramData\Microsoft\Windows Defender",
                            @"C:\Windows\System32\winevt", @"C:\Windows\ServiceProfiles", @"C:\System Volume Information" };
        var changes = DiskWatchService.Since(start)
            .Where(c => !noise.Any(n => c.path.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
            .Where(c => !IsBrowserNoise(c.path))
            .ToList();
        var created = new HashSet<string>(changes.Where(c => c.created).Select(c => c.path), StringComparer.OrdinalIgnoreCase);

        // Kurulumda oluşturulan en üst klasörler
        var createdDirs = created.Where(Directory.Exists).ToList();
        var roots = createdDirs.Where(d => !created.Contains(System.IO.Path.GetDirectoryName(d) ?? "")).ToList();
        var folders = new Dictionary<string, TrackedFolder>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in roots) folders[r] = new TrackedFolder { Path = r, Created = true };

        foreach (var (path, _) in changes)
        {
            FileInfo fi;
            try { fi = new FileInfo(path); if (!fi.Exists) continue; } catch { continue; }
            var owner = roots.FirstOrDefault(r => path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
            var key = owner ?? (System.IO.Path.GetDirectoryName(path) ?? path);
            if (!folders.TryGetValue(key, out var f)) folders[key] = f = new TrackedFolder { Path = key, Created = false };
            f.Size += fi.Length; f.Files++;
        }
        rec.Folders = folders.Values.Where(f => f.Files > 0 || f.Created).OrderByDescending(f => f.Size).Take(200).ToList();
        rec.TotalSize = rec.Folders.Sum(f => f.Size);
        rec.TotalFiles = rec.Folders.Sum(f => f.Files);

        Directory.CreateDirectory(Dir);
        File.WriteAllText(System.IO.Path.Combine(Dir, rec.Id + ".json"), JsonSerializer.Serialize(rec, new JsonSerializerOptions { WriteIndented = true }));
        _before = null; Started = null;
        return rec;
    }

    private static bool IsBrowserNoise(string p) =>
        p.Contains(@"\Google\Chrome\User Data\", StringComparison.OrdinalIgnoreCase) || p.Contains(@"\Microsoft\Edge\User Data\", StringComparison.OrdinalIgnoreCase)
        || p.Contains(@"\Mozilla\Firefox\Profiles\", StringComparison.OrdinalIgnoreCase) || p.Contains(@"\BraveSoftware\", StringComparison.OrdinalIgnoreCase)
        || p.Contains(@"\Opera Software\", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
        || p.Contains(@"\PCAsistan\", StringComparison.OrdinalIgnoreCase) || p.Contains(@"\Claude\", StringComparison.OrdinalIgnoreCase);

    public static List<InstallRecord> All()
    {
        var list = new List<InstallRecord>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var f in Directory.GetFiles(Dir, "*.json"))
            try { if (JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(f)) is { } r) list.Add(r); } catch { }
        return list.OrderByDescending(r => r.Start).ToList();
    }

    public static void Delete(InstallRecord r) { try { File.Delete(System.IO.Path.Combine(Dir, r.Id + ".json")); } catch { } }

    /// <summary>Kurulumun bıraktıklarından hâlâ duranlar. Program kaldırıldıysa bunlar artık "artık"tır.</summary>
    public static (bool uninstalled, List<Leftover> items) Leftovers(InstallRecord r)
    {
        var installed = new HashSet<string>(ProgramsService.Load().Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        bool uninstalled = r.Programs.Count > 0 && r.Programs.All(p => !installed.Contains(p));
        var items = new List<Leftover>();
        foreach (var f in r.Folders.Where(f => f.Created && f.Exists))
        {
            long now = Shell.FolderSize(f.Path);
            items.Add(new Leftover { Kind = Tr("Klasör"), Name = f.Path, Detail = Fmt.Bytes(now), CanRemove = true, Selected = uninstalled, Folder = f });
        }
        var services = ServiceList().Select(x => x.id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var s in r.Services)
        {
            var id = s.Contains('(') ? s[(s.LastIndexOf('(') + 1)..].TrimEnd(')') : s;
            if (services.Contains(id))
                items.Add(new Leftover { Kind = Tr("Hizmet"), Name = s, Detail = Tr("Hizmetler sayfasından devre dışı bırakılabilir") });
        }
        var tasks = TasksService.Load().Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in r.Tasks.Where(tasks.Contains))
            items.Add(new Leftover { Kind = Tr("Zamanlanmış görev"), Name = t, Detail = Tr("Hizmetler ve Görevler sayfasından kapatılabilir") });
        var startup = StartupService.Load().Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var s in r.Startup.Where(startup.Contains))
            items.Add(new Leftover { Kind = Tr("Başlangıç"), Name = s, Detail = Tr("Başlangıç sayfasından kapatılabilir") });
        return (uninstalled, items);
    }

    public static int RemoveFolders(IEnumerable<Leftover> items, string recordName)
    {
        var paths = items.Where(i => i.CanRemove && i.Folder != null && Directory.Exists(i.Folder.Path)).Select(i => i.Folder!.Path).ToList();
        if (paths.Count == 0) return 0;
        long bytes = paths.Sum(p => Shell.FolderSize(p));
        if (!RecycleBin.Send(paths)) return -1;
        ActionLog.Recycled(paths, bytes, Trf("{0} kaldırma artıkları", recordName));
        return paths.Count;
    }
}
