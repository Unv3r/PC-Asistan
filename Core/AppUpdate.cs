using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace PCAsistan.Core;

/// <summary>A newer release on GitHub.</summary>
public record UpdateInfo(string Version, string PageUrl, string AssetName, string DownloadUrl, long Size, string Sha256);

/// <summary>
/// Self-update from GitHub Releases. The release exe is a complete self-contained copy of the app, so updating is:
/// download it, check its SHA-256 against the digest GitHub reports, swap it in for the running exe and restart.
/// </summary>
public static class AppUpdate
{
    public const string Repo = "Unv3r/PC-Asistan";
    public static string ReleasesUrl => $"https://github.com/{Repo}/releases/latest";
    private static string Dir => Path.Combine(History.Dir, "update");

    /// <summary>Latest update found during this session (null = none / not checked).</summary>
    public static UpdateInfo? Available { get; private set; }
    public static event Action<UpdateInfo>? Found;

    public static Version Current => Parse(Installer.Version) ?? new Version(0, 0, 0);

    private static Version? Parse(string s)
    {
        s = s.Trim().TrimStart('v', 'V');
        return System.Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    private static HttpClient Client(TimeSpan timeout)
    {
        var c = new HttpClient { Timeout = timeout };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"PCAsistan/{Installer.Version}");
        return c;
    }

    /// <summary>Asks GitHub for the latest release. Returns it when it is newer than this copy, otherwise null. Throws on network errors.</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var http = Client(TimeSpan.FromSeconds(20));
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var s = AppSettings.Current;
        s.LastUpdateCheck = DateTime.Now;
        s.Save();

        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var v = Parse(tag);
        if (v == null || v <= Current) return null;

        // Prefer the portable exe (same bytes as the Setup one); only accept assets with a published SHA-256
        UpdateInfo? best = null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) continue;
            var info = new UpdateInfo($"{v.Major}.{v.Minor}.{v.Build}", root.GetProperty("html_url").GetString() ?? ReleasesUrl,
                name, a.GetProperty("browser_download_url").GetString() ?? "", a.GetProperty("size").GetInt64(), digest[7..].ToLowerInvariant());
            if (!info.DownloadUrl.StartsWith($"https://github.com/{Repo}/", StringComparison.OrdinalIgnoreCase)) continue;
            if (best == null || name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)) best = info;
        }
        if (best == null) return null;
        Available = best;
        Found?.Invoke(best);
        return best;
    }

    /// <summary>Background check at startup: at most once a day, silently ignores errors.</summary>
    public static async Task AutoCheckAsync()
    {
        var s = AppSettings.Current;
        if (!s.UpdateCheckEnabled) return;
        if (s.LastUpdateCheck is DateTime last && (DateTime.Now - last).TotalHours < 20) return;
        try { await CheckAsync(); } catch { }
    }

    /// <summary>Whether this copy can replace its own exe (a single-file build in a writable folder).</summary>
    public static string? CannotSelfUpdate()
    {
        var exe = Environment.ProcessPath ?? "";
        var dir = Path.GetDirectoryName(exe) ?? "";
        // A development build (PCAsistan.dll next to the exe) can't be replaced by the single-file release
        if (File.Exists(Path.Combine(dir, "PCAsistan.dll"))) return Tr("Bu kopya kaynak koddan derlenmiş; yeni sürümü GitHub'dan indir.");
        try
        {
            var probe = Path.Combine(dir, $".pcasistan-write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch { return Tr("PC Asistan'ın bulunduğu klasöre yazılamıyor; yeni sürümü GitHub'dan indir."); }
        return null;
    }

    /// <summary>Downloads the update and verifies its SHA-256. Returns the file path. Throws on failure.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, IProgress<double>? progress, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Dir);
        var file = Path.Combine(Dir, Path.GetFileName(u.AssetName));
        var part = file + ".part";
        using (var http = Client(TimeSpan.FromMinutes(30)))
        using (var resp = await http.GetAsync(u.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? u.Size;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        string hash;
        await using (var fs = File.OpenRead(part))
            hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        if (hash != u.Sha256)
        {
            try { File.Delete(part); } catch { }
            throw new InvalidOperationException(Tr("İndirilen dosya doğrulanamadı (SHA-256 uyuşmuyor). Hiçbir şey değiştirilmedi."));
        }
        if (File.Exists(file))
        {
            // An earlier download someone started may still be running: use another name instead
            try { File.Delete(file); }
            catch { file = Path.Combine(Dir, $"{Path.GetFileNameWithoutExtension(u.AssetName)}-{DateTime.Now:yyyyMMddHHmmss}.exe"); }
        }
        File.Move(part, file);
        return file;
    }

    /// <summary>
    /// Puts the downloaded copy in place of this exe and starts it; the caller must then exit.
    /// A running exe can't be overwritten but can be renamed, so this copy moves itself aside as PCAsistan.eski*.exe
    /// (deleted by the next start) — the new version doesn't need to know anything about updating. Throws on failure,
    /// leaving the old exe where it was.
    /// </summary>
    public static void ApplyAndRestart(string downloaded, string version)
    {
        var target = Environment.ProcessPath!;
        var dir = Path.GetDirectoryName(target)!;
        var old = Path.Combine(dir, $"PCAsistan.eski{DateTime.Now:yyyyMMddHHmmss}.exe");
        File.Move(target, old);
        try { File.Copy(downloaded, target); }
        catch
        {
            try { if (File.Exists(target)) File.Delete(target); } catch { }
            File.Move(old, target);
            throw;
        }
        if (Installer.RunningInstalled) Installer.SetRegisteredVersion(version, new FileInfo(target).Length);
        Start(target, $"--wait={Environment.ProcessId} --updated" + (Sys.IsAdmin ? " --elevated" : ""));
    }

    private static void Start(string exe, string args)
    {
        try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! }); } catch { }
    }

    /// <summary>Deletes leftovers of a finished update (the downloaded copy can't delete itself).</summary>
    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            var self = Environment.ProcessPath ?? "";
            foreach (var f in Directory.GetFiles(Dir))
                if (!string.Equals(f, self, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(f); } catch { }
        }
        catch { }
    }

    public static void OpenPage(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
