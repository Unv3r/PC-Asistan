using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>One row on a scan-and-fix page (broken shortcut, dead PATH entry, old driver package…).</summary>
public class Finding : Observable
{
    public string Name { get; init; } = "";
    public string KindText { get; init; } = "";
    public string Reason { get; init; } = "";
    public string Location { get; init; } = "";
    public long Size { get; init; }
    public DateTime? When { get; init; }
    public bool NeedsAdmin { get; init; }
    /// <summary>False for informational rows that no action applies to.</summary>
    public bool Actionable { get; init; } = true;
    /// <summary>Page-specific data needed to act on the row.</summary>
    public object? Tag { get; init; }

    private bool _selected; public bool Selected { get => _selected; set => Set(ref _selected, value && Actionable); }
    private string _state = ""; public string State { get => _state; set => Set(ref _state, value); }

    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "";
    public long SizeSort => Size;
    public string WhenText => When is DateTime d ? d.ToString("d MMM yyyy", Loc.Culture) : "";
    public DateTime WhenSort => When ?? DateTime.MinValue;
}

/// <summary>Result of acting on a set of findings.</summary>
public record FixResult(int Done, List<string> Errors, string? Message = null);

/// <summary>
/// Generic undo for Action History: each entry stores a list of steps, each step a few fields joined by \u001f.
/// Steps are run in reverse order. Used by the pages that don't need a dedicated undo routine.
/// </summary>
public static class UndoSteps
{
    private const char Sep = '\u001f';

    public static string Step(params string[] parts) => string.Join(Sep, parts);

    public static string BackupDir => Path.Combine(History.Dir, "undo-backups");

    public static string NewBackupFile(string label, string ext)
    {
        Directory.CreateDirectory(BackupDir);
        var safe = new string(label.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        if (safe.Length > 40) safe = safe[..40];
        return Path.Combine(BackupDir, $"{DateTime.Now:yyyy-MM-dd_HHmmss_fff}_{safe}.{ext}");
    }

    /// <summary>Exports a registry key to a .reg file; null if it failed.</summary>
    public static string? ExportKey(string regPath, string label)
    {
        var file = NewBackupFile(label, "reg");
        var r = Shell.Run("reg.exe", $"export \"{regPath}\" \"{file}\" /y", null, 30_000);
        return r.ExitCode == 0 && File.Exists(file) ? file : null;
    }

    public static string? Run(List<string> steps)
    {
        var errors = new List<string>();
        foreach (var s in Enumerable.Reverse(steps))
        {
            var p = s.Split(Sep);
            try
            {
                var err = p[0] switch
                {
                    "reg-import" => RegImport(p[1]),
                    "move" => MoveBack(p[1], p[2]),
                    "run" => RunCmd(p[1], p[2]),
                    "env" => Env.SetRaw(p[1] == "Machine", p[2], p.Length > 3 && p[3].Length > 0 ? p[3] : null),
                    "reg-del-value" => RegDelValue(p[1] == "HKLM", p[2], p[3]),
                    "reg-set" => RegSet(p[1] == "HKLM", p[2], p[3], p[4]),
                    "reg-dword" => RegDword(p[1] == "HKLM", p[2], p[3], p[4]),
                    _ => Tr("Bilinmeyen geri alma adımı")
                };
                if (err != null) errors.Add(err);
            }
            catch (Exception ex) { errors.Add(ex.Message); }
        }
        return errors.Count == 0 ? null : string.Join("\n", errors.Distinct().Take(10));
    }

    private static string? RegImport(string file)
    {
        if (!File.Exists(file)) return Trf("Yedek bulunamadı: {0}", file);
        if (File.ReadAllText(file).Contains("[HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) && !Sys.IsAdmin)
            return Tr("Geri almak için yönetici modu gerekir.");
        return Shell.Run("reg.exe", $"import \"{file}\"", null, 30_000).ExitCode == 0 ? null : Trf("Geri yüklenemedi: {0}", file);
    }

    private static string? MoveBack(string current, string original)
    {
        if (File.Exists(original) || Directory.Exists(original)) return Trf("Eski yerinde aynı adlı bir şey var: {0}", original);
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        if (Directory.Exists(current)) Directory.Move(current, original);
        else if (File.Exists(current)) File.Move(current, original);
        else return Trf("Bulunamadı: {0}", current);
        return null;
    }

    private static string? RunCmd(string exe, string args)
    {
        var r = Shell.Run(exe, args, null, 120_000);
        return r.ExitCode == 0 ? null : $"{Path.GetFileName(exe)}: {r.Output.Trim()}";
    }

    private static RegistryKey Base(bool machine) => RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);

    private static string? RegDelValue(bool machine, string key, string name)
    {
        if (machine && !Sys.IsAdmin) return Tr("Geri almak için yönetici modu gerekir.");
        using var k = Base(machine).OpenSubKey(key, true);
        k?.DeleteValue(name, false);
        return null;
    }

    /// <summary>Restores a DWORD value; an empty value means it didn't exist, so it's deleted.</summary>
    private static string? RegDword(bool machine, string key, string name, string value)
    {
        if (machine && !Sys.IsAdmin) return Tr("Geri almak için yönetici modu gerekir.");
        using var k = Base(machine).CreateSubKey(key, true);
        if (value.Length == 0) k.DeleteValue(name, false);
        else k.SetValue(name, int.Parse(value), RegistryValueKind.DWord);
        return null;
    }

    private static string? RegSet(bool machine, string key, string name, string value)
    {
        if (machine && !Sys.IsAdmin) return Tr("Geri almak için yönetici modu gerekir.");
        using var k = Base(machine).CreateSubKey(key, true);
        k.SetValue(name, value, RegistryValueKind.String);
        return null;
    }
}

/// <summary>Small Windows helpers shared by the new pages.</summary>
public static class WinUtil
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>Tells running programs that a setting changed ("Environment", "Policy"…). Never blocks the caller.</summary>
    public static void BroadcastSettingChange(string area) => Task.Run(() =>
    {
        try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, area, 2, 500, out _); } catch { }
    });

    /// <summary>Runs a PowerShell snippet and returns its output as UTF-8 text.</summary>
    public static Shell.Result PowerShell(string script, int timeoutMs = 120_000)
    {
        var full = "[Console]::OutputEncoding=[Text.Encoding]::UTF8;$ErrorActionPreference='Stop';" + script;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        return Shell.Run("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", Encoding.UTF8, timeoutMs);
    }

    /// <summary>A path is judged only if its drive is present (a disconnected USB/network drive isn't "missing").</summary>
    public static bool IsMissing(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\") || !Directory.Exists(root)) return false;
            return !File.Exists(path) && !Directory.Exists(path);
        }
        catch { return false; }
    }

    public static long FolderSize(string dir)
    {
        long total = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                total += f.Length;
        }
        catch { }
        return total;
    }

    private static Dictionary<string, string>? _appNames;
    private static DateTime _appNamesAt;

    /// <summary>
    /// AppUserModelID → display name for everything in the Start menu's app list (Store apps and desktop programs).
    /// Store apps are also findable by package family name (the part before '!').
    /// </summary>
    public static Dictionary<string, string> AppNames()
    {
        if (_appNames != null && (DateTime.Now - _appNamesAt).TotalMinutes < 5) return _appNames;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Read()
        {
            try
            {
                var t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) return;
                dynamic shell = Activator.CreateInstance(t)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string id = item.Path, name = item.Name;
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;
                    map.TryAdd(id, name);
                    int bang = id.IndexOf('!');
                    if (bang > 0) map.TryAdd(id[..bang], name);
                }
            }
            catch { }
        }
        // Shell objects want a single-threaded apartment
        var th = new Thread(Read) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join(20_000);
        _appNames = map;
        _appNamesAt = DateTime.Now;
        return map;
    }

    /// <summary>Best readable name for an app ID, package family name or exe path.</summary>
    public static string AppName(string id)
    {
        var names = AppNames();
        if (names.TryGetValue(id, out var n)) return n;
        int bang = id.IndexOf('!');
        if (bang > 0 && names.TryGetValue(id[..bang], out n)) return n;
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (File.Exists(id))
                {
                    var d = System.Diagnostics.FileVersionInfo.GetVersionInfo(id).FileDescription;
                    if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
                }
            }
            catch { }
            return Path.GetFileNameWithoutExtension(id);
        }
        // Microsoft.WindowsCamera_8wekyb3d8bbwe → WindowsCamera
        var core = bang > 0 ? id[..bang] : id;
        int us = core.LastIndexOf('_');
        if (us > 0) core = core[..us];
        int dot = core.LastIndexOf('.');
        return dot > 0 && dot < core.Length - 1 ? core[(dot + 1)..] : core;
    }

    /// <summary>First executable path in a command line ("C:\x\y.exe" -arg, C:\x\y.exe -arg, rundll32 …).</summary>
    public static string? ExePath(string? cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return null;
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            return end > 1 ? cmd[1..end] : null;
        }
        var m = System.Text.RegularExpressions.Regex.Match(cmd, @"^(.+?\.(exe|cmd|bat|com|dll|cpl|msc|vbs|ps1))(\s|,|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;
        return cmd.Contains(' ') ? null : cmd;
    }
}
