using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class VirtualDisk : Observable
{
    public string Path { get; init; } = "";
    public string Owner { get; init; } = "";
    /// <summary>WSL dağıtım adı (Docker ve diğerleri için boş).</summary>
    public string Distro { get; init; } = "";
    private long _size; public long Size { get => _size; set { Set(ref _size, value); Raise(nameof(SizeText)); } }
    public string SizeText => Fmt.Bytes(Size);
    private string _status = ""; public string Status { get => _status; set => Set(ref _status, value); }
    public string Kind => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
}

/// <summary>WSL ve Docker sanal disklerini bulur ve küçültür (diskpart compact vdisk).</summary>
public static class VirtualDiskService
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetCompressedFileSizeW(string path, out uint high);

    /// <summary>Diskte gerçekten kapladığı alan (seyrek dosyalarda boyuttan küçük olabilir).</summary>
    public static long SizeOnDisk(string path)
    {
        uint low = GetCompressedFileSizeW(path, out uint high);
        if (low == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0)
            try { return new FileInfo(path).Length; } catch { return 0; }
        return ((long)high << 32) | low;
    }

    public static List<VirtualDisk> Find()
    {
        var list = new List<VirtualDisk>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string path, string owner, string distro = "")
        {
            path = path.Replace(@"\\?\", "");
            if (!File.Exists(path) || !seen.Add(path)) return;
            list.Add(new VirtualDisk { Path = path, Owner = owner, Distro = distro, Size = SizeOnDisk(path) });
        }

        // WSL dağıtımları
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            if (lxss != null)
                foreach (var id in lxss.GetSubKeyNames())
                {
                    using var k = lxss.OpenSubKey(id);
                    var name = k?.GetValue("DistributionName") as string ?? "";
                    var basePath = k?.GetValue("BasePath") as string ?? "";
                    var vhd = k?.GetValue("VhdFileName") as string ?? "ext4.vhdx";
                    if (basePath != "") Add(System.IO.Path.Combine(basePath.Replace(@"\\?\", ""), vhd),
                                            name.StartsWith("docker", StringComparison.OrdinalIgnoreCase) ? "Docker Desktop" : $"WSL · {name}",
                                            name.StartsWith("docker", StringComparison.OrdinalIgnoreCase) ? "" : name);
                }
        }
        catch { }

        // Docker Desktop
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var rel in new[] { @"Docker\wsl\disk\docker_data.vhdx", @"Docker\wsl\data\ext4.vhdx", @"Docker\wsl\main\ext4.vhdx", @"Docker\wsl\distro\ext4.vhdx" })
            Add(System.IO.Path.Combine(local, rel), "Docker Desktop");

        // Son taramada görülen diğer sanal diskler
        foreach (var f in ScanStore.Last?.BigFiles.Where(f => f.Ext is ".vhdx" or ".vhd") ?? Enumerable.Empty<FileEntry>())
            Add(f.Path, Tr("Diğer sanal disk"));

        return list.OrderByDescending(v => v.Size).ToList();
    }

    public static bool DockerRunning() =>
        Process.GetProcessesByName("Docker Desktop").Length + Process.GetProcessesByName("com.docker.backend").Length > 0;

    /// <summary>Diski küçültür. Yönetici gerekir. Kazanılan bayt miktarını döndürür.</summary>
    public static long Compact(VirtualDisk d, Action<string> log)
    {
        long before = SizeOnDisk(d.Path);

        if (d.Distro != "")
        {
            log(Trf("[{0}] Kullanılmayan bloklar işaretleniyor (fstrim)…", d.Owner));
            var r = Shell.Run("wsl.exe", $"-d \"{d.Distro}\" -u root fstrim -av", Encoding.Unicode, 300_000);
            log(r.ExitCode == 0 ? Tr("  fstrim tamam.") : Tr("  fstrim atlandı (dağıtım desteklemiyor olabilir)."));
        }

        log(Tr("WSL kapatılıyor (wsl --shutdown)…"));
        Shell.Run("wsl.exe", "--shutdown", Encoding.Unicode, 120_000);
        Thread.Sleep(3000);

        var script = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcasistan_compact.txt");
        File.WriteAllText(script,
            $"select vdisk file=\"{d.Path}\"\r\nattach vdisk readonly\r\ncompact vdisk\r\ndetach vdisk\r\nexit\r\n", Shell.Oem);
        log(Trf("Sıkıştırılıyor: {0} (diskin boyutuna göre birkaç dakika sürebilir)…", d.Path));
        var res = Shell.Run("diskpart.exe", $"/s \"{script}\"", null, 3_600_000, line =>
        {
            if (line.Contains('%') || line.Contains("başar", StringComparison.OrdinalIgnoreCase) || line.Contains("success", StringComparison.OrdinalIgnoreCase))
                log("  " + line.Trim());
        });
        try { File.Delete(script); } catch { }
        if (res.ExitCode != 0)
        {
            // Hata olsa da diskin takılı kalmamasını sağla
            File.WriteAllText(script, $"select vdisk file=\"{d.Path}\"\r\ndetach vdisk\r\nexit\r\n", Shell.Oem);
            Shell.Run("diskpart.exe", $"/s \"{script}\"", null, 60_000);
            try { File.Delete(script); } catch { }
            throw new InvalidOperationException(Tr("diskpart hata verdi:\n") + res.Output.Trim());
        }

        long after = SizeOnDisk(d.Path);
        d.Size = after;
        long gained = Math.Max(0, before - after);
        log(Trf("✓ {0}: {1} → {2}  ({3} kazanıldı)", d.Owner, Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(gained)));
        ActionLog.Add(ActionKind.VhdCompact, Trf("Sanal disk küçültüldü: {0} kazanıldı", Fmt.Bytes(gained)), $"{d.Owner} · {d.Path}");
        return gained;
    }
}
