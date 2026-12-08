using System.Diagnostics;
using System.IO;

namespace PCAsistan.Core;

/// <summary>What to look for when recovering deleted files.</summary>
public record RecoverKind(string Key, string Label, string[] Patterns);

/// <summary>
/// Getting back a deleted file: first the places it usually still is (Recycle Bin, Action History, previous versions),
/// then Microsoft's free Windows File Recovery (winfr) with a simple form instead of its command line.
/// </summary>
public static class RecoverService
{
    public const string StoreId = "9N26S50LN705";

    public static readonly RecoverKind[] Kinds =
    {
        new("docs", Tr("Belgeler (Word, Excel, PowerPoint, PDF)"), new[] { "*.docx", "*.doc", "*.xlsx", "*.xls", "*.pptx", "*.pdf", "*.txt", "*.odt" }),
        new("photos", Tr("Fotoğraflar"), new[] { "*.jpg", "*.jpeg", "*.png", "*.heic", "*.gif", "*.bmp", "*.raw", "*.cr2", "*.nef", "*.arw" }),
        new("videos", Tr("Videolar"), new[] { "*.mp4", "*.mov", "*.avi", "*.mkv", "*.wmv" }),
        new("music", Tr("Müzik"), new[] { "*.mp3", "*.wav", "*.flac", "*.m4a" }),
        new("archives", Tr("Arşivler (zip, rar)"), new[] { "*.zip", "*.rar", "*.7z" }),
        new("name", Tr("Adını biliyorum"), Array.Empty<string>()),
        new("folder", Tr("Bir klasördeki her şey"), Array.Empty<string>()),
    };

    public static string? Winfr => Shell.FindOnPath("winfr.exe",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winfr.exe"));

    public record Volume(string Letter, string Label, string Format, long Free, long Size, bool Ssd, bool Removable)
    {
        public string Text => $"{Letter} {(Label.Length > 0 ? Label : Removable ? Tr("USB / kart") : Tr("Yerel disk"))} · {Format}{(Ssd ? " · SSD" : "")} · {Fmt.Bytes(Free)} {Tr("boş")}";
    }

    public static List<Volume> Volumes()
    {
        var ssd = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            // drive letter → disk number → media type (4 = SSD)
            var ssdDisks = new HashSet<string>();
            using (var q = new System.Management.ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk"))
                foreach (System.Management.ManagementObject o in q.Get()) using (o) if (Convert.ToInt32(o["MediaType"] ?? 0) == 4) ssdDisks.Add(o["DeviceId"]?.ToString() ?? "");
            using (var q = new System.Management.ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DriveLetter, DiskNumber FROM MSFT_Partition"))
                foreach (System.Management.ManagementObject o in q.Get())
                    using (o)
                        if (o["DriveLetter"] is char c && c != '\0' && ssdDisks.Contains(o["DiskNumber"]?.ToString() ?? "")) ssd.Add(c.ToString() + ":");
        }
        catch { }
        var list = new List<Volume>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                var letter = d.Name.TrimEnd('\\');
                list.Add(new Volume(letter, d.VolumeLabel, d.DriveFormat, d.AvailableFreeSpace, d.TotalSize, ssd.Contains(letter), d.DriveType == DriveType.Removable));
            }
            catch { }
        }
        return list;
    }

    /// <summary>The winfr arguments for this choice.</summary>
    public static string Args(Volume src, string destFolder, RecoverKind kind, string text, bool extensive)
    {
        var args = $"{src.Letter} \"{destFolder}\" {(extensive ? "/extensive" : "/regular")}";
        IEnumerable<string> filters = kind.Key switch
        {
            "name" => new[] { text.Contains('*') ? text : $"*{text.Trim()}*" },
            "folder" => new[] { FolderFilter(text) },
            _ => kind.Patterns
        };
        foreach (var f in filters.Where(f => f.Length > 0)) args += $" /n \"{f}\"";
        return args;
    }

    /// <summary>"C:\Users\Ali\Desktop\Proje" → "\Users\Ali\Desktop\Proje\" (winfr wants the path without the drive).</summary>
    public static string FolderFilter(string path)
    {
        var p = path.Trim().Trim('"');
        if (p.Length >= 2 && p[1] == ':') p = p[2..];
        if (!p.StartsWith('\\')) p = "\\" + p;
        return p.TrimEnd('\\') + "\\";
    }

    /// <summary>Starts winfr in a console window (it asks its own questions there). Needs admin; asks for it if needed.</summary>
    public static string Start(string winfr, string args, string dest)
    {
        try
        {
            Directory.CreateDirectory(dest);
            Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{winfr}\" {args}\"") { UseShellExecute = true, Verb = Sys.IsAdmin ? "" : "runas" });
            ActionLog.Add(ActionKind.Other, Tr("Dosya kurtarma başlatıldı"), $"winfr {args}");
            return Trf("✓ Kurtarma ayrı bir pencerede başladı. Sorulursa “y” yazıp Enter'a bas. Bulunanlar şu klasöre gelir: {0}", dest);
        }
        catch (System.ComponentModel.Win32Exception) { return Tr("✗ Yönetici izni verilmedi."); }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    public static void InstallWinfr() =>
        Shell.OpenConsole($"winget install --id {StoreId} -s msstore --accept-package-agreements --accept-source-agreements");
}
