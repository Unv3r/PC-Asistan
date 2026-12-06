using System.Globalization;
using System.IO;
using System.Management;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Third-party driver packages kept in the Windows driver store (C:\Windows\System32\DriverStore) and devices that
/// are no longer connected. Every driver update leaves the previous package behind; graphics drivers are 1–2 GB each.
/// Removal uses Windows' own pnputil, which refuses packages a device still uses.
/// </summary>
public static class DriverStore
{
    public record Package(string Oem, string OriginalName, string Provider, string Class, DateTime? Date, Version? Version, string Folder, long Size, bool InUse);
    public record Ghost(string InstanceId, string Name, string Class);

    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static List<Package> Packages(Action<string>? progress = null)
    {
        progress?.Invoke(Tr("Kullanılan sürücüler alınıyor…"));
        var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var s = new ManagementObjectSearcher("SELECT InfName FROM Win32_PnPSignedDriver");
            foreach (ManagementObject o in s.Get()) using (o) if (o["InfName"] is string inf) inUse.Add(inf);
        }
        catch { }

        progress?.Invoke(Tr("Sürücü paketleri okunuyor…"));
        var list = new List<Package>();
        using var infs = Registry.LocalMachine.OpenSubKey(@"SYSTEM\DriverDatabase\DriverInfFiles");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(WinDir, "INF"), "oem*.inf"))
        {
            var oem = Path.GetFileName(file);
            string text;
            try { text = File.ReadAllText(file); } catch { continue; }
            var strings = Strings(text);
            string Field(string name)
            {
                var m = Regex.Match(text, $@"^\s*{name}\s*=\s*(.+?)\s*(;.*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                if (!m.Success) return "";
                var v = m.Groups[1].Value.Trim().Trim('"');
                return Regex.Replace(v, @"%([^%]+)%", x => strings.TryGetValue(x.Groups[1].Value, out var r) ? r : x.Value);
            }
            var ver = Field("DriverVer").Split(',');
            DateTime? date = DateTime.TryParseExact(ver[0].Trim(), new[] { "MM/dd/yyyy", "M/d/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            Version? version = ver.Length > 1 && Version.TryParse(ver[1].Trim(), out var v2) ? v2 : null;

            string active = "";
            try { using var k = infs?.OpenSubKey(oem); active = k?.GetValue("Active") as string ?? ""; } catch { }
            var folder = active.Length > 0 ? Path.Combine(WinDir, "System32", "DriverStore", "FileRepository", active) : "";
            var original = active.Length > 0 ? active[..(active.IndexOf(".inf", StringComparison.OrdinalIgnoreCase) is int i and > 0 ? i + 4 : active.Length)] : oem;
            list.Add(new Package(oem, original, Field("Provider"), Field("Class"), date, version, folder,
                folder.Length > 0 && Directory.Exists(folder) ? WinUtil.FolderSize(folder) : 0, inUse.Contains(oem)));
        }
        return list;
    }

    private static Dictionary<string, string> Strings(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var m = Regex.Match(text, @"^\[Strings\]\s*$(.*?)(^\[|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!m.Success) return d;
        foreach (Match x in Regex.Matches(m.Groups[1].Value, @"^\s*([^=;\s]+)\s*=\s*""?([^""\r\n]*)""?", RegexOptions.Multiline))
            d.TryAdd(x.Groups[1].Value, x.Groups[2].Value.Trim());
        return d;
    }

    /// <summary>True when a newer package of the same driver is in the store (so this one is a leftover from an update).</summary>
    public static bool Superseded(Package p, List<Package> all) =>
        !p.InUse && all.Any(o => o != p && o.OriginalName.Equals(p.OriginalName, StringComparison.OrdinalIgnoreCase)
                                 && o.Provider.Equals(p.Provider, StringComparison.OrdinalIgnoreCase) && Newer(o, p));

    private static bool Newer(Package a, Package b) =>
        a.Version != null && b.Version != null ? a.Version > b.Version : (a.Date ?? DateTime.MinValue) > (b.Date ?? DateTime.MinValue);

    public static List<Ghost> Ghosts()
    {
        var r = WinUtil.PowerShell("Get-PnpDevice | Where-Object { -not $_.Present } | Select-Object InstanceId,FriendlyName,Class | ConvertTo-Json -Compress");
        var list = new List<Ghost>();
        if (r.ExitCode != 0 || r.Output.Trim().Length == 0) return list;
        try
        {
            using var doc = JsonDocument.Parse(r.Output.Trim());
            var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : new List<JsonElement> { doc.RootElement };
            foreach (var e in items)
            {
                string S(string n) => e.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
                var id = S("InstanceId");
                if (id.Length == 0) continue;
                list.Add(new Ghost(id, S("FriendlyName"), S("Class")));
            }
        }
        catch { }
        return list;
    }

    public static FixResult DeletePackages(IEnumerable<Package> packages)
    {
        if (!Sys.IsAdmin) return new FixResult(0, new() { Tr("Sürücü paketlerini kaldırmak için yönetici modu gerekir.") });
        var errors = new List<string>();
        var done = new List<Package>();
        foreach (var p in packages)
        {
            var r = Shell.Run("pnputil.exe", $"/delete-driver {p.Oem}", null, 120_000);
            if (r.ExitCode == 0) done.Add(p);
            else errors.Add($"{p.Oem} ({p.OriginalName}): {r.Output.Trim().Split('\n').LastOrDefault()?.Trim()}");
        }
        if (done.Count > 0)
            ActionLog.Add(ActionKind.Other, Trf("{0} eski sürücü paketi kaldırıldı ({1})", done.Count, Fmt.Bytes(done.Sum(x => x.Size))),
                string.Join(", ", done.Take(6).Select(x => $"{x.OriginalName} {x.Version}")));
        return new FixResult(done.Count, errors, done.Count > 0 ? Trf("✓ {0} paket kaldırıldı, {1} yer açıldı.", done.Count, Fmt.Bytes(done.Sum(x => x.Size))) : null);
    }

    public static FixResult RemoveGhosts(IEnumerable<Ghost> ghosts)
    {
        if (!Sys.IsAdmin) return new FixResult(0, new() { Tr("Aygıt kaydı kaldırmak için yönetici modu gerekir.") });
        var errors = new List<string>();
        var done = new List<Ghost>();
        foreach (var g in ghosts)
        {
            var r = Shell.Run("pnputil.exe", $"/remove-device \"{g.InstanceId}\"", null, 60_000);
            if (r.ExitCode == 0) done.Add(g);
            else errors.Add($"{(g.Name.Length > 0 ? g.Name : g.InstanceId)}: {r.Output.Trim().Split('\n').LastOrDefault()?.Trim()}");
        }
        if (done.Count > 0)
            ActionLog.Add(ActionKind.Other, Trf("{0} bağlı olmayan aygıt kaydı kaldırıldı", done.Count), string.Join(", ", done.Take(6).Select(x => x.Name)));
        return new FixResult(done.Count, errors, done.Count > 0 ? Trf("✓ {0} aygıt kaydı kaldırıldı. Aygıt yeniden takılırsa Windows onu yeniden tanır.", done.Count) : null);
    }
}
