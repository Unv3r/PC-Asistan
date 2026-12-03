using System.IO;
using System.Text.RegularExpressions;

namespace PCAsistan.Core;

public class DlFile : Observable
{
    public string Path { get; init; } = "";
    public string Name => System.IO.Path.GetFileName(Path);
    public long Size { get; init; }
    public DateTime Date { get; init; }
    /// <summary>İç tür adı (Türkçe anahtar); ekranda <see cref="TypeText"/> gösterilir.</summary>
    public string Type { get; init; } = "";
    public string TypeText => Tr(Type);
    public string Suggestion { get; set; } = "";
    public int Priority { get; set; }   // 0 = öneri yok, yüksek = silinmesi daha güvenli
    public string SizeText => Fmt.Bytes(Size);
    public string DateText => Fmt.Ago(Date);
    private bool _selected; public bool Selected { get => _selected; set => Set(ref _selected, value); }
}

/// <summary>İndirilenler klasöründeki gereksiz dosyaları (kurulmuş programların kurulum dosyaları, arşivler, yarım indirmeler) bulur.</summary>
public static class DownloadsService
{
    public static string Folder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".exe"] = "Kurulum", [".msi"] = "Kurulum", [".msix"] = "Kurulum", [".msixbundle"] = "Kurulum", [".appx"] = "Kurulum", [".appxbundle"] = "Kurulum",
        [".zip"] = "Arşiv", [".rar"] = "Arşiv", [".7z"] = "Arşiv", [".tar"] = "Arşiv", [".gz"] = "Arşiv", [".xz"] = "Arşiv", [".bz2"] = "Arşiv",
        [".iso"] = "Disk kalıbı", [".img"] = "Disk kalıbı",
        [".torrent"] = "Torrent",
        [".crdownload"] = "Yarım indirme", [".part"] = "Yarım indirme", [".partial"] = "Yarım indirme", [".download"] = "Yarım indirme", [".opdownload"] = "Yarım indirme",
        [".apk"] = "Android", [".xapk"] = "Android",
        [".pdf"] = "Belge", [".docx"] = "Belge", [".doc"] = "Belge", [".xlsx"] = "Belge", [".xls"] = "Belge", [".pptx"] = "Belge", [".txt"] = "Belge", [".csv"] = "Belge",
        [".jpg"] = "Resim", [".jpeg"] = "Resim", [".png"] = "Resim", [".gif"] = "Resim", [".webp"] = "Resim", [".heic"] = "Resim", [".svg"] = "Resim",
        [".mp4"] = "Video", [".mkv"] = "Video", [".avi"] = "Video", [".mov"] = "Video", [".webm"] = "Video",
        [".mp3"] = "Müzik", [".wav"] = "Müzik", [".flac"] = "Müzik", [".m4a"] = "Müzik",
    };

    public static string TypeOf(string ext) => Types.TryGetValue(ext, out var t) ? t : "Diğer";

    /// <summary>Türlere göre klasörlemede kullanılan alt klasör adları.</summary>
    public static string FolderFor(string type) => type switch
    {
        "Kurulum" or "Android" => Tr("Kurulum dosyaları"),
        "Arşiv" or "Disk kalıbı" => Tr("Arşivler"),
        "Belge" => Tr("Belgeler"),
        "Resim" => Tr("Resimler"),
        "Video" => Tr("Videolar"),
        "Müzik" => Tr("Müzik"),
        "Torrent" => Tr("Torrentler"),
        _ => ""
    };

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup", "install", "installer", "x64", "x86", "win", "win64", "win32", "windows", "amd64", "arm64", "the", "and", "for", "edition",
        "full", "free", "latest", "update", "version", "release", "portable", "oyun", "oyunu", "indir", "download", "pc", "game", "repack",
        "microsoft", "update", "client", "launcher", "tr", "en", "multi", "build", "final", "deluxe"
    };

    private static List<string> Tokens(string s) =>
        Regex.Split(s.ToLowerInvariant(), @"[^\p{L}\p{N}]+")
             .Where(t => t.Length >= 3 && !Stop.Contains(t) && !t.All(char.IsDigit) && !Regex.IsMatch(t, @"^v?\d+(\.\d+)*$"))
             .Distinct().ToList();

    public static List<DlFile> Analyze(CancellationToken ct, Action<string>? progress = null)
    {
        var files = new List<DlFile>();
        if (!Directory.Exists(Folder)) return files;
        foreach (var fi in new DirectoryInfo(Folder).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 2 }))
        {
            ct.ThrowIfCancellationRequested();
            files.Add(new DlFile { Path = fi.FullName, Size = fi.Length, Date = fi.LastWriteTime > fi.CreationTime ? fi.LastWriteTime : fi.CreationTime, Type = TypeOf(fi.Extension) });
        }

        progress?.Invoke(Tr("Kurulu programlar ve oyunlarla karşılaştırılıyor…"));
        var installed = new List<(string name, List<string> tokens)>();
        try { installed.AddRange(ProgramsService.Load().Select(p => (p.Name, Tokens(p.Name)))); } catch { }
        try { installed.AddRange(GamesService.Find().Select(g => (g.Name, Tokens(g.Name)))); } catch { }
        installed = installed.Where(i => i.tokens.Count > 0).ToList();

        var now = DateTime.Now;
        foreach (var f in files)
        {
            double age = (now - f.Date).TotalDays;
            switch (f.Type)
            {
                case "Yarım indirme":
                    if (age > 1) { f.Suggestion = Tr("Yarım kalmış indirme"); f.Priority = 3; }
                    break;
                case "Kurulum" or "Arşiv" or "Disk kalıbı" or "Android":
                {
                    // Arşivlerde ad benzerliği zayıf kanıttır (ör. bir projenin simge paketi): yalnızca büyük arşivleri (oyun/program kurulumları) eşleştir
                    bool canMatch = f.Type is "Kurulum" or "Android" || f.Size > 200L << 20;
                    var match = canMatch ? Match(System.IO.Path.GetFileNameWithoutExtension(f.Name), installed) : null;
                    if (match != null && age > 3) { f.Suggestion = Trf("Kurulu görünüyor: {0}", match); f.Priority = f.Type == "Kurulum" ? 3 : 2; }
                    else if (f.Type == "Kurulum" && age > 30) { f.Suggestion = Trf("Eski kurulum dosyası ({0})", Fmt.Ago(f.Date)); f.Priority = 2; }
                    else if (age > 180 && f.Size > 100L << 20) { f.Suggestion = Tr("6 aydan eski büyük dosya"); f.Priority = 1; }
                    break;
                }
                case "Torrent":
                    if (age > 7) { f.Suggestion = Tr("Torrent dosyası (indirme bittiyse gereksiz)"); f.Priority = 2; }
                    break;
            }
        }

        // " (1)" kopyaları: aynı boyutta asıl dosya varsa
        // Yalnızca aynı klasördeki ve en az birinin adında "(n)" eki olan dosyalar: farklı proje klasörlerindeki aynı adlı dosyalar kopya sayılmaz
        var byKey = files.GroupBy(f => (System.IO.Path.GetDirectoryName(f.Path), Regex.Replace(f.Name, @" \(\d+\)(?=\.[^.]+$)", ""), f.Size))
                         .Where(g => g.Count() > 1 && g.Any(f => Regex.IsMatch(f.Name, @" \(\d+\)(?=\.[^.]+$)")));
        foreach (var g in byKey)
            foreach (var dup in g.OrderBy(f => Regex.IsMatch(f.Name, @" \(\d+\)(?=\.[^.]+$)")).ThenBy(f => f.Date).Skip(1))
                if (dup.Priority < 3) { dup.Suggestion = Tr("Aynı dosya birden fazla indirilmiş"); dup.Priority = 3; }

        foreach (var f in files) f.Selected = f.Priority >= 2;
        return files.OrderByDescending(f => f.Priority).ThenByDescending(f => f.Size).ToList();
    }

    private static string? Match(string fileName, List<(string name, List<string> tokens)> installed)
    {
        var ft = Tokens(fileName);
        if (ft.Count == 0) return null;
        string? best = null; double bestScore = 0;
        foreach (var (name, tokens) in installed)
        {
            int common = tokens.Count(t => ft.Contains(t));
            if (common == 0) continue;
            // Program adındaki anlamlı sözcüklerin çoğu dosya adında geçmeli
            double score = (double)common / tokens.Count;
            bool strong = common >= 2 || (tokens.Count == 1 && tokens[0].Length >= 5);
            if (strong && score >= 0.6 && score > bestScore) { bestScore = score; best = name; }
        }
        return best;
    }

    /// <summary>Dosyaları türlerine göre alt klasörlere taşır. (kaynak, hedef) çiftlerini döndürür.</summary>
    public static List<(string from, string to)> Organize(IEnumerable<DlFile> files)
    {
        var moved = new List<(string, string)>();
        foreach (var f in files)
        {
            var sub = FolderFor(f.Type);
            if (sub == "" || !string.Equals(System.IO.Path.GetDirectoryName(f.Path), Folder, StringComparison.OrdinalIgnoreCase)) continue;
            var dir = System.IO.Path.Combine(Folder, sub);
            Directory.CreateDirectory(dir);
            var to = System.IO.Path.Combine(dir, f.Name);
            int n = 2;
            while (File.Exists(to)) to = System.IO.Path.Combine(dir, $"{System.IO.Path.GetFileNameWithoutExtension(f.Name)} ({n++}){System.IO.Path.GetExtension(f.Name)}");
            try { File.Move(f.Path, to); moved.Add((f.Path, to)); } catch { }
        }
        return moved;
    }
}
