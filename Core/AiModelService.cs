using System.IO;
using System.Text.Json;

namespace PCAsistan.Core;

public class AiModel : Observable
{
    public string Name { get; init; } = "";
    public string Source { get; init; } = "";
    public string Location { get; init; } = "";
    public long Size { get; set; }
    public DateTime? Downloaded { get; init; }
    /// <summary>Ollama modeli için "ad:etiket" (silme komutu için).</summary>
    public string OllamaTag { get; init; } = "";
    /// <summary>Silinecek klasör/dosyalar (Ollama dışı).</summary>
    public List<string> Targets { get; init; } = new();
    public string SizeText => Fmt.Bytes(Size);
    public string DownloadedText => Downloaded?.ToString("dd.MM.yyyy") ?? "–";
    public string AgeText => Fmt.Ago(Downloaded);
}

/// <summary>Ollama, Hugging Face, LM Studio, GPT4All ve diğer model dosyalarını bulur.</summary>
public static class AiModelService
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static string OllamaDir =>
        Environment.GetEnvironmentVariable("OLLAMA_MODELS") is { Length: > 0 } env ? env : Path.Combine(Home, ".ollama", "models");

    public static string? OllamaExe => Shell.FindOnPath("ollama.exe", Path.Combine(Local, @"Programs\Ollama\ollama.exe"));

    public static List<AiModel> Find(CancellationToken ct)
    {
        var list = new List<AiModel>();
        list.AddRange(FindOllama());
        ct.ThrowIfCancellationRequested();
        list.AddRange(FindHuggingFace(ct));
        ct.ThrowIfCancellationRequested();
        list.AddRange(FindGgufFolders(ct));
        list.AddRange(FindLooseFiles(list));
        return list.Where(m => m.Size > 0).OrderByDescending(m => m.Size).ToList();
    }

    // ---- Ollama ----
    private record Layer(string digest, long size);
    private record Manifest(List<Layer>? layers, Layer? config);

    private static IEnumerable<AiModel> FindOllama()
    {
        var manifests = Path.Combine(OllamaDir, "manifests");
        if (!Directory.Exists(manifests)) yield break;
        foreach (var file in Directory.EnumerateFiles(manifests, "*", SearchOption.AllDirectories))
        {
            Manifest? m = null;
            try { m = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(file)); } catch { }
            if (m?.layers == null) continue;
            // manifests/<registry>/<namespace>/<model>/<tag>
            var rel = Path.GetRelativePath(manifests, file).Split(Path.DirectorySeparatorChar);
            if (rel.Length < 4) continue;
            string ns = rel[^3], model = rel[^2], tag = rel[^1];
            string name = (ns == "library" ? model : $"{ns}/{model}") + ":" + tag;
            yield return new AiModel
            {
                Name = name, Source = "Ollama", OllamaTag = name,
                Location = Path.Combine(OllamaDir, "blobs"),
                Size = m.layers.Sum(l => l.size) + (m.config?.size ?? 0),
                Downloaded = File.GetLastWriteTime(file),
                Targets = new() { file }
            };
        }
    }

    // ---- Hugging Face önbellekleri (hub/models--org--name) ----
    private static IEnumerable<AiModel> FindHuggingFace(CancellationToken ct)
    {
        var hubs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Hub(string p) { if (Directory.Exists(p)) hubs.Add(Path.GetFullPath(p)); }
        Hub(Path.Combine(Home, @".cache\huggingface\hub"));
        if (Environment.GetEnvironmentVariable("HF_HOME") is { Length: > 0 } hf) Hub(Path.Combine(hf, "hub"));
        if (Environment.GetEnvironmentVariable("HF_HUB_CACHE") is { Length: > 0 } hc) Hub(hc);

        // Uygulamaların kendi hf önbellekleri (ör. OmniVoice\hf_cache)
        foreach (var root in new[] { Local, Roaming, Home })
            foreach (var d in SafeDirs(root, 3))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (Directory.EnumerateDirectories(d, "models--*").Any()) Hub(d);
                }
                catch { }
            }

        foreach (var hub in hubs)
            foreach (var m in SafeDirs(hub, 0).Where(x => Path.GetFileName(x).StartsWith("models--") || Path.GetFileName(x).StartsWith("datasets--")))
            {
                var parts = Path.GetFileName(m).Split("--");
                var app = hub.StartsWith(Local, StringComparison.OrdinalIgnoreCase) || hub.StartsWith(Roaming, StringComparison.OrdinalIgnoreCase)
                    ? Path.GetRelativePath(hub.StartsWith(Local, StringComparison.OrdinalIgnoreCase) ? Local : Roaming, hub).Split('\\')[0]
                    : "";
                yield return new AiModel
                {
                    Name = string.Join("/", parts.Skip(1)) + (parts[0] == "datasets" ? Tr(" (veri seti)") : ""),
                    Source = app == "" ? "Hugging Face" : $"Hugging Face · {app}",
                    Location = m,
                    Size = Shell.FolderSize(m, ct),
                    Downloaded = Directory.GetCreationTime(m),
                    Targets = new() { m }
                };
            }
    }

    // ---- LM Studio / GPT4All / Jan klasörleri (.gguf) ----
    private static IEnumerable<AiModel> FindGgufFolders(CancellationToken ct)
    {
        var roots = new (string path, string source)[]
        {
            (Path.Combine(Home, @".lmstudio\models"), "LM Studio"),
            (Path.Combine(Home, @".cache\lm-studio\models"), "LM Studio"),
            (Path.Combine(Local, @"nomic.ai\GPT4All"), "GPT4All"),
            (Path.Combine(Home, @"jan\models"), "Jan"),
        };
        foreach (var (root, source) in roots.Where(r => Directory.Exists(r.path)))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.gguf", SearchOption.AllDirectories).ToList(); } catch { continue; }
            foreach (var g in files.GroupBy(f => Path.GetDirectoryName(f)!))
            {
                ct.ThrowIfCancellationRequested();
                var dir = g.Key;
                bool whole = !string.Equals(dir, root, StringComparison.OrdinalIgnoreCase);
                foreach (var item in whole ? new[] { dir } : g.ToArray())
                {
                    yield return new AiModel
                    {
                        Name = whole ? Path.GetRelativePath(root, dir).Replace('\\', '/') : Path.GetFileName(item),
                        Source = source, Location = item,
                        Size = whole ? Shell.FolderSize(item, ct) : new FileInfo(item).Length,
                        Downloaded = whole ? Directory.GetCreationTime(item) : File.GetCreationTime(item),
                        Targets = new() { item }
                    };
                }
            }
        }
    }

    // ---- Son taramada görülen dağınık büyük model dosyaları ----
    private static IEnumerable<AiModel> FindLooseFiles(List<AiModel> known)
    {
        var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".gguf", ".safetensors", ".ckpt", ".pt", ".pth", ".onnx", ".bin" };
        var knownRoots = known.SelectMany(k => k.Targets).Append(OllamaDir).ToList();
        foreach (var f in ScanStore.Last?.BigFiles ?? new())
        {
            if (f.Size < 200L << 20 || !exts.Contains(f.Ext)) continue;
            if (f.Ext == ".bin" && !f.Name.Contains("model", StringComparison.OrdinalIgnoreCase) && !f.Name.Contains("weights", StringComparison.OrdinalIgnoreCase)) continue;
            if (knownRoots.Any(r => f.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase))) continue;
            yield return new AiModel
            {
                Name = f.Name, Source = Tr("Model dosyası"), Location = f.Path,
                Size = f.Size, Downloaded = f.Created, Targets = new() { f.Path }
            };
        }
    }

    private static IEnumerable<string> SafeDirs(string root, int depth)
    {
        var result = new List<string>();
        void Walk(string d, int lvl)
        {
            IEnumerable<string> subs;
            try { subs = Directory.EnumerateDirectories(d).ToList(); } catch { return; }
            foreach (var s in subs)
            {
                var n = Path.GetFileName(s);
                if (n is "node_modules" or ".git" or "Packages" or "Temp") continue;
                result.Add(s);
                if (lvl < depth) Walk(s, lvl + 1);
            }
        }
        Walk(root, 1);
        return result;
    }

    /// <summary>Modeli kalıcı olarak siler. Hata varsa açıklama döndürür.</summary>
    public static string? Delete(AiModel m)
    {
        if (m.Source == "Ollama")
        {
            var exe = OllamaExe;
            if (exe != null)
            {
                var r = Shell.Run(exe, $"rm {m.OllamaTag}", System.Text.Encoding.UTF8, 120_000);
                if (r.ExitCode == 0) return null;
            }
            return DeleteOllamaManually(m);
        }
        int fail = 0;
        foreach (var t in m.Targets)
        {
            if (File.Exists(t)) { try { File.Delete(t); } catch { fail++; } }
            else fail += Shell.DeleteFolder(t);
        }
        return fail == 0 ? null : Tr("Bazı dosyalar kullanımda olduğu için silinemedi (modeli kullanan program açık olabilir).");
    }

    /// <summary>Ollama yüklü değilse: manifesti ve başka model tarafından kullanılmayan katmanları sil.</summary>
    private static string? DeleteOllamaManually(AiModel m)
    {
        try
        {
            var manifestFile = m.Targets[0];
            var mine = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestFile));
            File.Delete(manifestFile);
            var stillUsed = new HashSet<string>();
            foreach (var other in Directory.EnumerateFiles(Path.Combine(OllamaDir, "manifests"), "*", SearchOption.AllDirectories))
            {
                try
                {
                    var om = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(other));
                    foreach (var l in om?.layers ?? new()) stillUsed.Add(l.digest);
                    if (om?.config != null) stillUsed.Add(om.config.digest);
                }
                catch { }
            }
            var digests = (mine?.layers ?? new()).Select(l => l.digest).Append(mine?.config?.digest ?? "");
            foreach (var d in digests.Where(d => d != "" && !stillUsed.Contains(d)))
            {
                var blob = Path.Combine(OllamaDir, "blobs", d.Replace(':', '-'));
                try { File.Delete(blob); } catch { }
            }
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
