using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Things that point at programs or files that no longer exist: shortcuts, scheduled tasks, services, firewall rules,
/// "Open with" registrations — plus network profiles not used for a long time. Everything is backed up before removal
/// and can be put back from Action History.
/// </summary>
public static class BrokenEntries
{
    public enum Kind { Shortcut, Task, Service, Firewall, OpenWith, Network }

    public record Item(Kind Kind, string Name, string Target, string Where, bool Machine, string Key, DateTime? When = null, string Extra = "");

    public static string KindText(Kind k) => k switch
    {
        Kind.Shortcut => Tr("Kısayol"),
        Kind.Task => Tr("Zamanlanmış görev"),
        Kind.Service => Tr("Hizmet"),
        Kind.Firewall => Tr("Güvenlik duvarı kuralı"),
        Kind.OpenWith => Tr("“Birlikte aç” kaydı"),
        _ => Tr("Ağ profili")
    };

    private static RegistryKey Hklm => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public const int NetworkAgeDays = 180;

    public static List<Item> Scan(Action<string> progress)
    {
        var list = new List<Item>();
        progress(Tr("Kısayollar kontrol ediliyor…"));
        try { Shortcuts(list); } catch { }
        progress(Tr("Zamanlanmış görevler kontrol ediliyor…"));
        try { Tasks(list); } catch { }
        progress(Tr("Hizmetler kontrol ediliyor…"));
        try { Services(list); } catch { }
        progress(Tr("Güvenlik duvarı kuralları kontrol ediliyor…"));
        try { Firewall(list); } catch { }
        progress(Tr("“Birlikte aç” kayıtları kontrol ediliyor…"));
        try { OpenWith(list); } catch { }
        progress(Tr("Ağ profilleri kontrol ediliyor…"));
        try { Networks(list); } catch { }
        return list;
    }

    // ---------------- Shortcuts ----------------

    private static void Shortcuts(List<Item> list)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var places = new (string dir, string label, bool machine, bool deep)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Tr("Masaüstü"), false, false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), Tr("Ortak masaüstü"), true, false),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), Tr("Başlat menüsü"), false, true),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Tr("Başlat menüsü (tüm kullanıcılar)"), true, true),
            (Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"), Tr("Görev çubuğu"), false, false),
            (Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch"), Tr("Hızlı başlat"), false, false),
        };
        var t = Type.GetTypeFromProgID("WScript.Shell");
        if (t == null) return;
        dynamic shell = Activator.CreateInstance(t)!;
        try
        {
            foreach (var (dir, label, machine, deep) in places)
            {
                if (!Directory.Exists(dir)) continue;
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(dir, "*.lnk", deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).ToList(); } catch { continue; }
                foreach (var f in files)
                {
                    string target;
                    try { dynamic s = shell.CreateShortcut(f); target = (string)s.TargetPath; System.Runtime.InteropServices.Marshal.FinalReleaseComObject(s); }
                    catch { continue; }
                    if (string.IsNullOrWhiteSpace(target) || !WinUtil.IsMissing(target)) continue;
                    list.Add(new Item(Kind.Shortcut, Path.GetFileNameWithoutExtension(f), target, label, machine, f));
                }
            }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    // ---------------- Scheduled tasks ----------------

    private static void Tasks(List<Item> list)
    {
        var t = Type.GetTypeFromProgID("Schedule.Service");
        if (t == null) return;
        dynamic svc = Activator.CreateInstance(t)!;
        svc.Connect();
        var stack = new Stack<dynamic>();
        stack.Push(svc.GetFolder("\\"));
        while (stack.Count > 0)
        {
            var folder = stack.Pop();
            string path = folder.Path;
            if (path.StartsWith("\\Microsoft", StringComparison.OrdinalIgnoreCase)) continue;   // Windows' own tasks
            try { foreach (var sub in folder.GetFolders(0)) stack.Push(sub); } catch { }
            dynamic tasks;
            try { tasks = folder.GetTasks(1); } catch { continue; }   // 1 = include hidden
            foreach (var task in tasks)
            {
                try
                {
                    foreach (var a in task.Definition.Actions)
                    {
                        if ((int)a.Type != 0) continue;   // exec actions only
                        var exe = Environment.ExpandEnvironmentVariables(((string)a.Path ?? "").Trim().Trim('"'));
                        if (!WinUtil.IsMissing(exe)) continue;
                        list.Add(new Item(Kind.Task, (string)task.Name, exe, path, true, (string)task.Path, null, (string)task.Xml));
                        break;
                    }
                }
                catch { }
            }
        }
    }

    // ---------------- Services ----------------

    private static void Services(List<Item> list)
    {
        using var root = Hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (root == null) return;
        foreach (var name in root.GetSubKeyNames())
        {
            try
            {
                using var k = root.OpenSubKey(name);
                if (k?.GetValue("Type") is not int type || (type & 0x30) == 0) continue;   // programs only, not drivers
                if (k.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string img) continue;
                var exe = WinUtil.ExePath(img);
                if (exe == null) continue;
                if (exe.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) exe = WinDir + exe[11..];
                else if (exe.StartsWith(@"\??\")) exe = exe[4..];
                else if (!Path.IsPathRooted(exe)) exe = Path.Combine(WinDir, exe);
                if (!WinUtil.IsMissing(exe)) continue;
                var display = k.GetValue("DisplayName") as string ?? name;
                if (display.StartsWith('@')) display = name;
                list.Add(new Item(Kind.Service, display, exe, name, true, name));
            }
            catch { }
        }
    }

    // ---------------- Firewall rules ----------------

    private const string FirewallKey = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    private static void Firewall(List<Item> list)
    {
        using var k = Hklm.OpenSubKey(FirewallKey);
        if (k == null) return;
        foreach (var id in k.GetValueNames())
        {
            if (k.GetValue(id) is not string data) continue;
            var app = Field(data, "App");
            if (app.Length == 0) continue;
            var exe = Environment.ExpandEnvironmentVariables(app);
            if (!WinUtil.IsMissing(exe)) continue;
            // Windows' own default rules for components it no longer ships (Media Center, Peer Networking…): leave them alone
            if (exe.StartsWith(WinDir, StringComparison.OrdinalIgnoreCase)) continue;
            var name = Field(data, "Name");
            if (name.StartsWith('@') || name.Length == 0) name = Path.GetFileNameWithoutExtension(exe);
            var dir = Field(data, "Dir") == "In" ? Tr("Gelen") : Tr("Giden");
            var action = Field(data, "Action") == "Allow" ? Tr("izin ver") : Tr("engelle");
            list.Add(new Item(Kind.Firewall, name, exe, $"{dir} · {action}", true, id, null, data));
        }
    }

    private static string Field(string data, string name)
    {
        var m = Regex.Match(data, $@"\|{name}=([^|]*)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }

    // ---------------- "Open with" registrations ----------------

    private static void OpenWith(List<Item> list)
    {
        foreach (var machine in new[] { false, true })
        {
            var basePath = machine ? @"SOFTWARE\Classes\Applications" : @"Software\Classes\Applications";
            using var root = machine ? Hklm.OpenSubKey(basePath) : Registry.CurrentUser.OpenSubKey(basePath);
            if (root == null) continue;
            foreach (var app in root.GetSubKeyNames())
            {
                try
                {
                    using var cmd = root.OpenSubKey(app + @"\shell\open\command");
                    var exe = WinUtil.ExePath(cmd?.GetValue("") as string);
                    if (exe == null || !WinUtil.IsMissing(exe)) continue;
                    list.Add(new Item(Kind.OpenWith, app, exe, machine ? Tr("Tüm kullanıcılar") : Tr("Bu kullanıcı"), machine, basePath + "\\" + app));
                }
                catch { }
            }
        }
    }

    // ---------------- Old network profiles ----------------

    private const string ProfilesKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Profiles";

    private static void Networks(List<Item> list)
    {
        using var root = Hklm.OpenSubKey(ProfilesKey);
        if (root == null) return;
        foreach (var guid in root.GetSubKeyNames())
        {
            try
            {
                using var k = root.OpenSubKey(guid);
                if (k == null) continue;
                var name = k.GetValue("ProfileName") as string ?? guid;
                var last = SystemTime(k.GetValue("DateLastConnected") as byte[]);
                if (last == null || (DateTime.Now - last.Value).TotalDays < NetworkAgeDays) continue;
                int nameType = k.GetValue("NameType") is int nt ? nt : 0;
                var type = nameType switch { 71 => Tr("Wi-Fi"), 6 => Tr("Kablolu"), 23 => Tr("VPN"), 243 => Tr("Mobil"), _ => Tr("Ağ") };
                list.Add(new Item(Kind.Network, name, type, guid, true, guid, last, nameType == 71 ? "wifi" : ""));
            }
            catch { }
        }
    }

    private static DateTime? SystemTime(byte[]? b)
    {
        if (b == null || b.Length < 16) return null;
        try { return new DateTime(BitConverter.ToUInt16(b, 0), BitConverter.ToUInt16(b, 2), BitConverter.ToUInt16(b, 6), BitConverter.ToUInt16(b, 8), BitConverter.ToUInt16(b, 10), BitConverter.ToUInt16(b, 12)); }
        catch { return null; }
    }

    // ---------------- Fixing ----------------

    public static FixResult Remove(IEnumerable<Item> items)
    {
        var errors = new List<string>();
        var steps = new List<string>();
        var names = new List<string>();
        var firewallIds = new List<Item>();
        foreach (var it in items)
        {
            if (it.Machine && !Sys.IsAdmin) { errors.Add(Trf("{0}: yönetici modu gerekir", it.Name)); continue; }
            try
            {
                string? step = it.Kind switch
                {
                    Kind.Shortcut => RemoveShortcut(it),
                    Kind.Task => RemoveTask(it),
                    Kind.Service => RemoveService(it),
                    Kind.OpenWith => RemoveKey((it.Machine ? @"HKEY_LOCAL_MACHINE\" : @"HKEY_CURRENT_USER\") + it.Key, it.Machine, it.Key, "openwith"),
                    Kind.Network => RemoveNetwork(it, steps),
                    _ => null
                };
                if (it.Kind == Kind.Firewall) { firewallIds.Add(it); continue; }
                if (step == null) { errors.Add(Trf("{0}: yedeklenemediği için kaldırılmadı", it.Name)); continue; }
                steps.Add(step);
                names.Add(it.Name);
            }
            catch (Exception ex) { errors.Add($"{it.Name}: {ex.Message}"); }
        }

        if (firewallIds.Count > 0)
        {
            var ids = string.Join(",", firewallIds.Select(f => "'" + f.Key.Replace("'", "''") + "'"));
            var r = WinUtil.PowerShell($"Remove-NetFirewallRule -Name {ids}");
            if (r.ExitCode == 0)
            {
                foreach (var f in firewallIds)
                {
                    steps.Add(UndoSteps.Step("reg-set", "HKLM", FirewallKey, f.Key, f.Extra));
                    names.Add(f.Name);
                }
            }
            else errors.Add(Tr("Güvenlik duvarı kuralları kaldırılamadı: ") + r.Output.Trim().Split('\n')[0]);
        }

        if (steps.Count > 0) ActionLog.Add(ActionKind.Steps, Trf("{0} kırık kayıt kaldırıldı", names.Count), string.Join(", ", names.Take(6)) + (names.Count > 6 ? "…" : ""), steps);
        return new FixResult(names.Count, errors);
    }

    private static string RemoveShortcut(Item it)
    {
        var backup = UndoSteps.NewBackupFile("lnk_" + it.Name, "lnk");
        File.Move(it.Key, backup);
        return UndoSteps.Step("move", backup, it.Key);
    }

    private static string? RemoveTask(Item it)
    {
        var file = UndoSteps.NewBackupFile("task_" + it.Name, "xml");
        File.WriteAllText(file, it.Extra, System.Text.Encoding.Unicode);
        var r = Shell.Run("schtasks.exe", $"/Delete /TN \"{it.Key}\" /F", null, 30_000);
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output.Trim());
        return UndoSteps.Step("run", "schtasks.exe", $"/Create /TN \"{it.Key}\" /XML \"{file}\" /F");
    }

    private static string? RemoveService(Item it)
    {
        var file = UndoSteps.ExportKey($@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\{it.Key}", "svc_" + it.Key);
        if (file == null) return null;
        var r = Shell.Run("sc.exe", $"delete \"{it.Key}\"", null, 30_000);
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output.Trim());
        return UndoSteps.Step("reg-import", file);
    }

    private static string? RemoveKey(string regPath, bool machine, string key, string label)
    {
        var file = UndoSteps.ExportKey(regPath, label);
        if (file == null) return null;
        using var parent = (machine ? Hklm : Registry.CurrentUser).OpenSubKey(Path.GetDirectoryName(key)!, true);
        parent?.DeleteSubKeyTree(Path.GetFileName(key), false);
        return UndoSteps.Step("reg-import", file);
    }

    /// <summary>Removes a network profile; a saved Wi-Fi profile's undo step goes straight into <paramref name="steps"/>.</summary>
    private static string? RemoveNetwork(Item it, List<string> steps)
    {
        // Saved Wi-Fi password/profile: export (the key stays encrypted, usable only on this PC), then delete
        if (it.Extra == "wifi")
        {
            var dir = Path.Combine(UndoSteps.BackupDir, "wifi");
            Directory.CreateDirectory(dir);
            var before = Directory.GetFiles(dir).ToHashSet();
            Shell.Run("netsh.exe", $"wlan export profile name=\"{it.Name}\" folder=\"{dir}\"", null, 30_000);
            var exported = Directory.GetFiles(dir).FirstOrDefault(f => !before.Contains(f));
            if (exported != null && Shell.Run("netsh.exe", $"wlan delete profile name=\"{it.Name}\"", null, 30_000).ExitCode == 0)
                steps.Add(UndoSteps.Step("run", "netsh.exe", $"wlan add profile filename=\"{exported}\" user=all"));
        }
        var key = RemoveKey($@"HKEY_LOCAL_MACHINE\{ProfilesKey}\{it.Key}", true, $@"{ProfilesKey}\{it.Key}", "net_" + it.Name);
        return key;
    }
}
