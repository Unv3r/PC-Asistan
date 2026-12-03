using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class Game : Observable
{
    public string Name { get; init; } = "";
    public string Store { get; init; } = "";
    public string InstallDir { get; init; } = "";
    public string Id { get; init; } = "";
    public string Exe { get; init; } = "";
    public string UninstallString { get; init; } = "";
    public string Drive => InstallDir.Length >= 2 ? InstallDir[..2].ToUpperInvariant() : "";

    private long _size; public long Size { get => _size; set { Set(ref _size, value); Raise(nameof(SizeText)); } }
    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "…";
    private DateTime? _last;
    public DateTime? LastPlayed { get => _last; set { Set(ref _last, value); Raise(nameof(LastPlayedText)); Raise(nameof(LastSort)); Raise(nameof(UsageColor)); } }
    public DateTime LastSort => LastPlayed ?? DateTime.MinValue;
    public string LastPlayedText => LastPlayed == null ? Tr("Bilinmiyor") : Fmt.Ago(LastPlayed);
    public string UsageColor => LastPlayed is null ? "#9AA0AE"
        : (DateTime.Now - LastPlayed.Value).TotalDays > 180 ? "#FF8A4C"
        : (DateTime.Now - LastPlayed.Value).TotalDays > 60 ? "#F5B83D" : "#3DD68C";
}

/// <summary>Steam, Epic, GOG ve diğer kurulu oyunları bulur.</summary>
public static class GamesService
{
    public static List<Game> Find()
    {
        var list = new List<Game>();
        try { list.AddRange(Steam()); } catch { }
        try { list.AddRange(Epic()); } catch { }
        try { list.AddRange(Gog()); } catch { }
        try { list.AddRange(Others(list)); } catch { }
        return list.OrderBy(g => g.Name).ToList();
    }

    // ---- Steam ----
    private static readonly Regex KV = new("\"(\\w+)\"\\s+\"([^\"]*)\"", RegexOptions.Compiled);

    private static Dictionary<string, string> ParseFlat(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in KV.Matches(text))
            d.TryAdd(m.Groups[1].Value, m.Groups[2].Value);
        return d;
    }

    public static string? SteamPath()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        var p = (k?.GetValue("SteamPath") as string)?.Replace('/', '\\');
        return p != null && Directory.Exists(p) ? p : null;
    }

    private static IEnumerable<Game> Steam()
    {
        var steam = SteamPath();
        if (steam == null) yield break;
        var libs = new List<string> { steam };
        var lf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
        if (File.Exists(lf))
            foreach (Match m in Regex.Matches(File.ReadAllText(lf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));

        var lastPlayed = SteamLastPlayed(steam);
        foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                Dictionary<string, string> kv;
                try { kv = ParseFlat(File.ReadAllText(acf)); } catch { continue; }
                var id = kv.GetValueOrDefault("appid", "");
                if (id is "228980" or "") continue; // Steamworks ortak dağıtılabilirler
                var dir = Path.Combine(apps, "common", kv.GetValueOrDefault("installdir", ""));
                DateTime? played = null;
                if (long.TryParse(kv.GetValueOrDefault("LastPlayed", "0"), out var lp) && lp > 0) played = DateTimeOffset.FromUnixTimeSeconds(lp).LocalDateTime;
                if (lastPlayed.TryGetValue(id, out var lp2) && (played == null || lp2 > played)) played = lp2;
                long.TryParse(kv.GetValueOrDefault("SizeOnDisk", "0"), out var size);
                yield return new Game
                {
                    Name = kv.GetValueOrDefault("name", id), Store = "Steam", Id = id, InstallDir = dir,
                    Size = size, LastPlayed = played
                };
            }
        }
    }

    /// <summary>userdata\*\config\localconfig.vdf içindeki "LastPlayed" değerleri.</summary>
    private static Dictionary<string, DateTime> SteamLastPlayed(string steam)
    {
        var d = new Dictionary<string, DateTime>();
        var userdata = Path.Combine(steam, "userdata");
        if (!Directory.Exists(userdata)) return d;
        foreach (var cfg in Directory.EnumerateDirectories(userdata).Select(u => Path.Combine(u, @"config\localconfig.vdf")).Where(File.Exists))
        {
            string text;
            try { text = File.ReadAllText(cfg); } catch { continue; }
            // "12345" { ... "LastPlayed" "1700000000" ... }
            foreach (Match m in Regex.Matches(text, "\"(\\d+)\"\\s*\\{[^{}]*?\"LastPlayed\"\\s+\"(\\d+)\"", RegexOptions.Singleline))
            {
                if (long.TryParse(m.Groups[2].Value, out var ts) && ts > 0)
                {
                    var t = DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime;
                    if (!d.TryGetValue(m.Groups[1].Value, out var old) || t > old) d[m.Groups[1].Value] = t;
                }
            }
        }
        return d;
    }

    // ---- Epic Games ----
    private static IEnumerable<Game> Epic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var item in Directory.EnumerateFiles(dir, "*.item"))
        {
            JsonElement j;
            try { j = JsonDocument.Parse(File.ReadAllText(item)).RootElement; } catch { continue; }
            string S(string p) => j.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var install = S("InstallLocation");
            if (install == "" || !Directory.Exists(install)) continue;
            long size = j.TryGetProperty("InstallSize", out var s) && s.TryGetInt64(out var sz) ? sz : 0;
            var exe = S("LaunchExecutable");
            yield return new Game
            {
                Name = S("DisplayName"), Store = "Epic Games", Id = S("AppName"), InstallDir = install,
                Exe = exe == "" ? "" : Path.Combine(install, exe), Size = size
            };
        }
    }

    // ---- GOG ----
    private static IEnumerable<Game> Gog()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (k == null) yield break;
        foreach (var id in k.GetSubKeyNames())
        {
            using var g = k.OpenSubKey(id);
            var path = g?.GetValue("path") as string ?? "";
            if (path == "" || !Directory.Exists(path)) continue;
            yield return new Game
            {
                Name = g?.GetValue("gameName") as string ?? id, Store = "GOG", Id = id, InstallDir = path,
                Exe = g?.GetValue("exe") as string ?? ""
            };
        }
    }

    // ---- Kurulu programlar arasındaki diğer oyunlar (Rockstar, Ubisoft, EA, repack…) ----
    private static IEnumerable<Game> Others(List<Game> known)
    {
        var knownDirs = known.Select(k => k.InstallDir.TrimEnd('\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] publishers = { "Rockstar", "Ubisoft", "Electronic Arts", "EA Games", "Repack", "FitGirl", "KONAMI", "Bandai", "SEGA", "CD PROJEKT", "2K", "Activision", "Riot Games", "Kunos", "SCS Software", "Paradox" };
        foreach (var p in ProgramsService.Load())
        {
            if (p.InstallLocation.Length <= 3 || knownDirs.Contains(p.InstallLocation.TrimEnd('\\'))) continue;
            bool looksGame = publishers.Any(x => p.Publisher.Contains(x, StringComparison.OrdinalIgnoreCase))
                             || p.InstallLocation.Contains(@"\Games\", StringComparison.OrdinalIgnoreCase);
            if (!looksGame || p.Name.Contains("Launcher", StringComparison.OrdinalIgnoreCase)) continue;
            yield return new Game
            {
                Name = p.Name, Store = string.IsNullOrEmpty(p.Publisher) ? Tr("Diğer") : p.Publisher, InstallDir = p.InstallLocation,
                Exe = p.DisplayIcon, UninstallString = p.UninstallString, Size = p.Size
            };
        }
    }

    /// <summary>Eksik boyut ve son oynanma bilgilerini doldurur.</summary>
    public static void Fill(List<Game> games, CancellationToken ct)
    {
        Parallel.ForEach(games, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, g =>
        {
            if (g.LastPlayed == null)
            {
                var exes = new List<string>();
                if (File.Exists(g.Exe)) exes.Add(g.Exe);
                exes.AddRange(ProgramsService.CandidateExes("", g.InstallDir));
                g.LastPlayed = ProgramsService.LastRun(exes, g.Name).time;
            }
            if (g.Size == 0 && Directory.Exists(g.InstallDir)) g.Size = Shell.FolderSize(g.InstallDir, ct);
        });
    }

    public static void Launch(Game g)
    {
        string? target = g.Store switch
        {
            "Steam" => $"steam://rungameid/{g.Id}",
            "Epic Games" => $"com.epicgames.launcher://apps/{g.Id}?action=launch&silent=true",
            _ => File.Exists(g.Exe) ? g.Exe : null
        };
        if (target != null) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    /// <summary>Oyunu kendi mağazasının yöntemiyle kaldırır (kullanıcı onayı mağaza penceresinde istenir).</summary>
    public static string? Uninstall(Game g)
    {
        try
        {
            switch (g.Store)
            {
                case "Steam":
                    Process.Start(new ProcessStartInfo($"steam://uninstall/{g.Id}") { UseShellExecute = true });
                    return null;
                case "Epic Games":
                    Process.Start(new ProcessStartInfo("com.epicgames.launcher://store/library") { UseShellExecute = true });
                    return Tr("Epic Games Launcher açıldı. Kütüphane'de oyunun üzerindeki “…” menüsünden Kaldır'ı seç.");
                default:
                    var p = ProgramsService.Load().FirstOrDefault(x => string.Equals(x.InstallLocation.TrimEnd('\\'), g.InstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                                                                     || x.Name == g.Name);
                    if (p != null && ProgramsService.Uninstall(p)) return null;
                    return Tr("Bu oyun için kaldırma programı bulunamadı. Windows Ayarlar > Uygulamalar'dan kaldırabilirsin.");
            }
        }
        catch (Exception ex) { return ex.Message; }
    }

    public static string MoveHelp(Game g) => g.Store switch
    {
        "Steam" => Tr("Steam'de: Ayarlar > Depolama'yı aç, üstten bu oyunun bulunduğu sürücüyü seç, oyunu işaretle ve “Taşı” ile D: sürücüsüne taşı. (D: sürücüsünde henüz Steam kütüphanesi yoksa aynı ekrandaki “+ Sürücü Ekle” ile oluştur.)"),
        "Epic Games" => Tr("Epic Games Launcher'da doğrudan taşıma yok. En güvenli yol: oyun klasörünü D: sürücüsüne kopyala, Launcher'da oyunu kaldır, sonra Yükle'ye basıp konum olarak D:'deki klasörü seç. Launcher dosyaları doğrular ve yeniden indirmeden devam eder."),
        "GOG" => Tr("GOG Galaxy'de: oyunun sayfasında Ayarlar (dişli) > Yönet > “Kurulumu taşı” seçeneğini kullan."),
        _ => Tr("Bu oyun için güvenli otomatik taşıma yok. En temiz yol: oyunu kaldırıp kurulumu D: sürücüsüne yeniden yapmak.")
    };
}
