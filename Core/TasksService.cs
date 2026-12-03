using System.Runtime.InteropServices;

namespace PCAsistan.Core;

public class TaskItem : Observable
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string Folder { get; init; } = "";
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string Action { get; init; } = "";
    public DateTime? LastRun { get; init; }
    public DateTime? NextRun { get; init; }
    public int LastResult { get; init; }
    public bool IsMicrosoft => Folder.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase);
    private bool _enabled; private int _state;
    public bool Enabled { get => _enabled; set { Set(ref _enabled, value); Raise(nameof(StateText)); Raise(nameof(StateColor)); } }
    public int State { get => _state; set { Set(ref _state, value); Raise(nameof(StateText)); } }
    public string StateText => !Enabled ? Tr("Devre dışı") : State == 4 ? Tr("Çalışıyor") : Tr("Etkin");
    public string StateColor => Enabled ? "#3DD68C" : "#9AA0AE";
    public string LastRunText => LastRun is DateTime d ? Fmt.Ago(d) : Tr("Hiç");
    public string NextRunText => NextRun is DateTime d ? d.ToString("dd.MM.yyyy HH:mm") : "–";
}

/// <summary>Görev Zamanlayıcı (Task Scheduler) COM arayüzü ile zamanlanmış görevler.</summary>
public static class TasksService
{
    private static dynamic Connect()
    {
        var t = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException(Tr("Görev Zamanlayıcı bulunamadı."));
        dynamic svc = Activator.CreateInstance(t)!;
        svc.Connect();
        return svc;
    }

    public static List<TaskItem> Load()
    {
        var list = new List<TaskItem>();
        dynamic svc = Connect();
        try { Walk(svc.GetFolder("\\"), list); }
        finally { Marshal.FinalReleaseComObject(svc); }
        return list.OrderBy(t => t.IsMicrosoft).ThenBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void Walk(dynamic folder, List<TaskItem> list)
    {
        string fpath = folder.Path;
        try
        {
            foreach (dynamic t in folder.GetTasks(1)) // TASK_ENUM_HIDDEN
            {
                try
                {
                    dynamic def = t.Definition;
                    var actions = new List<string>();
                    foreach (dynamic a in def.Actions)
                    {
                        try { if ((int)a.Type == 0) actions.Add(((string)a.Path + " " + (string)(a.Arguments ?? "")).Trim()); else actions.Add("(COM/e-posta eylemi)"); }
                        catch { }
                    }
                    DateTime last = t.LastRunTime, next = t.NextRunTime;
                    list.Add(new TaskItem
                    {
                        Name = t.Name,
                        Path = t.Path,
                        Folder = fpath,
                        Author = (string?)def.RegistrationInfo.Author ?? "",
                        Description = (string?)def.RegistrationInfo.Description ?? "",
                        Action = string.Join(" ; ", actions),
                        LastRun = last.Year > 2000 ? last : null,
                        NextRun = next.Year > 2000 ? next : null,
                        LastResult = t.LastTaskResult,
                        Enabled = t.Enabled,
                        State = t.State
                    });
                }
                catch { }
            }
        }
        catch { }
        try
        {
            foreach (dynamic sub in folder.GetFolders(0)) Walk(sub, list);
        }
        catch { }
    }

    /// <summary>Görevi etkinleştirir/devre dışı bırakır. Hata varsa açıklama döndürür.</summary>
    public static string? SetEnabled(string path, bool enabled, bool log = false)
    {
        try
        {
            dynamic svc = Connect();
            try
            {
                int slash = path.LastIndexOf('\\');
                dynamic folder = svc.GetFolder(slash <= 0 ? "\\" : path[..slash]);
                dynamic task = folder.GetTask(path[(slash + 1)..]);
                bool prev = task.Enabled;
                task.Enabled = enabled;
                if (log && prev != enabled)
                    ActionLog.Add(ActionKind.TaskToggle, Trf("Zamanlanmış görev {0}: {1}", (enabled ? Tr("etkinleştirildi") : Tr("devre dışı bırakıldı")), path), "",
                                  new[] { path, prev ? "1" : "0" });
            }
            finally { Marshal.FinalReleaseComObject(svc); }
            return null;
        }
        catch (UnauthorizedAccessException) { return Tr("Erişim engellendi — yönetici olarak başlatman gerekiyor."); }
        catch (Exception ex) { return ex.Message; }
    }

    public static string? Run(string path)
    {
        try
        {
            dynamic svc = Connect();
            int slash = path.LastIndexOf('\\');
            dynamic folder = svc.GetFolder(slash <= 0 ? "\\" : path[..slash]);
            folder.GetTask(path[(slash + 1)..]).Run(null);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
