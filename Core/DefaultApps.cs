using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Which app opens each common file type and link, which choices point to programs that no longer exist,
/// and which ones changed since the last check (installers like to take over defaults quietly).
/// </summary>
public static class DefaultApps
{
    public record Choice(string Type, bool Protocol, string ProgId, string App, string Exe, bool Broken, bool UserChosen, string? ChangedFrom);

    private static readonly string[] CommonTypes =
    {
        ".pdf", ".htm", ".html", ".txt", ".log", ".md", ".json", ".xml", ".csv", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".svg", ".heic",
        ".mp4", ".mkv", ".avi", ".mov", ".mp3", ".wav", ".flac", ".m4a", ".zip", ".rar", ".7z", ".docx", ".xlsx", ".pptx", ".odt", ".eml"
    };
    private static readonly string[] Protocols = { "http", "https", "mailto", "ftp" };

    private const string FileExts = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts";
    private const string UrlAssoc = @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations";
    private static string SnapshotFile => Path.Combine(History.Dir, "default-apps.json");

    public static List<Choice> Scan()
    {
        var previous = LoadSnapshot();
        var list = new List<Choice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ext in CommonTypes) { Add(ext, false); seen.Add(ext); }
        foreach (var p in Protocols) Add(p, true);

        // Any other file type the user picked an app for, but only if that app is gone
        using (var fe = Registry.CurrentUser.OpenSubKey(FileExts))
            foreach (var ext in fe?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (seen.Contains(ext) || !ext.StartsWith('.')) continue;
                var progId = UserChoice(FileExts + "\\" + ext);
                if (progId == null) continue;
                var (app, exe, broken) = Resolve(progId);
                if (broken) list.Add(new Choice(ext, false, progId, app, exe, true, true, null));
            }

        SaveSnapshot(list.Where(c => c.UserChosen).ToDictionary(c => c.Type, c => $"{c.ProgId}\u001f{c.App}"));
        return list;

        void Add(string type, bool protocol)
        {
            var progId = UserChoice(protocol ? UrlAssoc + "\\" + type : FileExts + "\\" + type);
            bool user = progId != null;
            progId ??= SystemDefault(type);
            if (progId == null) return;
            var (app, exe, broken) = Resolve(progId);
            string? changed = null;
            if (user && previous.TryGetValue(type, out var prev))
            {
                var parts = prev.Split('\u001f');
                if (!parts[0].Equals(progId, StringComparison.OrdinalIgnoreCase)) changed = parts.Length > 1 ? parts[1] : parts[0];
            }
            list.Add(new Choice(type, protocol, progId, app, exe, broken, user, changed));
        }
    }

    private static string? UserChoice(string key)
    {
        foreach (var sub in new[] { "UserChoiceLatest", "UserChoice" })
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(key + "\\" + sub);
                if (k?.GetValue("ProgId") is string p && p.Length > 0) return p;
            }
            catch { }
        }
        return null;
    }

    private static string? SystemDefault(string type)
    {
        try { using var k = Registry.ClassesRoot.OpenSubKey(type); return k?.GetValue("") as string is { Length: > 0 } s ? s : null; }
        catch { return null; }
    }

    /// <summary>ProgId → (app name, exe, exe missing).</summary>
    public static (string app, string exe, bool broken) Resolve(string progId)
    {
        try
        {
            using var pk = Registry.ClassesRoot.OpenSubKey(progId);
            if (pk == null) return (progId, "", !progId.StartsWith("AppX", StringComparison.OrdinalIgnoreCase));
            // Store apps
            using (var app = pk.OpenSubKey("Application"))
            {
                if (app?.GetValue("AppUserModelID") is string aumid) return (WinUtil.AppName(aumid), aumid, false);
            }
            using var cmd = pk.OpenSubKey(@"shell\open\command") ?? pk.OpenSubKey(@"shell\Open\command");
            var line = cmd?.GetValue("") as string;
            if (line == null)
            {
                // Some handlers only have a DelegateExecute or an edit verb: can't judge, not broken
                return (FriendlyName(pk, progId), "", false);
            }
            var exe = WinUtil.ExePath(line) ?? "";
            if (exe.Length == 0) return (FriendlyName(pk, progId), "", false);
            if (!Path.IsPathRooted(exe)) return (Path.GetFileNameWithoutExtension(exe), exe, false);   // e.g. rundll32, resolved by PATH
            return (File.Exists(exe) ? WinUtil.AppName(exe) : Path.GetFileNameWithoutExtension(exe), exe, WinUtil.IsMissing(exe));
        }
        catch { return (progId, "", false); }
    }

    private static string FriendlyName(RegistryKey pk, string progId) =>
        pk.GetValue("FriendlyTypeName") is string f && !f.StartsWith('@') ? f : pk.GetValue("") as string is { Length: > 0 } d ? d : progId;

    private static Dictionary<string, string> LoadSnapshot()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SnapshotFile)) ?? new(); }
        catch { return new(); }
    }

    private static void SaveSnapshot(Dictionary<string, string> map)
    {
        try { Directory.CreateDirectory(History.Dir); File.WriteAllText(SnapshotFile, JsonSerializer.Serialize(map)); } catch { }
    }

    /// <summary>
    /// Clears the user's choice for file types whose app is gone, so Windows asks again next time.
    /// The choice key is exported first and can be restored from Action History.
    /// </summary>
    public static FixResult ResetBroken(IEnumerable<Choice> choices)
    {
        var steps = new List<string>();
        var errors = new List<string>();
        var names = new List<string>();
        foreach (var c in choices.Where(c => c.Broken && c.UserChosen))
        {
            var key = (c.Protocol ? UrlAssoc : FileExts) + "\\" + c.Type;
            foreach (var sub in new[] { "UserChoice", "UserChoiceLatest" })
            {
                using (var test = Registry.CurrentUser.OpenSubKey(key + "\\" + sub)) if (test == null) continue;
                var file = UndoSteps.ExportKey(@"HKEY_CURRENT_USER\" + key + "\\" + sub, "assoc" + c.Type);
                if (file == null) { errors.Add(Trf("{0}: yedeklenemediği için silinmedi", c.Type)); continue; }
                var r = Shell.Run("reg.exe", $"delete \"HKCU\\{key}\\{sub}\" /f", null, 15_000);
                if (r.ExitCode != 0) { errors.Add($"{c.Type}: {r.Output.Trim()}"); continue; }
                steps.Add(UndoSteps.Step("reg-import", file));
                if (!names.Contains(c.Type)) names.Add(c.Type);
            }
        }
        if (steps.Count > 0)
            ActionLog.Add(ActionKind.Steps, Trf("{0} dosya türünün kırık varsayılanı sıfırlandı", names.Count), string.Join(", ", names), steps);
        return new FixResult(names.Count, errors);
    }
}
