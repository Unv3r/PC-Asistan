using System.IO;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// PATH and environment variables, read and written raw (unexpanded) so %SystemRoot%-style entries survive.
/// Process PATH = system PATH followed by user PATH; the first folder containing a command wins.
/// </summary>
public static class Env
{
    private const string MachineKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
    private const string UserKey = "Environment";

    public record PathEntry(bool Machine, int Index, string Raw, string Expanded);

    private static RegistryKey? Open(bool machine, bool write = false) => machine
        ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(MachineKey, write)
        : Registry.CurrentUser.OpenSubKey(UserKey, write);

    public static string? GetRaw(bool machine, string name)
    {
        using var k = Open(machine);
        return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    public static Dictionary<string, string> All(bool machine)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var k = Open(machine);
        if (k == null) return d;
        foreach (var n in k.GetValueNames())
            if (k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string v) d[n] = v;
        return d;
    }

    /// <summary>Writes (or deletes, when value is null) a variable and tells running programs. Returns an error or null.</summary>
    public static string? SetRaw(bool machine, string name, string? value)
    {
        if (machine && !Sys.IsAdmin) return Tr("Sistem değişkenlerini değiştirmek için yönetici modu gerekir.");
        using var k = Open(machine, write: true);
        if (k == null) return Tr("Ortam değişkenleri anahtarı açılamadı.");
        if (value == null) k.DeleteValue(name, false);
        else
        {
            var kind = name.Equals("Path", StringComparison.OrdinalIgnoreCase) || value.Contains('%') ? RegistryValueKind.ExpandString : RegistryValueKind.String;
            k.SetValue(name, value, kind);
        }
        WinUtil.BroadcastSettingChange("Environment");
        return null;
    }

    /// <summary>System PATH entries, then user PATH entries, in the order Windows searches them.</summary>
    public static List<PathEntry> PathEntries()
    {
        var list = new List<PathEntry>();
        foreach (var machine in new[] { true, false })
        {
            var raw = GetRaw(machine, "Path") ?? "";
            var parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i == parts.Length - 1 && parts[i].Length == 0) continue;   // trailing ';' is harmless
                list.Add(new PathEntry(machine, i, parts[i], Expand(parts[i])));
            }
        }
        return list;
    }

    public static string Expand(string s) => Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'));

    public static string Normalize(string dir)
    {
        try { return Path.GetFullPath(dir).TrimEnd('\\').ToLowerInvariant(); }
        catch { return dir.TrimEnd('\\').ToLowerInvariant(); }
    }

    /// <summary>Removes the given entries (by index) from the system and/or user PATH, logging an undo step.</summary>
    public static FixResult RemoveEntries(IEnumerable<PathEntry> entries)
    {
        var errors = new List<string>();
        var steps = new List<string>();
        int done = 0;
        foreach (var g in entries.GroupBy(e => e.Machine))
        {
            var old = GetRaw(g.Key, "Path") ?? "";
            var parts = old.Split(';').ToList();
            var drop = g.Select(e => e.Index).ToHashSet();
            var kept = parts.Where((p, i) => !drop.Contains(i)).ToList();
            while (kept.Count > 0 && kept[^1].Length == 0) kept.RemoveAt(kept.Count - 1);
            var err = SetRaw(g.Key, "Path", string.Join(';', kept));
            if (err != null) { errors.Add(err); continue; }
            steps.Add(UndoSteps.Step("env", g.Key ? "Machine" : "User", "Path", old));
            done += drop.Count;
        }
        if (steps.Count > 0) ActionLog.Add(ActionKind.Steps, Trf("PATH'ten {0} giriş çıkarıldı", done), "", steps);
        return new FixResult(done, errors);
    }

    public static FixResult DeleteVariables(IEnumerable<(bool machine, string name)> vars)
    {
        var errors = new List<string>();
        var steps = new List<string>();
        var names = new List<string>();
        foreach (var (machine, name) in vars)
        {
            var old = GetRaw(machine, name);
            if (old == null) continue;
            var err = SetRaw(machine, name, null);
            if (err != null) { errors.Add($"{name}: {err}"); continue; }
            steps.Add(UndoSteps.Step("env", machine ? "Machine" : "User", name, old));
            names.Add(name);
        }
        if (steps.Count > 0) ActionLog.Add(ActionKind.Steps, Trf("{0} ortam değişkeni silindi", names.Count), string.Join(", ", names), steps);
        return new FixResult(names.Count, errors);
    }

    /// <summary>Commands found in more than one PATH folder: the first one wins, the rest are hidden.</summary>
    public static List<(string command, List<string> files)> Shadowed()
    {
        string[] commands =
        {
            "python", "python3", "py", "pip", "node", "npm", "npx", "java", "javac", "git", "code", "dotnet", "go", "cargo", "rustc",
            "gcc", "g++", "make", "cmake", "docker", "kubectl", "ffmpeg", "adb", "curl", "ssh", "tar", "perl", "ruby", "php", "mvn",
            "gradle", "flutter", "dart", "conda", "bash", "pwsh", "openssl", "winget", "yarn", "pnpm", "bun", "deno", "magick"
        };
        var exts = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries);
        var dirs = PathEntries().Select(e => e.Expanded).Where(d => d.Length > 0).DistinctBy(Normalize).ToList();
        var result = new List<(string, List<string>)>();
        foreach (var c in commands)
        {
            var found = new List<string>();
            foreach (var d in dirs)
            {
                foreach (var e in exts)
                {
                    var f = Path.Combine(d, c + e.ToLowerInvariant());
                    try { if (File.Exists(f)) { found.Add(f); break; } } catch { }
                }
            }
            if (found.Count > 1) result.Add((c, found));
        }
        return result;
    }
}
