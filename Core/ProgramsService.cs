using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class InstalledProgram : Observable
{
    public string Name { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public DateTime? InstallDate { get; init; }
    public string InstallLocation { get; init; } = "";
    public string DisplayIcon { get; init; } = "";
    public string UninstallString { get; init; } = "";
    public bool MachineWide { get; init; }
    /// <summary>The program's key under the Uninstall list (in HKLM when MachineWide, else HKCU).</summary>
    public string RegKey { get; init; } = "";

    private long _size; public long Size { get => _size; set { Set(ref _size, value); Raise(nameof(SizeText)); } }
    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "–";
    public string InstallDateText => InstallDate?.ToString("dd.MM.yyyy") ?? "–";

    private DateTime? _lastUsed;
    public DateTime? LastUsed { get => _lastUsed; set { Set(ref _lastUsed, value); Raise(nameof(LastUsedText)); Raise(nameof(LastUsedSort)); Raise(nameof(UsageColor)); } }
    public DateTime LastUsedSort => LastUsed ?? DateTime.MinValue;
    public string LastUsedText => LastUsed is null ? Tr("Bilinmiyor") : Fmt.Ago(LastUsed);
    public string UsageSource { get; set; } = "";
    public string UsageColor => LastUsed is null ? "#9AA0AE"
        : (DateTime.Now - LastUsed.Value).TotalDays > 180 ? "#FF8A4C"
        : (DateTime.Now - LastUsed.Value).TotalDays > 60 ? "#F5B83D" : "#3DD68C";
}

public static class ProgramsService
{
    private static readonly (RegistryKey root, string path, bool machine)[] Keys =
    {
        (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", true),
        (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", true),
        (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", false),
    };

    public static List<InstalledProgram> Load()
    {
        var list = new List<InstalledProgram>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, path, machine) in Keys)
        {
            using var k = root.OpenSubKey(path);
            if (k == null) continue;
            foreach (var sub in k.GetSubKeyNames())
            {
                using var p = k.OpenSubKey(sub);
                if (p == null) continue;
                var name = p.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (Convert.ToInt32(p.GetValue("SystemComponent") ?? 0) == 1) continue;
                if (p.GetValue("ParentKeyName") != null) continue;
                var rt = p.GetValue("ReleaseType") as string;
                if (rt is "Update" or "Hotfix" or "Security Update") continue;
                var uninst = (p.GetValue("UninstallString") as string) ?? "";
                if (uninst == "") continue;
                var version = p.GetValue("DisplayVersion") as string ?? "";
                if (!seen.Add(name + "|" + version)) continue;

                DateTime? date = null;
                if (p.GetValue("InstallDate") is string ds && DateTime.TryParseExact(ds, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d))
                    date = d;

                long size = 0;
                try { size = Convert.ToInt64(p.GetValue("EstimatedSize") ?? 0) * 1024; } catch { }

                list.Add(new InstalledProgram
                {
                    Name = name.Trim(),
                    Publisher = (p.GetValue("Publisher") as string ?? "").Trim(),
                    Version = version,
                    InstallDate = date,
                    InstallLocation = (p.GetValue("InstallLocation") as string ?? "").Trim().Trim('"'),
                    DisplayIcon = CleanExePath(p.GetValue("DisplayIcon") as string ?? ""),
                    UninstallString = uninst,
                    MachineWide = machine,
                    RegKey = path + "\\" + sub,
                    Size = size
                });
            }
        }
        return list.OrderBy(x => x.Name).ToList();
    }

    private static string CleanExePath(string s)
    {
        s = s.Trim();
        int comma = s.LastIndexOf(',');
        if (comma > 2 && !s[(comma + 1)..].Contains('\\')) s = s[..comma];
        return Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'));
    }

    /// <summary>Son kullanım tarihlerini ve eksik boyutları arka planda doldurur.</summary>
    public static void FillUsage(List<InstalledProgram> programs)
    {
        Parallel.ForEach(programs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, p =>
        {
            var (best, src) = LastRun(CandidateExes(p.DisplayIcon, p.InstallLocation), p.Name);
            p.UsageSource = src;
            p.LastUsed = best;

            if (p.Size == 0 && Directory.Exists(p.InstallLocation) && p.InstallLocation.Length > 3)
                p.Size = FolderSize(p.InstallLocation);
        });
    }

    private static readonly Lazy<Dictionary<string, DateTime>> UserAssist = new(ReadUserAssist);
    private static readonly Lazy<Dictionary<string, DateTime>> Prefetch = new(ReadPrefetch);

    /// <summary>Verilen .exe dosyalarından herhangi birinin en son ne zaman çalıştırıldığı.</summary>
    public static (DateTime? time, string source) LastRun(IEnumerable<string> exes, string? shortcutName = null)
    {
        var list = exes.ToList();
        DateTime? best = null; string src = "";
        foreach (var exe in list)
        {
            if (UserAssist.Value.TryGetValue(exe, out var t) && (best == null || t > best)) { best = t; src = Tr("Windows kullanım kaydı"); }
            var pf = Path.GetFileName(exe).ToUpperInvariant();
            if (Prefetch.Value.TryGetValue(pf, out var t2) && (best == null || t2 > best)) { best = t2; src = "Windows Prefetch"; }
        }
        // Kısayol adıyla eşleşme (UserAssist .lnk kayıtları)
        if (shortcutName != null && UserAssist.Value.TryGetValue("lnk:" + shortcutName, out var t3) && (best == null || t3 > best))
        { best = t3; src = Tr("Başlat menüsü"); }

        // Son çare: dosya erişim zamanı. Antivirüs taramaları bu tarihi yeniler, bu yüzden
        // yalnızca eski tarihlere güveniyoruz (uzun süredir dokunulmadığının kanıtı).
        if (best == null)
        {
            foreach (var exe in list)
            {
                try
                {
                    var at = File.GetLastAccessTime(exe);
                    if (at.Year > 2000 && (best == null || at > best)) best = at;
                }
                catch { }
            }
            if (best != null && best > DateTime.Now.AddDays(-14)) best = null;
            else if (best != null) src = Tr("Dosya erişim zamanı (tahmini)");
        }
        return (best, src);
    }

    public static List<string> CandidateExes(string displayIcon, string installLocation)
    {
        var list = new List<string>();
        if (displayIcon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !IsUninstaller(displayIcon))
            list.Add(displayIcon);
        var dir = installLocation;
        if (dir.Length <= 3 && displayIcon.Length > 0) dir = Path.GetDirectoryName(displayIcon) ?? "";
        if (dir.Length > 3 && Directory.Exists(dir))
        {
            try
            {
                var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 2 };
                list.AddRange(Directory.EnumerateFiles(dir, "*.exe", opts).Where(e => !IsUninstaller(e)).Take(40));
            }
            catch { }
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsUninstaller(string path)
    {
        var n = Path.GetFileName(path).ToLowerInvariant();
        return n.StartsWith("unins") || n.Contains("uninstall") || n.Contains("setup") || n.Contains("update") || n.Contains("crashhandler");
    }

    private static long FolderSize(string dir)
    {
        long s = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                s += f.Length;
        }
        catch { }
        return s;
    }

    private static string Rot13(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            sb.Append(c switch
            {
                >= 'a' and <= 'z' => (char)('a' + (c - 'a' + 13) % 26),
                >= 'A' and <= 'Z' => (char)('A' + (c - 'A' + 13) % 26),
                _ => c
            });
        return sb.ToString();
    }

    private static readonly Dictionary<string, string> KnownFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["{6D809377-6AF0-444B-8957-A3773F02200E}"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        ["{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ["{F38BF404-1D43-42F2-9305-67DE0B28FC23}"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        ["{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}"] = Environment.GetFolderPath(Environment.SpecialFolder.System),
        ["{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}"] = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
    };

    /// <summary>Windows'un tuttuğu "program en son ne zaman açıldı" kaydı (yönetici gerektirmez).</summary>
    private static Dictionary<string, DateTime> ReadUserAssist()
    {
        var d = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var ua = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist");
            if (ua == null) return d;
            foreach (var guid in ua.GetSubKeyNames())
            {
                using var count = ua.OpenSubKey(guid + @"\Count");
                if (count == null) continue;
                foreach (var vn in count.GetValueNames())
                {
                    if (count.GetValue(vn) is not byte[] data || data.Length < 68) continue;
                    long ft = BitConverter.ToInt64(data, 60);
                    if (ft <= 0) continue;
                    DateTime t;
                    try { t = DateTime.FromFileTime(ft); } catch { continue; }
                    var name = Rot13(vn);
                    foreach (var (g, path) in KnownFolders)
                        if (name.StartsWith(g, StringComparison.OrdinalIgnoreCase)) { name = path + name[g.Length..]; break; }
                    string key = name;
                    if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                        key = "lnk:" + Path.GetFileNameWithoutExtension(name);
                    if (!d.TryGetValue(key, out var old) || t > old) d[key] = t;
                }
            }
        }
        catch { }
        return d;
    }

    /// <summary>C:\Windows\Prefetch (yalnızca yönetici modunda okunabilir).</summary>
    private static Dictionary<string, DateTime> ReadPrefetch()
    {
        var d = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch");
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.pf"))
            {
                int dash = f.Name.LastIndexOf('-');
                if (dash <= 0) continue;
                var exe = f.Name[..dash].ToUpperInvariant();
                if (!d.TryGetValue(exe, out var old) || f.LastWriteTime > old) d[exe] = f.LastWriteTime;
            }
        }
        catch { }
        return d;
    }

    /// <summary>True while the program's entry is still in Windows' installed programs list.</summary>
    public static bool IsInstalled(InstalledProgram p)
    {
        if (p.RegKey.Length == 0) return false;
        try { using var k = (p.MachineWide ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(p.RegKey); return k != null; }
        catch { return true; }
    }

    public static bool Uninstall(InstalledProgram p)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c \"{p.UninstallString}\"")
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
            return true;
        }
        catch { return false; }
    }
}
