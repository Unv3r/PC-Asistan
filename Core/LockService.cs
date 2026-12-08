using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using EnumerationOptions = System.IO.EnumerationOptions;

namespace PCAsistan.Core;

/// <summary>A program that keeps a file open (so it can't be deleted, renamed or the USB drive ejected).</summary>
public class LockingProcess
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public string Exe { get; set; } = "";
    public string Service { get; init; } = "";
    /// <summary>Restart Manager type: 1 window, 2 other window, 3 service, 4 Explorer, 5 console, 1000 critical.</summary>
    public int Type { get; init; }
    public List<string> Files { get; } = new();

    public bool IsExplorer => Type == 4 || Exe.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase);
    public bool Critical => Type == 1000;
    public string TypeText => IsExplorer ? Tr("Dosya Gezgini") : Type switch { 3 => Tr("Windows hizmeti"), 5 => Tr("Komut penceresi"), 1000 => Tr("Windows'un parçası"), 1 => Tr("Uygulama"), _ => Tr("Arka plan") };
    public string FilesText => Files.Count == 0 ? "" : Files.Count == 1 ? Path.GetFileName(Files[0]) : Trf("{0} ve {1} dosya daha", Path.GetFileName(Files[0]), Files.Count - 1);
}

public record RemovableDrive(string Letter, string Label, long Size)
{
    public string Text => $"{Letter} {(Label.Length > 0 ? Label : Tr("USB sürücü"))} ({Fmt.Bytes(Size)})";
}

/// <summary>"This file is open in another program": which program, closing it, deleting the file afterwards or at the next restart, ejecting a USB drive.</summary>
public static class LockService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RmUniqueProcess { public int Pid; public System.Runtime.InteropServices.ComTypes.FILETIME Start; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RmProcessInfo
    {
        public RmUniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
        public int AppType;
        public uint AppStatus;
        public uint SessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint handle, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint handle);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint handle, uint nFiles, string[]? files, uint nApps, RmUniqueProcess[]? apps, uint nServices, string[]? services);
    [DllImport("rstrtmgr.dll")] private static extern int RmGetList(uint handle, out uint needed, ref uint count, [In, Out] RmProcessInfo[]? info, out uint reasons);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool MoveFileEx(string from, string? to, int flags);

    /// <summary>Processes holding any of these files (one Restart Manager session per batch).</summary>
    private static List<RmProcessInfo> Holders(IReadOnlyList<string> files)
    {
        var res = new List<RmProcessInfo>();
        if (files.Count == 0) return res;
        if (RmStartSession(out var h, 0, new StringBuilder(64)) != 0) return res;
        try
        {
            if (RmRegisterResources(h, (uint)files.Count, files.ToArray(), 0, null, 0, null) != 0) return res;
            uint count = 0;
            int r = RmGetList(h, out var needed, ref count, null, out _);
            if (r == 234 && needed > 0)
            {
                var arr = new RmProcessInfo[needed];
                count = needed;
                if (RmGetList(h, out needed, ref count, arr, out _) == 0) res.AddRange(arr.Take((int)count));
            }
        }
        finally { RmEndSession(h); }
        return res;
    }

    /// <summary>Who keeps this file, or any file in this folder (up to a few thousand files), open.</summary>
    public static List<LockingProcess> Find(string path, Action<string>? progress, CancellationToken ct = default)
    {
        var files = new List<string>();
        if (File.Exists(path)) files.Add(path);
        else if (Directory.Exists(path))
        {
            progress?.Invoke(Tr("Dosyalar listeleniyor…"));
            try
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    files.Add(f);
                    if (files.Count >= 20000 || ct.IsCancellationRequested) break;
                }
            }
            catch { }
        }
        var byPid = new Dictionary<int, LockingProcess>();
        // test each file in small batches so we know which file each program holds
        const int batch = 200;
        for (int i = 0; i < files.Count; i += batch)
        {
            if (ct.IsCancellationRequested) break;
            if (files.Count > batch) progress?.Invoke(Trf("Dosyalar kontrol ediliyor… {0}/{1}", Math.Min(i + batch, files.Count), files.Count));
            var part = files.Skip(i).Take(batch).ToList();
            var holders = Holders(part);
            if (holders.Count == 0) continue;
            foreach (var hp in holders)
            {
                if (!byPid.TryGetValue(hp.Process.Pid, out var lp))
                    byPid[hp.Process.Pid] = lp = new LockingProcess { Pid = hp.Process.Pid, Name = hp.AppName, Service = hp.ServiceName ?? "", Type = hp.AppType };
            }
            // which files: ask file by file only within a batch that has holders
            if (part.Count == 1) { foreach (var hp in holders) byPid[hp.Process.Pid].Files.Add(part[0]); continue; }
            foreach (var f in part)
                foreach (var hp in Holders(new[] { f }))
                    if (byPid.TryGetValue(hp.Process.Pid, out var lp) && lp.Files.Count < 200) lp.Files.Add(f);
        }

        // programs started from inside the folder or drive (Restart Manager misses those that only run from it)
        if (Directory.Exists(path))
        {
            var root = path.TrimEnd('\\') + "\\";
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var exe = p.MainModule?.FileName ?? "";
                    if (exe.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !byPid.ContainsKey(p.Id))
                        byPid[p.Id] = new LockingProcess { Pid = p.Id, Name = p.ProcessName, Exe = exe, Type = 1, Files = { exe } };
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        foreach (var lp in byPid.Values.Where(l => l.Exe.Length == 0))
            try { using var p = Process.GetProcessById(lp.Pid); lp.Exe = p.MainModule?.FileName ?? ""; } catch { }
        return byPid.Values.OrderBy(l => l.Critical).ThenBy(l => l.Name).ToList();
    }

    /// <summary>Asks the program to close (like clicking its X); it can still ask to save.</summary>
    public static bool Close(LockingProcess l, int waitMs = 6000)
    {
        try
        {
            using var p = Process.GetProcessById(l.Pid);
            if (!p.CloseMainWindow()) return false;
            return p.WaitForExit(waitMs);
        }
        catch (ArgumentException) { return true; }
        catch { return false; }
    }

    public static string Kill(LockingProcess l)
    {
        if (l.Critical) return Tr("✗ Bu Windows'un bir parçası; kapatılamaz. Bilgisayarı yeniden başlatınca kilit kalkar.");
        if (l.IsExplorer) return RestartExplorer();
        if (l.Service.Length > 0)
        {
            var err = ServicesService.Stop(l.Service, l.Name);
            return err == null ? Trf("✓ “{0}” hizmeti durduruldu.", l.Name) : "✗ " + err;
        }
        try
        {
            using var p = Process.GetProcessById(l.Pid);
            p.Kill(true);
            p.WaitForExit(5000);
            ActionLog.Add(ActionKind.ProcessKill, Trf("“{0}” kapatıldı (dosya kilidi)", l.Name), l.Exe);
            return Trf("✓ “{0}” kapatıldı.", l.Name);
        }
        catch (ArgumentException) { return Trf("✓ “{0}” zaten kapanmış.", l.Name); }
        catch (Exception ex) { return Trf("✗ “{0}” kapatılamadı: {1}", l.Name, ex.Message); }
    }

    /// <summary>Explorer often holds a file for its thumbnail or preview: restarting it lets go without closing anything else.</summary>
    public static string RestartExplorer()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("explorer")) using (p) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            Thread.Sleep(800);
            if (Process.GetProcessesByName("explorer").Length == 0) Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
            return Tr("✓ Dosya Gezgini yeniden başlatıldı.");
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    /// <summary>Marks a file or folder to be deleted when Windows next starts, before any program can open it. Admin.</summary>
    public static string DeleteOnRestart(string path)
    {
        const int DelayUntilReboot = 4;
        int n = 0, fail = 0;
        void One(string p) { if (MoveFileEx(p, null, DelayUntilReboot)) n++; else fail++; }
        if (Directory.Exists(path))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })) One(f);
                foreach (var d in Directory.EnumerateDirectories(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).OrderByDescending(d => d.Length)) One(d);
            }
            catch { }
            One(path);
        }
        else One(path);
        if (n > 0) ActionLog.Add(ActionKind.Deleted, Trf("Yeniden başlatınca silinecek: {0}", path), path);
        return fail == 0 ? Tr("✓ Bilgisayar yeniden başlayınca silinecek.") : n > 0 ? Trf("Kısmen: {0} öğe işaretlendi, {1} öğe işaretlenemedi.", n, fail) : Tr("✗ İşaretlenemedi (yönetici modu gerekir).");
    }

    /// <summary>USB sticks and external drives.</summary>
    public static List<RemovableDrive> Removable()
    {
        var list = new List<RemovableDrive>();
        var usb = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var q = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_DiskDrive WHERE InterfaceType='USB' OR MediaType LIKE 'Removable%' OR MediaType LIKE 'External%'");
            foreach (ManagementObject d in q.Get())
                using (d)
                foreach (ManagementObject part in d.GetRelated("Win32_DiskPartition"))
                    using (part)
                    foreach (ManagementObject ld in part.GetRelated("Win32_LogicalDisk"))
                        using (ld) usb.Add(ld["DeviceID"]?.ToString() ?? "");
        }
        catch { }
        var sys = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                var letter = d.Name.TrimEnd('\\');
                if (!d.IsReady || letter.Equals(sys, StringComparison.OrdinalIgnoreCase)) continue;
                if (d.DriveType == DriveType.Removable || usb.Contains(letter)) list.Add(new RemovableDrive(letter, d.VolumeLabel, d.TotalSize));
            }
            catch { }
        }
        return list;
    }

    /// <summary>Same as "Eject" in Explorer. Must run on the UI (STA) thread.</summary>
    public static void Eject(string letter)
    {
        var t = Type.GetTypeFromProgID("Shell.Application");
        if (t == null) return;
        dynamic shell = Activator.CreateInstance(t)!;
        try
        {
            var item = shell.Namespace(17).ParseName(letter.TrimEnd('\\') + "\\");
            item?.InvokeVerb("Eject");
        }
        finally { Marshal.ReleaseComObject(shell); }
    }
}
