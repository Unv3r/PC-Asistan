using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PCAsistan.Core;

public record InfoRow(string Key, string Value);

public class PhysicalDiskInfo
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Size { get; set; } = "";
    public string Health { get; set; } = Tr("Bilinmiyor");
    public string HealthColor { get; set; } = "#9AA0AE";
    public string Details { get; set; } = "";
}

public class VolumeInfo
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public long Total { get; set; }
    public long Free { get; set; }
    public long Used => Total - Free;
    public double Percent => Total == 0 ? 0 : Used * 100.0 / Total;
    public string Summary => Trf("{0} boş / {1}", Fmt.Bytes(Free), Fmt.Bytes(Total));
    public string Title => string.IsNullOrWhiteSpace(Label) ? Name : $"{Label} ({Name.TrimEnd('\\')})";
    public string BarColor => Percent >= 90 ? "#FF5D6C" : Percent >= 75 ? "#F5B83D" : "#4F8CFF";
    public string Trend { get; set; } = "";
}

public class HardwareSnapshot
{
    public string ComputerName { get; set; } = Environment.MachineName;
    public string Os { get; set; } = "";
    public string CpuName { get; set; } = "";
    public int Cores { get; set; }
    public int Threads { get; set; }
    public long TotalRam { get; set; }
    public DateTime? BootTime { get; set; }
    public List<InfoRow> Rows { get; } = new();
    public List<PhysicalDiskInfo> Disks { get; } = new();
    public int? BatteryHealthPercent { get; set; }
}

public static class SystemInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    public static (long total, long avail) Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        return ((long)m.ullTotalPhys, (long)m.ullAvailPhys);
    }

    private static long _pIdle, _pKernel, _pUser;
    /// <summary>Son çağrıdan bu yana toplam CPU kullanımı (%).</summary>
    public static double CpuPercent()
    {
        GetSystemTimes(out var idle, out var kernel, out var user);
        long dIdle = idle - _pIdle, dTotal = (kernel - _pKernel) + (user - _pUser);
        bool first = _pKernel == 0;
        _pIdle = idle; _pKernel = kernel; _pUser = user;
        if (first || dTotal <= 0) return 0;
        return Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100);
    }

    private static long _pRx, _pTx; private static DateTime _pNet;
    /// <summary>Saniyedeki indirme / yükleme (bayt).</summary>
    public static (double down, double up) Network()
    {
        long rx = 0, tx = 0;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            try { var s = ni.GetIPStatistics(); rx += s.BytesReceived; tx += s.BytesSent; } catch { }
        }
        var now = DateTime.UtcNow;
        double secs = (now - _pNet).TotalSeconds;
        (double, double) r = _pNet == default || secs <= 0 ? (0, 0) : (Math.Max(0, (rx - _pRx) / secs), Math.Max(0, (tx - _pTx) / secs));
        _pRx = rx; _pTx = tx; _pNet = now;
        return r;
    }

    public static List<VolumeInfo> Volumes() =>
        DriveInfo.GetDrives()
            .Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable))
            .Select(d => new VolumeInfo { Name = d.Name, Label = d.VolumeLabel, Total = d.TotalSize, Free = d.AvailableFreeSpace })
            .ToList();

    private static IEnumerable<ManagementObject> Wmi(string query, string scope = @"root\cimv2")
    {
        var list = new List<ManagementObject>();
        try
        {
            using var s = new ManagementObjectSearcher(scope, query);
            foreach (ManagementObject o in s.Get()) list.Add(o);
        }
        catch { }
        return list;
    }

    private static string S(ManagementObject o, string p) { try { return o[p]?.ToString()?.Trim() ?? ""; } catch { return ""; } }
    private static long L(ManagementObject o, string p) { try { return Convert.ToInt64(o[p] ?? 0); } catch { return 0; } }

    public static HardwareSnapshot Load()
    {
        var h = new HardwareSnapshot();
        h.TotalRam = Memory().total;

        foreach (var o in Wmi("SELECT Caption, Version, BuildNumber, LastBootUpTime, InstallDate, OSArchitecture FROM Win32_OperatingSystem"))
        {
            h.Os = $"{S(o, "Caption").Replace("Microsoft ", "")} ({S(o, "OSArchitecture")})";
            h.Rows.Add(new(Tr("İşletim sistemi"), h.Os));
            h.Rows.Add(new(Tr("Sürüm"), Trf("{0} (Derleme {1})", S(o, "Version"), S(o, "BuildNumber"))));
            try { h.BootTime = ManagementDateTimeConverter.ToDateTime(S(o, "LastBootUpTime")); } catch { }
            try { h.Rows.Add(new(Tr("Windows kurulum tarihi"), ManagementDateTimeConverter.ToDateTime(S(o, "InstallDate")).ToString("d MMMM yyyy", Loc.Culture))); } catch { }
        }

        foreach (var o in Wmi("SELECT Manufacturer, Model FROM Win32_ComputerSystem"))
            h.Rows.Add(new(Tr("Bilgisayar"), $"{S(o, "Manufacturer")} {S(o, "Model")}"));
        foreach (var o in Wmi("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
            h.Rows.Add(new(Tr("Anakart"), $"{S(o, "Manufacturer")} {S(o, "Product")}"));
        foreach (var o in Wmi("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
        {
            string date = "";
            try { date = " · " + ManagementDateTimeConverter.ToDateTime(S(o, "ReleaseDate")).ToString("yyyy"); } catch { }
            h.Rows.Add(new("BIOS", S(o, "SMBIOSBIOSVersion") + date));
        }

        foreach (var o in Wmi("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
        {
            h.CpuName = S(o, "Name");
            h.Cores += (int)L(o, "NumberOfCores");
            h.Threads += (int)L(o, "NumberOfLogicalProcessors");
            h.Rows.Add(new(Tr("İşlemci"), h.CpuName));
            h.Rows.Add(new(Tr("Çekirdek / İş parçacığı"), $"{L(o, "NumberOfCores")} / {L(o, "NumberOfLogicalProcessors")}  ·  {L(o, "MaxClockSpeed") / 1000.0:0.0#} GHz"));
        }

        var sticks = Wmi("SELECT Capacity, ConfiguredClockSpeed, Speed, Manufacturer, SMBIOSMemoryType FROM Win32_PhysicalMemory").ToList();
        if (sticks.Count > 0)
        {
            long speed = sticks.Max(s => Math.Max(L(s, "ConfiguredClockSpeed"), L(s, "Speed")));
            string type = L(sticks[0], "SMBIOSMemoryType") switch { 26 => "DDR4", 34 => "DDR5", 24 => "DDR3", 30 => "LPDDR4", 35 => "LPDDR5", _ => "" };
            h.Rows.Add(new(Tr("Bellek (RAM)"), Trf("{0} {1} · {2} MT/s · {3} modül", Fmt.Bytes(sticks.Sum(s => L(s, "Capacity"))), type, speed, sticks.Count)));
        }
        else h.Rows.Add(new(Tr("Bellek (RAM)"), Fmt.Bytes(h.TotalRam)));

        foreach (var o in Wmi("SELECT Name, DriverVersion, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
        {
            var res = L(o, "CurrentHorizontalResolution") > 0
                ? $" · {L(o, "CurrentHorizontalResolution")}×{L(o, "CurrentVerticalResolution")} @ {L(o, "CurrentRefreshRate")} Hz" : "";
            h.Rows.Add(new(Tr("Ekran kartı"), S(o, "Name") + res));
        }

        foreach (var o in Wmi("SELECT Name, NetConnectionID, Speed FROM Win32_NetworkAdapter WHERE NetEnabled = TRUE AND PhysicalAdapter = TRUE"))
        {
            long sp = L(o, "Speed");
            var spd = sp > 0 ? (sp >= 1_000_000_000 ? $" · {sp / 1e9:0.#} Gbps" : $" · {sp / 1e6:0} Mbps") : "";
            h.Rows.Add(new(Tr("Ağ bağdaştırıcısı"), $"{S(o, "NetConnectionID")}: {S(o, "Name")}{spd}"));
        }

        // Fiziksel diskler + sağlık durumu
        foreach (var o in Wmi("SELECT FriendlyName, MediaType, BusType, HealthStatus, Size FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
        {
            var d = new PhysicalDiskInfo
            {
                Name = S(o, "FriendlyName"),
                Size = Fmt.Bytes(L(o, "Size")),
                Type = (L(o, "BusType") == 17 ? "NVMe " : "") + (L(o, "MediaType") switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "Disk" }),
            };
            (d.Health, d.HealthColor) = L(o, "HealthStatus") switch
            {
                0 => (Tr("Sağlıklı"), "#3DD68C"),
                1 => (Tr("Uyarı"), "#F5B83D"),
                2 => (Tr("Sağlıksız"), "#FF5D6C"),
                _ => (Tr("Bilinmiyor"), "#9AA0AE")
            };
            try
            {
                foreach (ManagementObject rc in o.GetRelated("MSFT_StorageReliabilityCounter"))
                {
                    var parts = new List<string>();
                    if (L(rc, "Temperature") > 0) parts.Add($"{L(rc, "Temperature")} °C");
                    if (rc["Wear"] != null) parts.Add(Trf("Aşınma %{0}", L(rc, "Wear")));
                    if (L(rc, "PowerOnHours") > 0) parts.Add(Trf("{0:N0} saat çalışma", L(rc, "PowerOnHours")));
                    d.Details = string.Join(" · ", parts);
                }
            }
            catch { }
            if (d.Details == "" && !Sys.IsAdmin) d.Details = Tr("Sıcaklık/aşınma için yönetici modu gerekir");
            h.Disks.Add(d);
        }

        // Pil sağlığı (dizüstü)
        try
        {
            var design = Wmi("SELECT DesignedCapacity FROM BatteryStaticData", @"root\wmi").Select(o => L(o, "DesignedCapacity")).FirstOrDefault();
            var full = Wmi("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\wmi").Select(o => L(o, "FullChargedCapacity")).FirstOrDefault();
            if (design > 0 && full > 0)
            {
                h.BatteryHealthPercent = (int)Math.Min(100, full * 100 / design);
                h.Rows.Add(new(Tr("Pil sağlığı"), Trf("%{0} (orijinal kapasitenin)", h.BatteryHealthPercent)));
            }
        }
        catch { }

        return h;
    }
}

/// <summary>Disk doluluğunu günlük kaydeder; böylece zamanla ne kadar dolduğu görülebilir.</summary>
public static class History
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCAsistan");
    private static readonly string FilePath = Path.Combine(Dir, "history.json");

    public class Entry { public DateTime Date { get; set; } public Dictionary<string, long> Used { get; set; } = new(); }

    public static List<Entry> Load()
    {
        try { return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    public static void Record(List<VolumeInfo> vols)
    {
        var list = Load();
        list.RemoveAll(e => e.Date.Date == DateTime.Today);
        list.Add(new Entry { Date = DateTime.Today, Used = vols.ToDictionary(v => v.Name, v => v.Used) });
        list = list.Where(e => e.Date > DateTime.Today.AddDays(-365)).OrderBy(e => e.Date).ToList();
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(list)); } catch { }
    }

    /// <summary>Örn. "Son 7 günde +3,2 GB".</summary>
    public static string Trend(string drive, long usedNow)
    {
        var list = Load();
        var past = list.Where(e => e.Date < DateTime.Today && e.Used.ContainsKey(drive)).OrderBy(e => e.Date).ToList();
        if (past.Count == 0) return Tr("Değişim takibi bugün başladı");
        var reference = past.LastOrDefault(e => e.Date <= DateTime.Today.AddDays(-7)) ?? past.First();
        long diff = usedNow - reference.Used[drive];
        int days = (int)(DateTime.Today - reference.Date).TotalDays;
        string sign = diff >= 0 ? "+" : "−";
        return Trf("Son {0} günde {1}{2}", days, sign, Fmt.Bytes(Math.Abs(diff)));
    }
}
