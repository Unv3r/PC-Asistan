using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace PCAsistan.Core;

public enum RelocKind { Folder, Wsl, Docker, Games }

public class RelocCandidate : Observable
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Source { get; init; } = "";
    public RelocKind Kind { get; init; }
    /// <summary>Taşımadan önce kapatılması gereken işlemler.</summary>
    public string[] Processes { get; init; } = Array.Empty<string>();
    public string Distro { get; init; } = "";
    private long _size = -1; public long Size { get => _size; set { Set(ref _size, value); Raise(nameof(SizeText)); } }
    public string SizeText => _size < 0 ? "…" : Fmt.Bytes(_size);
    private string _target = ""; public string Target { get => _target; set { Set(ref _target, value); Raise(nameof(StateText)); Raise(nameof(IsMoved)); } }
    public bool IsMoved => _target != "";
    public string StateText => Kind switch
    {
        RelocKind.Docker => "Docker ayarlarından taşınır",
        RelocKind.Games => "Mağaza uygulamasından taşınır",
        _ => IsMoved ? "→ " + _target : Path.GetPathRoot(Source)?.TrimEnd('\\') + " üzerinde"
    };
}

/// <summary>
/// Büyük klasörleri başka sürücüye taşır ve eski yerine bir bağlantı (junction) bırakır;
/// programlar klasörü hâlâ eski yerinde sanır. Geri alınabilir.
/// </summary>
public static class RelocateService
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static List<RelocCandidate> Candidates()
    {
        var list = new List<RelocCandidate>();
        void F(string name, string desc, string path, params string[] procs)
        {
            if (Directory.Exists(path)) list.Add(new RelocCandidate { Name = name, Description = desc, Source = path, Processes = procs });
        }
        F("İndirilenler", "İndirdiğin dosyalar", Path.Combine(Home, "Downloads"));
        F("Ollama modelleri", "Yerel yapay zekâ modelleri", AiModelService.OllamaDir, "ollama", "ollama app");
        F("Hugging Face önbelleği", "Python/yapay zekâ uygulamalarının indirdiği modeller", Path.Combine(Home, @".cache\huggingface"), "python");
        F("Android emülatörleri", "Android Studio sanal cihazları (AVD)", Path.Combine(Home, @".android\avd"), "qemu-system-x86_64", "emulator", "studio64");
        F("Android SDK", "Android Studio araçları ve sistem kalıpları", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk"), "studio64", "adb", "emulator");
        F("Gradle önbelleği", "Android/Java derleme önbelleği", Path.Combine(Home, ".gradle"), "java", "studio64");
        F("Videolar", "Videolar klasörün", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));

        // WSL dağıtımları
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            foreach (var id in lxss?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var k = lxss!.OpenSubKey(id);
                var name = k?.GetValue("DistributionName") as string;
                var bp = k?.GetValue("BasePath") as string;
                if (name == null || bp == null) continue;
                if (bp.StartsWith(@"\\?\")) bp = bp[4..];
                if (name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new RelocCandidate { Name = "WSL: " + name, Description = "Linux dağıtımının sanal diski", Source = bp, Kind = RelocKind.Wsl, Distro = name });
            }
        }
        catch { }

        var docker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Docker\wsl");
        if (Directory.Exists(docker))
            list.Add(new RelocCandidate { Name = "Docker", Description = "Docker Desktop'ın imaj ve kapsayıcı diski", Source = docker, Kind = RelocKind.Docker });

        foreach (var c in list) c.Target = LinkTarget(c.Source) ?? "";
        return list;
    }

    public static string? LinkTarget(string path)
    {
        try
        {
            var di = new DirectoryInfo(path);
            if (di.Exists && di.Attributes.HasFlag(FileAttributes.ReparsePoint)) return di.LinkTarget;
        }
        catch { }
        return null;
    }

    public static List<DriveInfo> TargetDrives(string source) =>
        DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType == DriveType.Fixed &&
                        !string.Equals(d.Name, Path.GetPathRoot(source), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d.AvailableFreeSpace).ToList();

    public static string DefaultTarget(DriveInfo drive, RelocCandidate c)
    {
        var safe = string.Concat(c.Name.Split(Path.GetInvalidFileNameChars())).Replace(":", "").Trim();
        return Path.Combine(drive.RootDirectory.FullName, "PC Asistan", "Taşınanlar", safe);
    }

    public static List<string> RunningBlockers(RelocCandidate c) =>
        c.Processes.SelectMany(p => { try { return Process.GetProcessesByName(p); } catch { return Array.Empty<Process>(); } })
                   .Select(p => p.ProcessName).Distinct().ToList();

    /// <summary>Klasörü taşır ve bağlantı bırakır. Hata varsa açıklama döndürür; her şey eski haline getirilir.</summary>
    public static string? Move(string source, string target, Action<string> progress, bool log = true)
    {
        source = Path.TrimEndingDirectorySeparator(source);
        target = Path.TrimEndingDirectorySeparator(target);
        if (!Directory.Exists(source)) return "Kaynak klasör bulunamadı.";
        if (LinkTarget(source) != null) return "Bu klasör zaten taşınmış.";
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) return $"Hedef klasör boş değil: {target}";

        progress("Boyut hesaplanıyor…");
        long size = Shell.FolderSize(source);
        var drive = new DriveInfo(Path.GetPathRoot(target)!);
        if (drive.AvailableFreeSpace < size + (1L << 30)) return $"Hedef sürücüde yeterli yer yok ({Fmt.Bytes(size)} gerekiyor).";

        Directory.CreateDirectory(target);
        progress($"Kopyalanıyor ({Fmt.Bytes(size)})…");
        var r = Shell.Run("robocopy.exe", $"\"{source}\" \"{target}\" /E /COPY:DAT /DCOPY:DAT /R:1 /W:1 /XJ /MT:8 /NP /NFL /NDL /NJH",
                          null, 6 * 3600_000);
        if (r.ExitCode >= 8)
        {
            Shell.DeleteFolder(target);
            return "Kopyalama başarısız oldu (bazı dosyalar kullanımda olabilir). Hiçbir şey değiştirilmedi.\n\n" + Tail(r.Output);
        }

        progress("Doğrulanıyor…");
        long copied = Shell.FolderSize(target);
        if (copied < size)
        {
            Shell.DeleteFolder(target);
            return $"Kopyalanan boyut eksik ({Fmt.Bytes(copied)} / {Fmt.Bytes(size)}). Hiçbir şey değiştirilmedi.";
        }

        // Eski klasörü kenara al, bağlantıyı oluştur, sonra eskisini sil
        var old = source + ".pcasistan-eski";
        try { Directory.Move(source, old); }
        catch (Exception ex)
        {
            Shell.DeleteFolder(target);
            return "Klasör şu an kullanımda, taşınamadı. İlgili programı kapatıp tekrar dene.\n" + ex.Message;
        }
        // Junction yönetici izni gerektirmez ve tüm programlar tarafından normal klasör gibi görülür
        var mk = Shell.Run("cmd.exe", $"/c mklink /J \"{source}\" \"{target}\"", null, 30_000);
        if (LinkTarget(source) == null)
        {
            try { if (Directory.Exists(source)) Directory.Delete(source); } catch { }
            Directory.Move(old, source);
            Shell.DeleteFolder(target);
            return "Bağlantı oluşturulamadı. Hiçbir şey değiştirilmedi.\n" + mk.Output;
        }
        progress("Eski kopya siliniyor…");
        Shell.DeleteFolder(old);
        if (log)
            ActionLog.Add(ActionKind.Relocated, $"{Path.GetFileName(source)} → {target} taşındı ({Fmt.Bytes(size)})",
                          $"{source} artık {target} klasörüne bağlantı.", new[] { source, target });
        return null;
    }

    /// <summary>Taşınan klasörü eski yerine geri getirir.</summary>
    public static string? MoveBack(string source, string target, bool log = true)
    {
        if (LinkTarget(source) == null) return "Eski konumda bağlantı yok; klasör zaten geri taşınmış olabilir.";
        if (!Directory.Exists(target)) return "Taşınan klasör bulunamadı: " + target;
        long size = Shell.FolderSize(target);
        var drive = new DriveInfo(Path.GetPathRoot(source)!);
        if (drive.AvailableFreeSpace < size + (1L << 30)) return $"{drive.Name} üzerinde yeterli yer yok ({Fmt.Bytes(size)} gerekiyor).";

        var tmp = source + ".pcasistan-geri";
        Directory.CreateDirectory(tmp);
        var r = Shell.Run("robocopy.exe", $"\"{target}\" \"{tmp}\" /E /COPY:DAT /DCOPY:DAT /R:1 /W:1 /XJ /MT:8 /NP /NFL /NDL /NJH", null, 6 * 3600_000);
        if (r.ExitCode >= 8) { Shell.DeleteFolder(tmp); return "Geri kopyalama başarısız oldu.\n" + Tail(r.Output); }
        try
        {
            Directory.Delete(source);          // yalnızca bağlantıyı siler
            Directory.Move(tmp, source);
        }
        catch (Exception ex) { return "Geri taşıma tamamlanamadı: " + ex.Message + $"\nKopya şurada duruyor: {tmp}"; }
        Shell.DeleteFolder(target);
        if (log) ActionLog.Add(ActionKind.Other, $"{Path.GetFileName(source)} eski yerine geri taşındı", $"{target} → {source}");
        return null;
    }

    /// <summary>WSL dağıtımını wsl --manage --move ile taşır (görünür konsolda).</summary>
    public static void MoveWslInConsole(RelocCandidate c, string target)
    {
        Directory.CreateDirectory(target);
        Shell.OpenConsole($"\"title PC Asistan - WSL tasima & wsl --shutdown & wsl --manage \"{c.Distro}\" --move \"{target}\" & echo. & echo Bitti. Pencereyi kapatabilirsin.\"");
        ActionLog.Add(ActionKind.Other, $"WSL dağıtımı taşıma başlatıldı: {c.Distro} → {target}");
    }

    private static string Tail(string s)
    {
        var lines = s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return string.Join("\n", lines.TakeLast(6));
    }
}
