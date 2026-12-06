using System.IO;
using System.Management;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>Space Windows uses without showing it: restore points, component store, orphaned installer files, search index, system files.</summary>
public static class HiddenSpace
{
    public record Shadow(string Drive, long Used, long Allocated, long Max, long VolumeSize, int Copies);

    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    // ---------------- System restore (shadow copy storage) ----------------

    public static List<Shadow> ShadowStorage()
    {
        var list = new List<Shadow>();
        var volumes = new Dictionary<string, (string drive, long size)>(StringComparer.OrdinalIgnoreCase);
        using (var s = new ManagementObjectSearcher("SELECT DeviceID, DriveLetter, Capacity FROM Win32_Volume"))
            foreach (ManagementObject v in s.Get())
                using (v)
                    volumes[(string)v["DeviceID"]] = ((v["DriveLetter"] as string) ?? "", Convert.ToInt64(v["Capacity"] ?? 0L));
        var copies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using (var s = new ManagementObjectSearcher("SELECT VolumeName FROM Win32_ShadowCopy"))
            foreach (ManagementObject c in s.Get())
                using (c)
                    if (c["VolumeName"] is string vn) copies[vn] = copies.GetValueOrDefault(vn) + 1;
        using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_ShadowStorage"))
        {
            foreach (ManagementObject o in s.Get())
            {
                using (o)
                {
                    var volRef = o["Volume"] as string ?? "";
                    var id = volRef.Contains("DeviceID=\"") ? volRef[(volRef.IndexOf("DeviceID=\"") + 10)..].TrimEnd('"').Replace("\\\\", "\\") : volRef;
                    var (drive, size) = volumes.GetValueOrDefault(id, ("?", 0L));
                    list.Add(new Shadow(drive, Convert.ToInt64(o["UsedSpace"]), Convert.ToInt64(o["AllocatedSpace"]), (long)Math.Min(Convert.ToUInt64(o["MaxSpace"]), long.MaxValue), size, copies.GetValueOrDefault(id)));
                }
            }
        }
        return list;
    }

    /// <summary>Sets the maximum restore-point storage of a drive to a percentage; logs an undo step with the old size.</summary>
    public static string? ResizeShadow(Shadow s, int percent)
    {
        if (!Sys.IsAdmin) return Tr("Bu ayar için yönetici modu gerekir.");
        var d = s.Drive.TrimEnd('\\');
        var r = Shell.Run("vssadmin.exe", $"resize shadowstorage /for={d} /on={d} /maxsize={percent}%", null, 60_000);
        if (r.ExitCode != 0) return r.Output.Trim();
        var old = s.Max >= long.MaxValue / 2 ? "UNBOUNDED" : $"{Math.Max(320, s.Max / 1024 / 1024)}MB";
        ActionLog.Add(ActionKind.Steps, Trf("{0} geri yükleme alanı sınırı %{1} yapıldı", d, percent), Trf("Önceki sınır: {0}", s.Max >= long.MaxValue / 2 ? Tr("sınırsız") : Fmt.Bytes(s.Max)),
            new[] { UndoSteps.Step("run", "vssadmin.exe", $"resize shadowstorage /for={d} /on={d} /maxsize={old}") });
        return null;
    }

    // ---------------- Windows Installer cache ----------------

    public static string InstallerDir => Path.Combine(WinDir, "Installer");

    /// <summary>.msi/.msp files in C:\Windows\Installer that no installed product or patch refers to. Null if the registry couldn't be read.</summary>
    public static List<FileInfo>? InstallerOrphans()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var ud = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData");
            if (ud == null) return null;
            foreach (var sid in ud.GetSubKeyNames())
            {
                using var products = ud.OpenSubKey(sid + @"\Products");
                foreach (var p in products?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var ip = products!.OpenSubKey(p + @"\InstallProperties");
                    if (ip?.GetValue("LocalPackage") is string lp) used.Add(Path.GetFileName(lp));
                }
                using var patches = ud.OpenSubKey(sid + @"\Patches");
                foreach (var p in patches?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var pk = patches!.OpenSubKey(p);
                    if (pk?.GetValue("LocalPackage") is string lp) used.Add(Path.GetFileName(lp));
                }
            }
        }
        catch { return null; }
        if (used.Count == 0) return null;   // something is off: never call everything an orphan
        try
        {
            return new DirectoryInfo(InstallerDir).EnumerateFiles()
                .Where(f => (f.Extension.Equals(".msi", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".msp", StringComparison.OrdinalIgnoreCase)) && !used.Contains(f.Name))
                .ToList();
        }
        catch { return null; }
    }

    /// <summary>Moves orphaned installer files to another folder (not deleted, so a repair that still needs one can be fixed by moving it back).</summary>
    public static FixResult MoveOrphans(List<FileInfo> files, string target)
    {
        if (!Sys.IsAdmin) return new FixResult(0, new() { Tr("Bu işlem için yönetici modu gerekir.") });
        Directory.CreateDirectory(target);
        var steps = new List<string>();
        var errors = new List<string>();
        long bytes = 0;
        foreach (var f in files)
        {
            var dest = Path.Combine(target, f.Name);
            try
            {
                long len = f.Length;
                File.Move(f.FullName, dest);
                steps.Add(UndoSteps.Step("move", dest, f.FullName));
                bytes += len;
            }
            catch (Exception ex) { errors.Add($"{f.Name}: {ex.Message}"); }
        }
        if (steps.Count > 0)
            ActionLog.Add(ActionKind.Steps, Trf("{0} sahipsiz kurulum dosyası taşındı ({1})", steps.Count, Fmt.Bytes(bytes)), target, steps);
        return new FixResult(steps.Count, errors, Trf("✓ {0} dosya taşındı, C: sürücüsünde {1} yer açıldı.", steps.Count, Fmt.Bytes(bytes)));
    }

    // ---------------- Other big system files ----------------

    public static long SearchIndexSize()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Search\Data\Applications\Windows");
        return Directory.Exists(dir) ? WinUtil.FolderSize(dir) : 0;
    }

    public static List<(string name, long size, string note)> SystemFiles()
    {
        var root = Path.GetPathRoot(WinDir)!;
        var list = new List<(string, long, string)>();
        void Add(string file, string note)
        {
            try { var f = new FileInfo(Path.Combine(root, file)); if (f.Exists) list.Add((file, f.Length, note)); } catch { }
        }
        Add("hiberfil.sys", Tr("Hazırda bekletme dosyası. Hazırda bekletmeyi kullanmıyorsan Güç ve Uyku sayfasından kapatılabilir; Hızlı Başlangıç da onu kullanır."));
        Add("pagefile.sys", Tr("Sayfa dosyası (sanal bellek). Windows'un yönetmesine bırakmak en iyisidir; silinmemeli."));
        Add("swapfile.sys", Tr("Store uygulamaları için küçük takas dosyası."));
        return list;
    }
}
