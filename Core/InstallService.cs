using System.Text;
using System.Text.RegularExpressions;

namespace PCAsistan.Core;

/// <summary>A popular program that can be installed silently with winget.</summary>
public record CatalogApp(string Category, string Name, string Id, string Note = "", string Source = "winget", string Alias = "");

/// <summary>Setting up a new PC: tick the programs you want, they install one after another without any setup wizard.</summary>
public static class InstallService
{
    public static readonly CatalogApp[] Catalog =
    {
        new("Tarayıcılar", "Google Chrome", "Google.Chrome"),
        new("Tarayıcılar", "Mozilla Firefox", "Mozilla.Firefox"),
        new("Tarayıcılar", "Brave", "Brave.Brave", "Reklam engelleyicili"),
        new("Tarayıcılar", "Opera", "Opera.Opera"),
        new("Tarayıcılar", "Vivaldi", "Vivaldi.Vivaldi"),

        new("İletişim", "WhatsApp", "9NKSQGP7F2NH", "Microsoft Store'dan", "msstore"),
        new("İletişim", "Telegram", "Telegram.TelegramDesktop"),
        new("İletişim", "Discord", "Discord.Discord"),
        new("İletişim", "Zoom", "Zoom.Zoom"),
        new("İletişim", "Microsoft Teams", "Microsoft.Teams"),
        new("İletişim", "Signal", "OpenWhisperSystems.Signal"),

        new("Müzik ve video", "VLC", "VideoLAN.VLC", "Her videoyu oynatır"),
        new("Müzik ve video", "Spotify", "Spotify.Spotify", "Yönetici modunda kurulamaz"),
        new("Müzik ve video", "K-Lite Codec Pack", "CodecGuide.K-LiteCodecPack.Standard"),
        new("Müzik ve video", "OBS Studio", "OBSProject.OBSStudio", "Ekran kaydı, yayın"),
        new("Müzik ve video", "Audacity", "Audacity.Audacity", "Ses düzenleme"),
        new("Müzik ve video", "HandBrake", "HandBrake.HandBrake", "Video dönüştürme"),

        new("Ofis ve belgeler", "LibreOffice", "TheDocumentFoundation.LibreOffice", "Ücretsiz Word/Excel"),
        new("Ofis ve belgeler", "Adobe Acrobat Reader", "Adobe.Acrobat.Reader.64-bit", Alias: "Adobe Acrobat"),
        new("Ofis ve belgeler", "SumatraPDF", "SumatraPDF.SumatraPDF", "Hafif PDF okuyucu"),
        new("Ofis ve belgeler", "Notion", "Notion.Notion"),
        new("Ofis ve belgeler", "Obsidian", "Obsidian.Obsidian"),

        new("Araçlar", "7-Zip", "7zip.7zip", "Zip, rar açar"),
        new("Araçlar", "WinRAR", "RARLab.WinRAR"),
        new("Araçlar", "Notepad++", "Notepad++.Notepad++"),
        new("Araçlar", "PowerToys", "Microsoft.PowerToys"),
        new("Araçlar", "Everything", "voidtools.Everything", "Anında dosya arama"),
        new("Araçlar", "ShareX", "ShareX.ShareX", "Ekran görüntüsü"),
        new("Araçlar", "Greenshot", "Greenshot.Greenshot", "Ekran görüntüsü"),
        new("Araçlar", "qBittorrent", "qBittorrent.qBittorrent"),
        new("Araçlar", "Windows Terminal", "Microsoft.WindowsTerminal"),
        new("Araçlar", "AnyDesk", "AnyDesk.AnyDesk", "Uzaktan bağlantı"),
        new("Araçlar", "TeamViewer", "TeamViewer.TeamViewer", "Uzaktan bağlantı"),

        new("Bulut", "Google Drive", "Google.GoogleDrive"),
        new("Bulut", "Dropbox", "Dropbox.Dropbox"),
        new("Bulut", "OneDrive", "Microsoft.OneDrive", Alias: "Microsoft OneDrive"),

        new("Oyun", "Steam", "Valve.Steam"),
        new("Oyun", "Epic Games", "EpicGames.EpicGamesLauncher"),
        new("Oyun", "GOG Galaxy", "GOG.Galaxy"),
        new("Oyun", "EA app", "ElectronicArts.EADesktop"),
        new("Oyun", "Ubisoft Connect", "Ubisoft.Connect"),
        new("Oyun", "Battle.net", "Blizzard.BattleNet"),

        new("Grafik", "GIMP", "GIMP.GIMP.3"),
        new("Grafik", "Paint.NET", "dotPDN.PaintDotNet"),
        new("Grafik", "Inkscape", "Inkscape.Inkscape"),
        new("Grafik", "Krita", "KDE.Krita"),
        new("Grafik", "Blender", "BlenderFoundation.Blender"),

        new("Geliştirici", "Visual Studio Code", "Microsoft.VisualStudioCode"),
        new("Geliştirici", "Git", "Git.Git"),
        new("Geliştirici", "Python 3.13", "Python.Python.3.13"),
        new("Geliştirici", "Node.js LTS", "OpenJS.NodeJS.LTS", Alias: "Node.js"),
        new("Geliştirici", "Docker Desktop", "Docker.DockerDesktop"),

        new("Güvenlik ve sistem", "Bitwarden", "Bitwarden.Bitwarden", "Şifre yöneticisi"),
        new("Güvenlik ve sistem", "KeePassXC", "KeePassXCTeam.KeePassXC", "Şifre yöneticisi"),
        new("Güvenlik ve sistem", "Malwarebytes", "Malwarebytes.Malwarebytes"),
        new("Güvenlik ve sistem", "CPU-Z", "CPUID.CPU-Z", Alias: "CPUID CPU-Z"),
        new("Güvenlik ve sistem", "HWiNFO", "REALiX.HWiNFO"),
        new("Güvenlik ve sistem", "CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", "Disk sağlığı"),

        new("Oyunlar ve programlar için gerekenler", ".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", Alias: "Microsoft Windows Desktop Runtime - 8"),
        new("Oyunlar ve programlar için gerekenler", "Visual C++ 2015–2022", "Microsoft.VCRedist.2015+.x64", "Birçok oyun ister", Alias: "Microsoft Visual C++ 2015-2022 Redistributable (x64)"),
        new("Oyunlar ve programlar için gerekenler", "Java (Temurin 21)", "EclipseAdoptium.Temurin.21.JRE", Alias: "Eclipse Temurin JRE with Hotspot 21"),
    };

    /// <summary>Catalog ids that are already installed (one "winget list").</summary>
    public static HashSet<string> Installed(out string? error)
    {
        error = null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var winget = UpdatesService.Winget;
        if (winget == null) { error = Tr("winget bulunamadı. Microsoft Store'dan “Uygulama Yükleyicisi”ni (App Installer) kur ya da güncelle."); return set; }
        var r = Shell.Run(winget, "list --accept-source-agreements --disable-interactivity", Encoding.UTF8, 180_000);
        var text = r.Output;
        // names of installed programs: the start of each "winget list" line, and Windows' own list (catches programs
        // installed some other way, e.g. Chrome from its website or VS Code from the Store)
        var names = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        try { names.AddRange(ProgramsService.Load().Select(p => p.Name)); } catch { }
        bool Named(string n) => n.Length > 0 && names.Any(l => Regex.IsMatch(l, "^" + Regex.Escape(n) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase));
        foreach (var a in Catalog)
        {
            bool hit = text.Contains(" " + a.Id + " ", StringComparison.OrdinalIgnoreCase) || text.Contains(" " + a.Id + "\r", StringComparison.OrdinalIgnoreCase)
                || text.Contains(" " + a.Id + "\n", StringComparison.OrdinalIgnoreCase) || Named(a.Name) || Named(a.Alias);
            if (hit) set.Add(a.Id);
        }
        return set;
    }

    /// <summary>Installs one program silently. Returns (ok, message).</summary>
    public static (bool ok, string msg) Install(CatalogApp a, Action<string>? line = null)
    {
        var winget = UpdatesService.Winget;
        if (winget == null) return (false, Tr("winget bulunamadı."));
        var r = Shell.Run(winget, $"install --id {a.Id} -e -s {a.Source} --silent --accept-package-agreements --accept-source-agreements --disable-interactivity",
            Encoding.UTF8, 30 * 60_000, l => { var t = l.Trim(); if (t.Length > 2 && !t.All(c => c is '█' or '▒' or ' ' or '-' or '\\' or '|' or '/')) line?.Invoke(t); });
        var o = r.Output;
        if (r.ExitCode == 0) return (true, Tr("kuruldu"));
        if (o.Contains("already installed", StringComparison.OrdinalIgnoreCase) || o.Contains("zaten yüklü", StringComparison.OrdinalIgnoreCase) || o.Contains("No available upgrade", StringComparison.OrdinalIgnoreCase)
            || unchecked((uint)r.ExitCode) is 0x8A15002B or 0x8A150061)
            return (true, Tr("zaten kurulu"));
        if (unchecked((uint)r.ExitCode) == 0x8A150056) return (false, Tr("yönetici modunda kurulamıyor; PC Asistan'ı normal modda açıp yeniden dene"));
        if (unchecked((uint)r.ExitCode) is 0x80073D02) return (false, Tr("program açık; kapatıp yeniden dene"));
        var last = o.Split('\n').Select(s => s.Trim()).LastOrDefault(s => s.Length > 3 && !s.StartsWith("█")) ?? "";
        return (false, Trf("kurulamadı (kod 0x{0:X8}) {1}", r.ExitCode, last));
    }

    /// <summary>Installs everything in a "new PC package" (programlar.json) in a console window the user can watch.</summary>
    public static string Import(string json)
    {
        var winget = UpdatesService.Winget;
        if (winget == null) return Tr("✗ winget bulunamadı.");
        Shell.OpenConsole($"\"{winget}\" import -i \"{json}\" --accept-package-agreements --accept-source-agreements --ignore-unavailable");
        ActionLog.Add(ActionKind.Other, Tr("Program paketi içe aktarılıyor"), json);
        return Tr("✓ Kurulum ayrı bir pencerede başladı; bitince o pencere sonucu gösterir.");
    }
}
