using System.IO;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Which apps used the camera, microphone and location, and when. Windows records this under
/// CapabilityAccessManager\ConsentStore but only shows a fraction of it in Settings.
/// </summary>
public static class Privacy
{
    public record Use(string Capability, string AppId, string Name, bool Packaged, bool Machine, DateTime? Start, DateTime? Stop, bool Allowed, string KeyPath)
    {
        public bool InUse => Start != null && Stop == null;
        public DateTime? Last => Stop ?? Start;
    }

    public static readonly (string key, string label, string settings)[] Capabilities =
    {
        ("webcam", "Kamera", "ms-settings:privacy-webcam"),
        ("microphone", "Mikrofon", "ms-settings:privacy-microphone"),
        ("location", "Konum", "ms-settings:privacy-location"),
        ("graphicsCaptureProgrammatic", "Ekran görüntüsü alma", "ms-settings:privacy-graphicscaptureprogrammatic"),
    };

    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    public static string Label(string cap) => Tr(Capabilities.FirstOrDefault(c => c.key == cap).label ?? cap);

    private static DateTime? Time(object? v)
    {
        if (v is long l && l > 0) try { return DateTime.FromFileTime(l); } catch { }
        return null;
    }

    public static List<Use> Scan()
    {
        var list = new List<Use>();
        foreach (var (cap, _, _) in Capabilities)
        {
            foreach (var machine in new[] { false, true })
            {
                using var root = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(Store + "\\" + cap);
                if (root == null) continue;
                // Store apps: one key per package
                foreach (var pkg in root.GetSubKeyNames())
                {
                    if (pkg == "NonPackaged") continue;
                    using var k = root.OpenSubKey(pkg);
                    if (k == null) continue;
                    var start = Time(k.GetValue("LastUsedTimeStart"));
                    var allowed = !string.Equals(k.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);
                    if (start == null && machine) continue;   // machine-wide entries without use add nothing
                    list.Add(new Use(cap, pkg, WinUtil.AppName(pkg), true, machine, start, start == null ? null : Time(k.GetValue("LastUsedTimeStop")), allowed,
                        Store + "\\" + cap + "\\" + pkg));
                }
                // Desktop programs: key name is the exe path with '#' for '\'
                using var np = root.OpenSubKey("NonPackaged");
                foreach (var app in np?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var k = np!.OpenSubKey(app);
                    if (k == null) continue;
                    var start = Time(k.GetValue("LastUsedTimeStart"));
                    if (start == null) continue;
                    var exe = app.Replace('#', '\\');
                    var name = File.Exists(exe) ? WinUtil.AppName(exe) : Path.GetFileNameWithoutExtension(exe);
                    list.Add(new Use(cap, exe, name, false, machine, start, Time(k.GetValue("LastUsedTimeStop")), true, Store + "\\" + cap + "\\NonPackaged\\" + app));
                }
            }
        }
        // The same app can appear for the user and the machine: keep the most recent
        return list.GroupBy(u => (u.Capability, u.AppId.ToLowerInvariant()))
            .Select(g => g.OrderByDescending(u => u.Last ?? DateTime.MinValue).First())
            .ToList();
    }

    /// <summary>Turns off a Store app's access (the same switch as in Settings). Logged with an undo step.</summary>
    public static FixResult Deny(IEnumerable<Use> uses)
    {
        var steps = new List<string>();
        var errors = new List<string>();
        var names = new List<string>();
        foreach (var u in uses.Where(x => x.Packaged && x.Allowed))
        {
            try
            {
                var path = Store + "\\" + u.Capability + "\\" + u.AppId;
                using var k = Registry.CurrentUser.CreateSubKey(path, true);
                var old = k.GetValue("Value") as string;
                k.SetValue("Value", "Deny", RegistryValueKind.String);
                steps.Add(UndoSteps.Step("reg-set", "HKCU", path, "Value", old ?? "Allow"));
                names.Add($"{u.Name} ({Label(u.Capability)})");
            }
            catch (Exception ex) { errors.Add($"{u.Name}: {ex.Message}"); }
        }
        if (steps.Count > 0)
            ActionLog.Add(ActionKind.Steps, Trf("{0} uygulama izni kapatıldı", steps.Count), string.Join(", ", names.Take(6)), steps);
        return new FixResult(steps.Count, errors);
    }

    /// <summary>
    /// For a desktop program whose exe is gone: true if a newer copy sits next to it
    /// (Discord, Slack and similar keep each version in its own app-x.y.z folder and delete the old one).
    /// </summary>
    public static bool Updated(string exe)
    {
        try
        {
            var dir = Path.GetDirectoryName(exe);
            var root = dir == null ? null : Path.GetDirectoryName(dir);
            if (root == null || !Directory.Exists(root)) return false;
            var name = Path.GetFileName(exe);
            return Directory.EnumerateDirectories(root).Any(d => File.Exists(Path.Combine(d, name))) || File.Exists(Path.Combine(root, name));
        }
        catch { return false; }
    }

    /// <summary>Clears the usage history of desktop programs that are no longer installed.</summary>
    public static FixResult ForgetRemoved(IEnumerable<Use> uses)
    {
        var steps = new List<string>();
        var errors = new List<string>();
        foreach (var u in uses.Where(x => !x.Packaged && !File.Exists(x.AppId)))
        {
            if (u.Machine && !Sys.IsAdmin) { errors.Add(Trf("{0}: yönetici modu gerekir", u.Name)); continue; }
            var reg = (u.Machine ? @"HKEY_LOCAL_MACHINE\" : @"HKEY_CURRENT_USER\") + u.KeyPath;
            var file = UndoSteps.ExportKey(reg, "consent");
            if (file == null) { errors.Add(Trf("{0}: yedeklenemediği için silinmedi", u.Name)); continue; }
            try
            {
                using var parent = (u.Machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(Path.GetDirectoryName(u.KeyPath)!, true);
                parent?.DeleteSubKeyTree(Path.GetFileName(u.KeyPath), false);
                steps.Add(UndoSteps.Step("reg-import", file));
            }
            catch (Exception ex) { errors.Add($"{u.Name}: {ex.Message}"); }
        }
        if (steps.Count > 0)
            ActionLog.Add(ActionKind.Steps, Trf("Kaldırılmış programların {0} izin kaydı silindi", steps.Count), "", steps);
        return new FixResult(steps.Count, errors);
    }
}
