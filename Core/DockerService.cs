using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCAsistan.Core;

public class DockerContainer
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Image { get; init; } = "";
    public string State { get; init; } = "";
    public string Status { get; init; } = "";
    public string Ports { get; init; } = "";
    public string Created { get; init; } = "";
    public bool Running => State.Equals("running", StringComparison.OrdinalIgnoreCase);
    public string StateText => State switch { "running" => Tr("Çalışıyor"), "exited" => Tr("Durdu"), "paused" => Tr("Duraklatıldı"), "created" => Tr("Oluşturuldu"), "restarting" => Tr("Yeniden başlıyor"), var s => s };
    public string StateColor => Running ? "#3DD68C" : "#9AA0AE";
}

public class DockerImage
{
    public string Id { get; init; } = "";
    public string Repository { get; init; } = "";
    public string Tag { get; init; } = "";
    public string SizeText { get; init; } = "";
    public long Size { get; init; }
    public string Created { get; init; } = "";
    public bool InUse { get; set; }
    public string Name => Repository == "<none>" ? Trf("(adsız) {0}", Id) : $"{Repository}:{Tag}";
    public string UseText => InUse ? Tr("Kullanımda") : Repository == "<none>" ? Tr("Sahipsiz (silinebilir)") : Tr("Kullanılmıyor");
    public string UseColor => InUse ? "#3DD68C" : Repository == "<none>" ? "#FF8A4C" : "#F5B83D";
}

public class DockerUsage
{
    public string Type { get; init; } = "";
    public string Total { get; init; } = "";
    public string Active { get; init; } = "";
    public string Size { get; init; } = "";
    public string Reclaimable { get; init; } = "";
    public string TypeText => Type switch { "Images" => Tr("İmajlar"), "Containers" => Tr("Konteynerler"), "Local Volumes" => Tr("Birimler (volume)"), "Build Cache" => Tr("Derleme önbelleği"), var t => t };
}

/// <summary>Docker CLI üzerinden konteyner, imaj ve disk kullanımı.</summary>
public static class DockerService
{
    public static string? Exe => Shell.FindOnPath("docker.exe", @"C:\Program Files\Docker\Docker\resources\bin\docker.exe");
    public static string DesktopExe => @"C:\Program Files\Docker\Docker\Docker Desktop.exe";
    public static bool DesktopInstalled => File.Exists(DesktopExe);

    private static Shell.Result Run(string args, int timeout = 60_000) => Shell.Run(Exe ?? "docker", args, Encoding.UTF8, timeout);

    public static bool IsRunning()
    {
        if (Exe == null) return false;
        return Run("info --format \"{{.ServerVersion}}\"", 20_000).ExitCode == 0;
    }

    public static void StartDesktop()
    {
        try { Process.Start(new ProcessStartInfo(DesktopExe) { UseShellExecute = true }); } catch { }
    }

    private static IEnumerable<JsonElement> JsonLines(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var l = line.Trim();
            if (!l.StartsWith('{')) continue;
            JsonElement e;
            try { e = JsonDocument.Parse(l).RootElement.Clone(); } catch { continue; }
            yield return e;
        }
    }

    private static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) ? v.ToString() : "";

    public static List<DockerContainer> Containers() =>
        JsonLines(Run("ps -a --no-trunc --format \"{{json .}}\"").Output).Select(e => new DockerContainer
        {
            Id = S(e, "ID")[..Math.Min(12, S(e, "ID").Length)], Name = S(e, "Names"), Image = S(e, "Image"), State = S(e, "State"),
            Status = TrStatus(S(e, "Status")), Ports = S(e, "Ports"), Created = S(e, "RunningFor")
        }).OrderByDescending(c => c.Running).ThenBy(c => c.Name).ToList();

    public static List<DockerImage> Images(List<DockerContainer> containers)
    {
        var used = new HashSet<string>(containers.Select(c => c.Image), StringComparer.OrdinalIgnoreCase);
        return JsonLines(Run("images --format \"{{json .}}\"").Output).Select(e =>
        {
            var img = new DockerImage
            {
                Id = S(e, "ID"), Repository = S(e, "Repository"), Tag = S(e, "Tag"), SizeText = S(e, "Size"), Size = ParseSize(S(e, "Size")), Created = S(e, "CreatedSince")
            };
            img.InUse = used.Contains(img.Name) || (img.Tag == "latest" && used.Contains(img.Repository)) || used.Any(u => u.StartsWith(img.Id, StringComparison.OrdinalIgnoreCase));
            return img;
        }).OrderByDescending(i => i.Size).ToList();
    }

    public static List<DockerUsage> Usage() =>
        JsonLines(Run("system df --format \"{{json .}}\"").Output).Select(e => new DockerUsage
        {
            Type = S(e, "Type"), Total = S(e, "TotalCount"), Active = S(e, "Active"), Size = S(e, "Size"), Reclaimable = S(e, "Reclaimable")
        }).ToList();

    public static string? Container(string verb, DockerContainer c)
    {
        var r = Run($"{verb} {c.Id}", 120_000);
        if (r.ExitCode != 0) return r.Output.Trim();
        if (verb == "rm") ActionLog.Add(ActionKind.Deleted, Trf("Docker konteyneri silindi: {0}", c.Name), c.Image);
        return null;
    }

    public static string? RemoveImage(DockerImage i)
    {
        var r = Run($"rmi {(i.Repository == "<none>" ? i.Id : i.Name)}", 120_000);
        if (r.ExitCode != 0) return r.Output.Trim();
        ActionLog.Add(ActionKind.Deleted, Trf("Docker imajı silindi: {0}", i.Name), i.SizeText);
        return null;
    }

    /// <summary>Durmuş konteynerler, kullanılmayan ağlar, sahipsiz imajlar ve derleme önbelleği. allImages: kullanılmayan tüm imajlar.</summary>
    public static (string? error, string reclaimed) Prune(bool allImages)
    {
        var r = Run("system prune -f" + (allImages ? " -a" : ""), 600_000);
        var m = Regex.Match(r.Output, @"Total reclaimed space:\s*(.+)");
        var rec = m.Success ? m.Groups[1].Value.Trim() : "";
        if (r.ExitCode != 0) return (r.Output.Trim(), rec);
        ActionLog.Add(ActionKind.Deleted, Tr("Docker temizliği") + (allImages ? Tr(" (kullanılmayan tüm imajlar dahil)") : ""), rec);
        return (null, rec);
    }

    private static string TrStatus(string s)
    {
        var m = Regex.Match(s, @"^Up (.+?)( \((\w+)\))?$");
        if (m.Success) return Trf("{0} süredir çalışıyor", TrAgo(m.Groups[1].Value)) + (m.Groups[3].Value == "healthy" ? Tr(" (sağlıklı)") : m.Groups[3].Value == "unhealthy" ? Tr(" (sorunlu)") : "");
        m = Regex.Match(s, @"^Exited \((\d+)\) (.+) ago$");
        if (m.Success) return Trf("{0} önce durdu", TrAgo(m.Groups[2].Value)) + (m.Groups[1].Value != "0" ? Trf(" (hata kodu {0})", m.Groups[1].Value) : "");
        return s;
    }

    private static string TrAgo(string s) => Regex.Replace(s, @"(About an?|an?|\d+|Less than a) (second|minute|hour|day|week|month|year)s?", m =>
    {
        var n = m.Groups[1].Value; var u = m.Groups[2].Value;
        var num = n.StartsWith("Less") ? "1" : char.IsDigit(n[0]) ? n : "1";
        var tu = u switch { "second" => "saniye", "minute" => "dakika", "hour" => "saat", "day" => Tr("gün"), "week" => "hafta", "month" => "ay", _ => Tr("yıl") };
        return $"{num} {tu}";
    });

    private static long ParseSize(string s)
    {
        var m = Regex.Match(s, @"([\d.]+)\s*([kKMGT]?B)");
        if (!m.Success) return 0;
        double v = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return (long)(v * m.Groups[2].Value.ToUpperInvariant() switch { "KB" => 1e3, "MB" => 1e6, "GB" => 1e9, "TB" => 1e12, _ => 1 });
    }
}
