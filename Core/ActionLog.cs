using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace PCAsistan.Core;

public enum ActionKind { Recycled, Moved, Deleted, Cleanup, StartupToggle, ServiceStartMode, ServiceState, TaskToggle, Uninstall, ProcessKill, VhdCompact, Other, Relocated, Tweak, RegistryCleanup, Steps }

public class ActionEntry
{
    public DateTime Time { get; set; } = DateTime.Now;
    public ActionKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    /// <summary>Geri alma için gereken veriler (yollar, eski değerler…).</summary>
    public List<string> Data { get; set; } = new();
    public bool Undone { get; set; }

    public bool CanUndo => !Undone && Kind is ActionKind.Recycled or ActionKind.Moved or ActionKind.StartupToggle
                                         or ActionKind.ServiceStartMode or ActionKind.TaskToggle or ActionKind.Relocated or ActionKind.Tweak or ActionKind.RegistryCleanup or ActionKind.Steps;
    public string TimeText => Time.ToString("dd.MM.yyyy HH:mm");
    public string StateText => Undone ? Tr("Geri alındı") : CanUndo ? Tr("Geri alınabilir") : Kind switch
    {
        ActionKind.Deleted or ActionKind.Cleanup => Tr("Kalıcı"),
        _ => "–"
    };
    public string Icon => Kind switch
    {
        ActionKind.Recycled => "",
        ActionKind.Moved => "",
        ActionKind.Deleted or ActionKind.Cleanup => "",
        ActionKind.StartupToggle => "",
        ActionKind.ServiceStartMode or ActionKind.ServiceState => "",
        ActionKind.TaskToggle => "",
        ActionKind.Uninstall => "",
        ActionKind.ProcessKill => "",
        ActionKind.VhdCompact => "",
        _ => ""
    };
}

/// <summary>Programın yaptığı her değişikliğin kaydı; çoğu geri alınabilir.</summary>
public static class ActionLog
{
    private static readonly string FilePath = Path.Combine(History.Dir, "actions.json");
    private static readonly object Gate = new();
    public static event Action? Changed;

    public static List<ActionEntry> Load()
    {
        lock (Gate)
        {
            try { return JsonSerializer.Deserialize<List<ActionEntry>>(File.ReadAllText(FilePath)) ?? new(); }
            catch { return new(); }
        }
    }

    private static void SaveAll(List<ActionEntry> list)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(History.Dir);
                if (list.Count > 1000) list = list.Skip(list.Count - 1000).ToList();
                File.WriteAllText(FilePath, JsonSerializer.Serialize(list));
            }
            catch { }
        }
        Changed?.Invoke();
    }

    public static void Add(ActionKind kind, string title, string detail = "", IEnumerable<string>? data = null)
    {
        var list = Load();
        list.Add(new ActionEntry { Kind = kind, Title = title, Detail = detail, Data = data?.ToList() ?? new() });
        SaveAll(list);
    }

    public static void Recycled(IEnumerable<string> paths, long bytes, string where)
    {
        var p = paths.ToList();
        if (p.Count == 0) return;
        Add(ActionKind.Recycled, Trf("{0} dosya Geri Dönüşüm Kutusu'na taşındı ({1})", p.Count, Fmt.Bytes(bytes)), where, p);
    }

    /// <summary>Geri alır; başarısızsa açıklama döndürür.</summary>
    public static string? Undo(ActionEntry e)
    {
        string? error = e.Kind switch
        {
            ActionKind.Recycled => UndoRecycle(e.Data),
            ActionKind.Moved => UndoMove(e.Data),
            ActionKind.StartupToggle => StartupService.SetRaw(e.Data[0], e.Data[1], e.Data[2], e.Data[3] == "1") ? null : Tr("Başlangıç ayarı değiştirilemedi (yönetici modu gerekebilir)."),
            ActionKind.ServiceStartMode => ServicesService.SetStartMode(e.Data[0], e.Data[1]),
            ActionKind.TaskToggle => TasksService.SetEnabled(e.Data[0], e.Data[1] == "1"),
            ActionKind.Relocated => RelocateService.MoveBack(e.Data[0], e.Data[1], log: false),
            ActionKind.Tweak => TweakService.Undo(e.Data),
            ActionKind.RegistryCleanup => RegistryLeftovers.Undo(e.Data),
            ActionKind.Steps => UndoSteps.Run(e.Data),
            _ => Tr("Bu işlem geri alınamaz.")
        };
        if (error == null)
        {
            var list = Load();
            var match = list.FirstOrDefault(x => x.Time == e.Time && x.Title == e.Title);
            if (match != null) match.Undone = true;
            SaveAll(list);
            e.Undone = true;
        }
        return error;
    }

    private static string? UndoMove(List<string> data)
    {
        int fail = 0;
        for (int i = 0; i + 1 < data.Count; i += 2)
        {
            try { File.Move(data[i + 1], data[i]); }
            catch { fail++; }
        }
        return fail == 0 ? null : Trf("{0} dosya geri taşınamadı (yeni yerinde bulunamadı veya eski yerde aynı adlı dosya var).", fail);
    }

    // ---- Geri Dönüşüm Kutusu'ndan geri yükleme ($I / $R dosyaları) ----

    private static string? UndoRecycle(List<string> paths)
    {
        var wanted = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        int restored = 0;
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            var dir = Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin", sid);
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> infos;
            try { infos = Directory.EnumerateFiles(dir, "$I*"); } catch { continue; }
            foreach (var info in infos.ToList())
            {
                var original = ReadOriginalPath(info);
                if (original == null || !wanted.Contains(original)) continue;
                var data = Path.Combine(dir, "$R" + Path.GetFileName(info)[2..]);
                try
                {
                    var target = original;
                    if (File.Exists(target) || Directory.Exists(target))
                        target = Path.Combine(Path.GetDirectoryName(original)!, Path.GetFileNameWithoutExtension(original) + Tr(" (geri yüklendi)") + Path.GetExtension(original));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (Directory.Exists(data)) Directory.Move(data, target); else File.Move(data, target);
                    File.Delete(info);
                    restored++;
                    wanted.Remove(original);
                }
                catch { }
            }
        }
        if (restored == 0) return Tr("Dosyalar Geri Dönüşüm Kutusu'nda bulunamadı (kutu boşaltılmış olabilir).");
        return wanted.Count == 0 ? null : Trf("{0} dosya geri yüklendi, {1} dosya bulunamadı.", restored, wanted.Count);
    }

    private static string? ReadOriginalPath(string infoFile)
    {
        try
        {
            var b = File.ReadAllBytes(infoFile);
            long version = BitConverter.ToInt64(b, 0);
            if (version == 2)
            {
                int len = BitConverter.ToInt32(b, 24);
                return Encoding.Unicode.GetString(b, 28, Math.Max(0, (len - 1) * 2));
            }
            if (version == 1) return Encoding.Unicode.GetString(b, 24, 520).TrimEnd('\0');
        }
        catch { }
        return null;
    }
}
