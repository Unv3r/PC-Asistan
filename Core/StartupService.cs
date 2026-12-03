using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class StartupEntry : Observable
{
    public string Name { get; init; } = "";
    public string Command { get; init; } = "";
    public string Location { get; init; } = "";
    public string ExePath { get; init; } = "";
    public string Publisher { get; init; } = "";
    public bool MachineWide { get; init; }
    internal RegistryKey ApprovedRoot { get; init; } = Registry.CurrentUser;
    internal string ApprovedPath { get; init; } = "";
    internal string ApprovedValue { get; init; } = "";

    private bool _enabled; public bool Enabled { get => _enabled; set { Set(ref _enabled, value); Raise(nameof(StateText)); Raise(nameof(StateColor)); } }
    public string StateText => Enabled ? Tr("Açık") : Tr("Kapalı");
    public string StateColor => Enabled ? "#3DD68C" : "#9AA0AE";
    public bool CanChange => !MachineWide || Sys.IsAdmin;
    public string Scope => MachineWide ? Tr("Tüm kullanıcılar") : Tr("Sadece ben");
}

public static class StartupService
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupEntry> Load()
    {
        var list = new List<StartupEntry>();
        void FromRun(RegistryKey root, string path, string approvedSub, bool machine, string loc)
        {
            try
            {
                using var k = root.OpenSubKey(path);
                if (k == null) return;
                foreach (var v in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(v)) continue;
                    var cmd = k.GetValue(v)?.ToString() ?? "";
                    list.Add(Make(v, cmd, loc, machine, root, Approved + approvedSub, v));
                }
            }
            catch { }
        }

        FromRun(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", false, Tr("Kayıt defteri (kullanıcı)"));
        FromRun(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run", true, Tr("Kayıt defteri (sistem)"));
        FromRun(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", true, Tr("Kayıt defteri (sistem, 32 bit)"));

        void FromFolder(string dir, RegistryKey root, bool machine, string loc)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var fn = Path.GetFileName(f);
                if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(Make(Path.GetFileNameWithoutExtension(f), f, loc, machine, root, Approved + "StartupFolder", fn));
            }
        }
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Registry.CurrentUser, false, Tr("Başlangıç klasörü (kullanıcı)"));
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Registry.LocalMachine, true, Tr("Başlangıç klasörü (ortak)"));

        return list.OrderByDescending(e => e.Enabled).ThenBy(e => e.Name).ToList();
    }

    private static StartupEntry Make(string name, string cmd, string loc, bool machine, RegistryKey root, string apPath, string apValue)
    {
        var exe = ExtractExe(cmd);
        string pub = "";
        try { if (File.Exists(exe)) pub = FileVersionInfo.GetVersionInfo(exe).CompanyName ?? ""; } catch { }
        var e = new StartupEntry
        {
            Name = name, Command = cmd, Location = loc, ExePath = exe, Publisher = pub.Trim(), MachineWide = machine,
            ApprovedRoot = root, ApprovedPath = apPath, ApprovedValue = apValue
        };
        e.Enabled = IsEnabled(root, apPath, apValue);
        return e;
    }

    private static string ExtractExe(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            return end > 1 ? cmd[1..end] : cmd.Trim('"');
        }
        int exeIdx = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exeIdx > 0 ? cmd[..(exeIdx + 4)] : cmd.Split(' ')[0];
    }

    private static bool IsEnabled(RegistryKey root, string path, string value)
    {
        try
        {
            using var k = root.OpenSubKey(path);
            if (k?.GetValue(value) is byte[] b && b.Length > 0) return (b[0] & 1) == 0;
        }
        catch { }
        return true;
    }

    /// <summary>Görev Yöneticisi ile aynı yöntem: StartupApproved anahtarı. Geri alınabilir.</summary>
    public static bool SetEnabled(StartupEntry e, bool enabled)
    {
        var rootName = e.ApprovedRoot == Registry.LocalMachine ? "HKLM" : "HKCU";
        if (!SetRaw(rootName, e.ApprovedPath, e.ApprovedValue, enabled)) return false;
        e.Enabled = enabled;
        ActionLog.Add(ActionKind.StartupToggle,
            Trf("Başlangıçta “{0}” {1}", e.Name, (enabled ? Tr("açıldı") : Tr("kapatıldı"))), e.Command,
            new[] { rootName, e.ApprovedPath, e.ApprovedValue, enabled ? "0" : "1" });
        return true;
    }

    /// <summary>StartupApproved değerini yazar (geri alma için de kullanılır).</summary>
    public static bool SetRaw(string rootName, string path, string value, bool enabled)
    {
        try
        {
            var root = rootName == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
            using var k = root.CreateSubKey(path, true);
            var data = new byte[12];
            data[0] = enabled ? (byte)0x02 : (byte)0x03;
            if (!enabled) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
            k.SetValue(value, data, RegistryValueKind.Binary);
            return true;
        }
        catch { return false; }
    }
}
