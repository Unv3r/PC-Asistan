using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

public enum LeftoverKind { SoftwareKey, BrokenUninstall, BrokenAppPath }

/// <summary>A registry key that most likely belongs to something no longer on the PC.</summary>
public class LeftoverItem : Observable
{
    public LeftoverKind Kind { get; init; }
    public bool Machine { get; init; }
    /// <summary>Path under the hive, e.g. Software\Foo.</summary>
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Reason { get; init; } = "";
    public DateTime? LastWrite { get; init; }
    public int Values { get; init; }

    private bool _selected; public bool Selected { get => _selected; set => Set(ref _selected, value); }

    public string Hive => Machine ? "HKLM" : "HKCU";
    public string FullPath => $"{Hive}\\{Key}";
    public string RegPath => (Machine ? "HKEY_LOCAL_MACHINE\\" : "HKEY_CURRENT_USER\\") + Key;
    public string KindText => Kind switch
    {
        LeftoverKind.BrokenUninstall => Tr("Bozuk kaldırma kaydı"),
        LeftoverKind.BrokenAppPath => Tr("Bozuk program yolu"),
        _ => Tr("Program ayarları")
    };
    public string LastWriteText => LastWrite is DateTime d ? Fmt.Ago(d) : "–";
    public DateTime LastWriteSort => LastWrite ?? DateTime.MinValue;
    public bool NeedsAdmin => Machine;
}

/// <summary>
/// Finds registry leftovers conservatively. Only three things are flagged:
/// per-user program settings keys with no trace of the program anywhere and untouched for months,
/// "Apps" (uninstall) entries whose program files are gone, and App Paths entries pointing to missing files.
/// Every key is exported to a .reg file before it's deleted, and the deletion can be undone from Action History.
/// </summary>
public static class RegistryLeftovers
{
    public static string BackupDir => Path.Combine(History.Dir, "registry-backups");

    /// <summary>Top-level HKCU\Software keys that are never flagged (Windows itself, drivers, shared runtimes, multi-product vendors).</summary>
    private static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Classes", "Policies", "Wow6432Node", "Clients", "RegisteredApplications", "AppDataLow", "Windows",
        "ODBC", "Khronos", "Intel", "AMD", "ATI", "ATI Technologies", "NVIDIA Corporation", "Realtek", "Synaptics", "ELAN",
        "Lenovo", "Dell", "HP", "Hewlett-Packard", "ASUS", "ASUSTeK", "Acer", "MSI", "Chromium", "Google", "Mozilla",
        "Apple Inc.", "Apple Computer, Inc.", "Adobe", "JavaSoft", "Oracle", "Python", "Sysinternals", "PCAsistan",
        "IM Providers", "Netscape", "System", "Wine", "Waves Audio", "Dolby", "Conexant", "Qualcomm", "MediaTek", "Logitech",
        "Razer", "Corsair", "SteelSeries", "Valve", "Epic Games", "EpicGames", "Ubisoft", "Electronic Arts", "Riot Games",
        "Blizzard Entertainment", "Battle.net", "GOG.com", "Unity", "Unity Technologies", "Kitware", "GitForWindows", "Git",
        "OpenSSH", "SimonTatham", "7-Zip", "VideoLAN", "Docker Inc.", "JetBrains", "Hex-Rays", "Nmap", "Npcap", "WinPcap",
        "Wireshark", "Oculus", "Meta", "Discord", "Spotify", "Zoom", "Slack", "Skype"
    };

    private const int MinAgeDays = 90;

    // ---------------- Evidence that a program is still around ----------------

    private static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static HashSet<string> Evidence()
    {
        var e = new HashSet<string>();
        void Add(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return;
            var n = Norm(s);
            if (n.Length >= 3) e.Add(n);
            foreach (var part in Regex.Split(s, @"[\s._\-\\/,()]+"))
            {
                var p = Norm(part);
                if (p.Length >= 4) e.Add(p);
            }
        }

        // Every Apps entry, including hidden components
        foreach (var (machine, path) in UninstallRoots)
        {
            try
            {
                using var k = Open(machine, path);
                if (k == null) continue;
                foreach (var sub in k.GetSubKeyNames())
                {
                    using var p = k.OpenSubKey(sub);
                    if (p == null) continue;
                    Add(p.GetValue("DisplayName") as string);
                    Add(p.GetValue("Publisher") as string);
                    var loc = (p.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
                    if (loc.Length > 3) Add(Path.GetFileName(loc.TrimEnd('\\')));
                }
            }
            catch { }
        }

        // Folders where programs live or keep data (two levels: Vendor\Product)
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var r in roots.Where(Directory.Exists))
        {
            try
            {
                foreach (var d in Directory.EnumerateDirectories(r))
                {
                    Add(Path.GetFileName(d));
                    try { foreach (var d2 in Directory.EnumerateDirectories(d)) Add(Path.GetFileName(d2)); } catch { }
                }
            }
            catch { }
        }
        // Store apps (Packages\Publisher.App_hash) and other drives' program folders
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages")))
                Add(Path.GetFileName(d));
        }
        catch { }
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
            try { foreach (var d in Directory.EnumerateDirectories(drive.RootDirectory.FullName)) Add(Path.GetFileName(d)); } catch { }

        // Running programs and services
        foreach (var p in Process.GetProcesses()) using (p) Add(p.ProcessName);
        try
        {
            using var svc = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (svc != null) foreach (var s in svc.GetSubKeyNames()) Add(s);
        }
        catch { }
        return e;
    }

    private static bool Seen(HashSet<string> evidence, string name)
    {
        var n = Norm(name);
        if (n.Length < 3) return true;   // too short to judge: leave it alone
        if (evidence.Contains(n)) return true;
        foreach (var e in evidence)
        {
            if (n.Length >= 4 && e.Contains(n)) return true;
            if (e.Length >= 5 && n.Contains(e)) return true;
        }
        return false;
    }

    // ---------------- Scanning ----------------

    private static readonly (bool machine, string path)[] UninstallRoots =
    {
        (true, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        (true, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        (false, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
    };

    private static RegistryKey? Open(bool machine, string path, bool write = false) => machine
        ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(path, write)
        : Registry.CurrentUser.OpenSubKey(path, write);

    public static List<LeftoverItem> Scan(Action<string>? progress = null)
    {
        var list = new List<LeftoverItem>();
        progress?.Invoke(Tr("Kurulu programlar ve klasörler listeleniyor…"));
        var evidence = Evidence();

        progress?.Invoke(Tr("Program ayar anahtarları inceleniyor…"));
        try
        {
            using var sw = Registry.CurrentUser.OpenSubKey("Software");
            foreach (var name in sw?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (Never.Contains(name) || name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                if (Guid.TryParse(name.Trim('{', '}'), out _)) continue;   // a bare ID says nothing about its owner
                using var k = sw!.OpenSubKey(name);
                if (k == null) continue;
                var subs = k.GetSubKeyNames();
                // The vendor or any of its products still around? Then it isn't a leftover.
                if (Seen(evidence, name) || subs.Any(s => Seen(evidence, s))) continue;
                if (PointsToExisting(k, 300)) continue;   // e.g. InstallLocation of a program that's still there
                var last = LastWriteDeep(k, 400);
                if (last is DateTime lw && (DateTime.Now - lw).TotalDays < MinAgeDays) continue;   // still being written to
                int values = CountValues(k, 400);
                list.Add(new LeftoverItem
                {
                    Kind = LeftoverKind.SoftwareKey, Machine = false, Key = "Software\\" + name, Name = name,
                    LastWrite = last, Values = values,
                    Reason = subs.Length > 0
                        ? Trf("“{0}” ({1}) adına kurulu program, klasör ya da çalışan işlem yok", name, string.Join(", ", subs.Take(3)) + (subs.Length > 3 ? "…" : ""))
                        : Trf("“{0}” adına kurulu program, klasör ya da çalışan işlem yok", name)
                });
            }
        }
        catch { }

        progress?.Invoke(Tr("Uygulamalar listesindeki kayıtlar kontrol ediliyor…"));
        foreach (var (machine, path) in UninstallRoots)
        {
            try
            {
                using var k = Open(machine, path);
                if (k == null) continue;
                foreach (var sub in k.GetSubKeyNames())
                {
                    using var p = k.OpenSubKey(sub);
                    if (p == null) continue;
                    var display = p.GetValue("DisplayName") as string;
                    var uninst = p.GetValue("UninstallString") as string;
                    if (string.IsNullOrWhiteSpace(display) || string.IsNullOrWhiteSpace(uninst)) continue;
                    if (uninst.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) continue;   // Windows Installer keeps its own copy
                    var exe = ExePath(uninst);
                    if (exe == null || File.Exists(exe)) continue;
                    var loc = Environment.ExpandEnvironmentVariables((p.GetValue("InstallLocation") as string ?? "").Trim().Trim('"'));
                    if (loc.Length > 3 && Directory.Exists(loc)) continue;
                    if (!Path.IsPathRooted(exe) || !Directory.Exists(Path.GetPathRoot(exe))) continue;   // e.g. a disconnected drive
                    list.Add(new LeftoverItem
                    {
                        Kind = LeftoverKind.BrokenUninstall, Machine = machine, Key = path + "\\" + sub, Name = display.Trim(),
                        LastWrite = LastWrite(p), Values = p.ValueCount, Selected = true,
                        Reason = Trf("Uygulamalar listesinde görünüyor ama kaldırma programı yok: {0}", exe)
                    });
                }
            }
            catch { }
        }

        progress?.Invoke(Tr("Program yolu kayıtları kontrol ediliyor…"));
        foreach (var machine in new[] { false, true })
        {
            const string ap = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
            try
            {
                using var k = Open(machine, ap);
                if (k == null) continue;
                foreach (var sub in k.GetSubKeyNames())
                {
                    using var p = k.OpenSubKey(sub);
                    var target = p?.GetValue("", null, RegistryValueOptions.None) as string;
                    if (string.IsNullOrWhiteSpace(target)) continue;
                    target = ExePath(target) ?? Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));   // may carry arguments
                    if (!Path.IsPathRooted(target) || File.Exists(target) || !Directory.Exists(Path.GetPathRoot(target))) continue;
                    list.Add(new LeftoverItem
                    {
                        Kind = LeftoverKind.BrokenAppPath, Machine = machine, Key = ap + "\\" + sub, Name = sub,
                        LastWrite = LastWrite(p!), Values = p!.ValueCount, Selected = true,
                        Reason = Trf("Çalıştır (Win+R) ile “{0}” yazınca açılacak dosya yok: {1}", sub, target)
                    });
                }
            }
            catch { }
        }
        return list;
    }

    /// <summary>First executable path in an uninstall command line.</summary>
    private static string? ExePath(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            return end > 1 ? cmd[1..end] : null;
        }
        var m = Regex.Match(cmd, @"^(.+?\.(exe|cmd|bat))(\s|$)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static readonly Regex PathLike = new(@"^""?([A-Za-z]:\\[^""<>|*?]+)", RegexOptions.Compiled);

    /// <summary>True if any value in the key (or its subkeys) names a file or folder that still exists.</summary>
    private static bool PointsToExisting(RegistryKey root, int budget)
    {
        var stack = new Stack<string>();
        stack.Push("");
        while (stack.Count > 0 && budget-- > 0)
        {
            var path = stack.Pop();
            try
            {
                using var k = path.Length == 0 ? null : root.OpenSubKey(path);
                if (path.Length > 0 && k == null) continue;
                var key = k ?? root;
                foreach (var n in key.GetValueNames())
                {
                    if (key.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string v) continue;
                    var m = PathLike.Match(Environment.ExpandEnvironmentVariables(v.Trim()));
                    if (!m.Success) continue;
                    var candidate = m.Groups[1].Value.TrimEnd('\\', ' ');
                    var exe = ExePath(candidate) ?? candidate;
                    try
                    {
                        var drive = Path.GetPathRoot(exe);
                        if (drive != null && Directory.Exists(drive) && drive.Length < exe.Length && (File.Exists(exe) || Directory.Exists(exe))) return true;
                    }
                    catch { }
                }
                foreach (var sub in key.GetSubKeyNames()) stack.Push(path.Length == 0 ? sub : path + "\\" + sub);
            }
            catch { }
        }
        return false;
    }

    private static int CountValues(RegistryKey k, int budget)
    {
        int n = k.ValueCount;
        foreach (var s in k.GetSubKeyNames())
        {
            if (--budget <= 0) break;
            try { using var c = k.OpenSubKey(s); if (c != null) n += CountValues(c, budget / 4); } catch { }
        }
        return n;
    }

    // ---------------- Key last-write time ----------------

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryInfoKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey, IntPtr cls, IntPtr clsLen, IntPtr reserved,
        IntPtr subKeys, IntPtr maxSubKeyLen, IntPtr maxClassLen, IntPtr values, IntPtr maxValueNameLen, IntPtr maxValueLen,
        IntPtr securityDescriptor, out long lastWriteTime);

    private static DateTime? LastWrite(RegistryKey k)
    {
        try { return RegQueryInfoKey(k.Handle, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, out var ft) == 0 ? DateTime.FromFileTime(ft) : null; }
        catch { return null; }
    }

    /// <summary>Newest write time in the key and its subkeys (limited walk).</summary>
    private static DateTime? LastWriteDeep(RegistryKey k, int budget)
    {
        var best = LastWrite(k);
        var stack = new Stack<string>(k.GetSubKeyNames());
        while (stack.Count > 0 && budget-- > 0)
        {
            var path = stack.Pop();
            try
            {
                using var c = k.OpenSubKey(path);
                if (c == null) continue;
                var t = LastWrite(c);
                if (t > best || best == null) best = t;
                foreach (var s in c.GetSubKeyNames()) stack.Push(path + "\\" + s);
            }
            catch { }
        }
        return best;
    }

    // ---------------- Deleting and undo ----------------

    /// <summary>Exports each key to a .reg file, then deletes it. Keys whose export fails are left alone.</summary>
    public static (int deleted, List<string> errors) Delete(IList<LeftoverItem> items)
    {
        Directory.CreateDirectory(BackupDir);
        var files = new List<string>();
        var errors = new List<string>();
        int i = 0;
        foreach (var it in items)
        {
            if (it.NeedsAdmin && !Sys.IsAdmin) { errors.Add(Trf("{0}: yönetici modu gerekir", it.FullPath)); continue; }
            var file = Path.Combine(BackupDir, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_leftover_{++i}.reg");
            if (Shell.Run("reg.exe", $"export \"{it.RegPath}\" \"{file}\" /y", null, 30_000).ExitCode != 0 || !File.Exists(file))
            {
                errors.Add(Trf("{0}: yedeklenemediği için silinmedi", it.FullPath));
                continue;
            }
            try
            {
                var parent = Path.GetDirectoryName(it.Key)!;
                using var pk = Open(it.Machine, parent, write: true);
                pk?.DeleteSubKeyTree(Path.GetFileName(it.Key), false);
                files.Add(file);
            }
            catch (Exception ex)
            {
                errors.Add($"{it.FullPath}: {ex.Message}");
                try { File.Delete(file); } catch { }
            }
        }
        if (files.Count > 0)
            ActionLog.Add(ActionKind.RegistryCleanup, Trf("{0} kayıt defteri kalıntısı silindi", files.Count),
                string.Join(", ", items.Where(x => !errors.Any(e => e.StartsWith(x.FullPath))).Take(6).Select(x => x.Name)) + (files.Count > 6 ? "…" : ""), files);
        return (files.Count, errors);
    }

    /// <summary>Undo: imports the .reg backups back.</summary>
    public static string? Undo(List<string> files)
    {
        int fail = 0;
        foreach (var f in files)
        {
            if (!File.Exists(f)) { fail++; continue; }
            bool machine = File.ReadAllText(f).Contains("[HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase);
            if (machine && !Sys.IsAdmin) return Tr("Bu kalıntıları geri yüklemek için yönetici modu gerekir.");
            if (Shell.Run("reg.exe", $"import \"{f}\"", null, 30_000).ExitCode != 0) fail++;
        }
        return fail == 0 ? null : Trf("{0} anahtar geri yüklenemedi. Yedekler: {1}", fail, BackupDir);
    }
}
