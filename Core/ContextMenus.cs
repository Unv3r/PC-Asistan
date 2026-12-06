using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Right-click menu entries added by programs: plain commands (…\shell\verb) and shell extensions (…\shellex\ContextMenuHandlers).
/// Commands are switched off with the LegacyDisable value, extensions with the Shell Extensions\Blocked list — both are
/// Windows' own mechanisms, nothing is deleted unless the entry is broken and the user asks for it.
/// </summary>
public static class ContextMenus
{
    public enum Kind { Command, Extension }

    public record Entry(Kind Kind, string Root, string KeyName, string Display, string Target, bool Machine, bool Disabled, bool Broken, string? Clsid);

    private static readonly (string key, string label)[] Roots =
    {
        ("*", "Tüm dosyalar"), ("AllFilesystemObjects", "Dosya ve klasörler"), ("Directory", "Klasörler"),
        ("Directory\\Background", "Klasör boşluğu"), ("Folder", "Klasörler"), ("Drive", "Sürücüler"),
        ("DesktopBackground", "Masaüstü boşluğu"), ("LibraryFolder\\background", "Kitaplık boşluğu")
    };

    public static string RootLabel(string root) => Tr(Roots.FirstOrDefault(r => r.key == root).label ?? root);

    private static readonly HashSet<string> BuiltInVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "open", "opennewwindow", "opennewprocess", "opennewtab", "explore", "find", "runas", "runasuser", "print", "printto",
        "edit", "pintohome", "pintostartscreen", "cmd", "Powershell", "properties", "removeproperties", "Display", "Personalize"
    };

    private const string BlockedKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
    private static RegistryKey Hklm => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
    private static RegistryKey Hkcu => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder buffer, int size, IntPtr reserved);

    private static string Indirect(string s)
    {
        if (!s.StartsWith('@')) return s;
        var sb = new StringBuilder(512);
        return SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : s;
    }

    /// <summary>Where a Classes key really lives: per-user classes win over machine classes.</summary>
    private static bool? RealHive(string classesPath)
    {
        using (var u = Hkcu.OpenSubKey(@"Software\Classes\" + classesPath)) if (u != null) return false;
        using (var m = Hklm.OpenSubKey(@"SOFTWARE\Classes\" + classesPath)) if (m != null) return true;
        return null;
    }

    private static RegistryKey? OpenReal(bool machine, string classesPath, bool write = false) =>
        machine ? Hklm.OpenSubKey(@"SOFTWARE\Classes\" + classesPath, write) : Hkcu.OpenSubKey(@"Software\Classes\" + classesPath, write);

    private static bool IsWindows(string? path) => path != null && path.StartsWith(WinDir, StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> Blocked()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { Hklm, Hkcu })
            try { using var k = root.OpenSubKey(BlockedKey); if (k != null) foreach (var n in k.GetValueNames()) set.Add(n); } catch { }
        return set;
    }

    public static List<Entry> Scan()
    {
        var list = new List<Entry>();
        var blocked = Blocked();
        foreach (var (root, _) in Roots)
        {
            // Commands
            foreach (var machine in new[] { false, true })
            {
                using var shell = OpenReal(machine, root + "\\shell");
                if (shell == null) continue;
                foreach (var verb in shell.GetSubKeyNames())
                {
                    if (BuiltInVerbs.Contains(verb) || verb.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase)) continue;
                    if (list.Any(e => e.Kind == Kind.Command && e.Root == root && e.KeyName.Equals(verb, StringComparison.OrdinalIgnoreCase))) continue;   // HKCU copy already listed
                    using var v = shell.OpenSubKey(verb);
                    if (v == null || v.GetValue("ProgrammaticAccessOnly") != null) continue;
                    using var c = v.OpenSubKey("command");
                    var cmd = c?.GetValue("") as string;
                    var exe = WinUtil.ExePath(cmd);
                    string? clsid = null;
                    if (cmd == null) clsid = (v.GetValue("ExplorerCommandHandler") ?? c?.GetValue("DelegateExecute")) as string;
                    var target = exe ?? cmd ?? "";
                    bool broken = exe != null && WinUtil.IsMissing(exe);
                    if (clsid != null)
                    {
                        var dll = ClsidDll(clsid);
                        target = dll ?? clsid;
                        broken = dll != null && WinUtil.IsMissing(dll);
                        if (IsWindows(dll)) continue;
                    }
                    else if (IsWindows(exe) && !broken && !(cmd ?? "").Contains("\\Users\\", StringComparison.OrdinalIgnoreCase) && !(cmd ?? "").Contains("Program Files", StringComparison.OrdinalIgnoreCase)) continue;
                    if (target.Length == 0) continue;
                    var display = Indirect((v.GetValue("MUIVerb") as string) ?? (v.GetValue("") as string) ?? verb).Replace("&", "");
                    list.Add(new Entry(Kind.Command, root, verb, display.Length > 0 ? display : verb, target, machine, v.GetValue("LegacyDisable") != null, broken, null));
                }
            }

            // Shell extensions
            foreach (var machine in new[] { false, true })
            {
                using var h = OpenReal(machine, root + "\\shellex\\ContextMenuHandlers");
                if (h == null) continue;
                foreach (var name in h.GetSubKeyNames())
                {
                    using var k = h.OpenSubKey(name);
                    var clsid = (k?.GetValue("") as string)?.Trim();
                    if (string.IsNullOrEmpty(clsid) || !clsid.StartsWith('{')) clsid = name.StartsWith('{') ? name : null;
                    if (clsid == null) continue;
                    if (list.Any(e => e.Kind == Kind.Extension && e.Root == root && string.Equals(e.Clsid, clsid, StringComparison.OrdinalIgnoreCase))) continue;
                    var dll = ClsidDll(clsid);
                    if (dll == null || IsWindows(dll)) continue;   // Windows' own, or a packaged (Store) extension
                    var display = ClsidName(clsid) ?? name;
                    if (display.StartsWith('{')) display = name.StartsWith('{') ? Path.GetFileNameWithoutExtension(dll) : name;
                    list.Add(new Entry(Kind.Extension, root, name, display, dll, machine, blocked.Contains(clsid), WinUtil.IsMissing(dll), clsid));
                }
            }
        }
        return list;
    }

    private static string? ClsidDll(string clsid)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var k = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view).OpenSubKey($@"CLSID\{clsid}\InprocServer32")
                              ?? RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view).OpenSubKey($@"CLSID\{clsid}\LocalServer32");
                if (k?.GetValue("") is string s && s.Trim().Length > 0) return WinUtil.ExePath(s) ?? Environment.ExpandEnvironmentVariables(s.Trim('"'));
            }
            catch { }
        }
        return null;
    }

    private static string? ClsidName(string clsid)
    {
        try
        {
            using var k = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}");
            var s = k?.GetValue("") as string;
            return string.IsNullOrWhiteSpace(s) ? null : Indirect(s);
        }
        catch { return null; }
    }

    public static bool NeedsAdmin(Entry e) => e.Kind == Kind.Extension || e.Machine;

    /// <summary>Turns entries off or on. Returns the number changed and errors; logs an undo step list.</summary>
    public static FixResult SetEnabled(IEnumerable<Entry> entries, bool enable)
    {
        var errors = new List<string>();
        var steps = new List<string>();
        var names = new List<string>();
        foreach (var e in entries)
        {
            if (e.Disabled != enable) continue;   // already in the wanted state
            if (NeedsAdmin(e) && !Sys.IsAdmin) { errors.Add(Trf("{0}: yönetici modu gerekir", e.Display)); continue; }
            try
            {
                if (e.Kind == Kind.Command)
                {
                    var path = $@"{e.Root}\shell\{e.KeyName}";
                    var full = (e.Machine ? @"SOFTWARE\Classes\" : @"Software\Classes\") + path;
                    using var k = OpenReal(e.Machine, path, write: true) ?? throw new InvalidOperationException(Tr("Anahtar bulunamadı"));
                    if (enable) { k.DeleteValue("LegacyDisable", false); steps.Add(UndoSteps.Step("reg-set", e.Machine ? "HKLM" : "HKCU", full, "LegacyDisable", "")); }
                    else { k.SetValue("LegacyDisable", "", RegistryValueKind.String); steps.Add(UndoSteps.Step("reg-del-value", e.Machine ? "HKLM" : "HKCU", full, "LegacyDisable")); }
                }
                else
                {
                    using var k = Hklm.CreateSubKey(BlockedKey, true);
                    if (enable)
                    {
                        k.DeleteValue(e.Clsid!, false);
                        try { using var u = Hkcu.OpenSubKey(BlockedKey, true); u?.DeleteValue(e.Clsid!, false); } catch { }
                        steps.Add(UndoSteps.Step("reg-set", "HKLM", BlockedKey, e.Clsid!, e.Display));
                    }
                    else { k.SetValue(e.Clsid!, e.Display, RegistryValueKind.String); steps.Add(UndoSteps.Step("reg-del-value", "HKLM", BlockedKey, e.Clsid!)); }
                }
                names.Add(e.Display);
            }
            catch (Exception ex) { errors.Add($"{e.Display}: {ex.Message}"); }
        }
        if (steps.Count > 0)
            ActionLog.Add(ActionKind.Steps, enable ? Trf("Sağ tık menüsünde {0} öğe açıldı", names.Count) : Trf("Sağ tık menüsünde {0} öğe kapatıldı", names.Count),
                string.Join(", ", names.Take(6)), steps);
        return new FixResult(names.Count, errors);
    }

    /// <summary>Deletes broken entries (after exporting each key to a .reg backup).</summary>
    public static FixResult DeleteBroken(IEnumerable<Entry> entries)
    {
        var errors = new List<string>();
        var steps = new List<string>();
        var names = new List<string>();
        foreach (var e in entries.Where(x => x.Broken))
        {
            if (e.Machine && !Sys.IsAdmin) { errors.Add(Trf("{0}: yönetici modu gerekir", e.Display)); continue; }
            var sub = e.Kind == Kind.Command ? $@"{e.Root}\shell\{e.KeyName}" : $@"{e.Root}\shellex\ContextMenuHandlers\{e.KeyName}";
            var reg = (e.Machine ? @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\" : @"HKEY_CURRENT_USER\Software\Classes\") + sub;
            var file = UndoSteps.ExportKey(reg, "menu_" + e.KeyName);
            if (file == null) { errors.Add(Trf("{0}: yedeklenemediği için silinmedi", e.Display)); continue; }
            try
            {
                using var parent = OpenReal(e.Machine, Path.GetDirectoryName(sub)!, write: true);
                parent?.DeleteSubKeyTree(Path.GetFileName(sub), false);
                steps.Add(UndoSteps.Step("reg-import", file));
                names.Add(e.Display);
            }
            catch (Exception ex) { errors.Add($"{e.Display}: {ex.Message}"); }
        }
        if (steps.Count > 0) ActionLog.Add(ActionKind.Steps, Trf("Sağ tık menüsünden {0} bozuk öğe silindi", names.Count), string.Join(", ", names.Take(6)), steps);
        return new FixResult(names.Count, errors);
    }
}
