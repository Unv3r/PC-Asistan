using System.Net;
using System.Runtime.InteropServices;

namespace PCAsistan.Core;

public class PortEntry
{
    public int Port { get; init; }
    public string Protocol { get; init; } = "";
    public string Address { get; init; } = "";
    public int Pid { get; init; }
    public string Process { get; init; } = "";
    public string Path { get; init; } = "";
    public bool Loopback { get; init; }
    public bool IsSystem { get; init; }
    public string Known { get; init; } = "";
    public string ScopeText => Loopback ? Tr("Yalnızca bu bilgisayar") : Tr("Ağa açık");
    public string ScopeColor => Loopback ? "#9AA0AE" : "#F5B83D";
    public bool IsTcp => Protocol == "TCP";
}

/// <summary>Dinlenen TCP/UDP portları ve onları açan programlar.</summary>
public static class PortsService
{
    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr t, ref int size, bool order, int af, int cls, uint r);
    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(IntPtr t, ref int size, bool order, int af, int cls, uint r);

    private const int AF_INET = 2, AF_INET6 = 23, TCP_TABLE_OWNER_PID_LISTENER = 3, UDP_TABLE_OWNER_PID = 1;

    private static readonly HashSet<string> SystemProcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "svchost", "lsass", "services", "wininit", "spoolsv", "Idle", "csrss", "smss", "winlogon", "dasHost", "WUDFHost", "MsMpEng", "NisSrv", "SearchHost", "LsaIso", "jhi_service", "Registry"
    };

    private static readonly Dictionary<int, string> KnownPorts = new()
    {
        [80] = "Web (HTTP)", [443] = "Web (HTTPS)", [135] = "Windows RPC", [139] = Tr("Windows dosya paylaşımı"), [445] = Tr("Windows dosya paylaşımı (SMB)"),
        [3389] = Tr("Uzak Masaüstü"), [5357] = Tr("Ağ keşfi"), [5040] = "Windows", [7680] = Tr("Windows Update dağıtımı"), [1900] = "SSDP / UPnP", [5353] = "mDNS", [5355] = "LLMNR",
        [3000] = "React / Node.js / Next.js", [3001] = "Node.js", [4200] = "Angular", [5173] = "Vite", [5174] = "Vite", [8080] = Tr("Web sunucusu (geliştirme)"),
        [8000] = "Django / Python", [5000] = "Flask / .NET", [5001] = ".NET (HTTPS)", [8081] = "React Native Metro", [19000] = "Expo", [9229] = Tr("Node.js hata ayıklama"),
        [5432] = "PostgreSQL", [3306] = "MySQL / MariaDB", [1433] = "SQL Server", [6379] = "Redis", [27017] = "MongoDB", [9200] = "Elasticsearch", [5672] = "RabbitMQ",
        [11434] = "Ollama", [1234] = "LM Studio", [7860] = "Gradio / Stable Diffusion", [8888] = "Jupyter", [6006] = "TensorBoard",
        [5037] = "Android (adb)", [5554] = Tr("Android emülatörü"), [5555] = Tr("Android emülatörü (adb)"), [2375] = "Docker", [2376] = "Docker (TLS)",
        [21115] = "RustDesk", [21116] = "RustDesk", [7070] = "AnyDesk", [41641] = "Tailscale", [27036] = Tr("Steam yerel ağ"), [27015] = "Steam / oyun sunucusu",
        [22] = "SSH", [21] = "FTP", [25] = "SMTP", [53] = "DNS", [67] = "DHCP", [68] = "DHCP", [123] = Tr("Saat (NTP)"), [500] = "VPN (IKE)", [4500] = "VPN (IPsec)"
    };

    private static readonly HashSet<int> NoisyUdp = new() { 5353, 5355, 1900, 3702, 137, 138, 123, 500, 4500, 67, 68, 53 };

    public static string Describe(int port) => KnownPorts.TryGetValue(port, out var d) ? d : "";

    public static List<PortEntry> Load()
    {
        var list = new List<PortEntry>();
        void Add(string proto, IPAddress ip, int port, int pid)
        {
            var (name, path) = NetworkMonitor.ProcName(pid);
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            list.Add(new PortEntry
            {
                Port = port, Protocol = proto, Address = ip.ToString(), Pid = pid, Process = name, Path = path,
                Loopback = IPAddress.IsLoopback(ip), Known = Describe(port),
                // Yerel ağ keşif protokolleri (mDNS, SSDP…) her programda açık olur; gürültü yapmasın
                IsSystem = pid <= 4 || SystemProcs.Contains(name) || (proto == "UDP" && NoisyUdp.Contains(port))
            });
        }
        static int Port(IntPtr p) => (Marshal.ReadByte(p) << 8) | Marshal.ReadByte(p + 1);

        foreach (var af in new[] { AF_INET, AF_INET6 })
        {
            Read((IntPtr b, ref int s) => GetExtendedTcpTable(b, ref s, false, af, TCP_TABLE_OWNER_PID_LISTENER, 0), buf =>
            {
                int n = Marshal.ReadInt32(buf);
                int rs = af == AF_INET ? 24 : 56;
                for (int i = 0; i < n; i++)
                {
                    var row = buf + 4 + i * rs;
                    if (af == AF_INET) Add("TCP", new IPAddress((uint)Marshal.ReadInt32(row + 4)), Port(row + 8), Marshal.ReadInt32(row + 20));
                    else { var a = new byte[16]; Marshal.Copy(row, a, 0, 16); Add("TCP", new IPAddress(a), Port(row + 20), Marshal.ReadInt32(row + 52)); }
                }
            });
            Read((IntPtr b, ref int s) => GetExtendedUdpTable(b, ref s, false, af, UDP_TABLE_OWNER_PID, 0), buf =>
            {
                int n = Marshal.ReadInt32(buf);
                int rs = af == AF_INET ? 12 : 28;
                for (int i = 0; i < n; i++)
                {
                    var row = buf + 4 + i * rs;
                    if (af == AF_INET) Add("UDP", new IPAddress((uint)Marshal.ReadInt32(row)), Port(row + 4), Marshal.ReadInt32(row + 8));
                    else { var a = new byte[16]; Marshal.Copy(row, a, 0, 16); Add("UDP", new IPAddress(a), Port(row + 20), Marshal.ReadInt32(row + 24)); }
                }
            });
        }
        // Aynı program aynı portu IPv4 ve IPv6'da ayrı açar: tek satırda göster
        return list.GroupBy(e => (e.Protocol, e.Port, e.Pid))
                   .Select(g => g.OrderBy(e => e.Loopback).First())
                   .OrderBy(e => e.IsSystem).ThenBy(e => e.Protocol).ThenBy(e => e.Port).ToList();
    }

    private delegate uint TableFn(IntPtr buf, ref int size);

    private static void Read(TableFn fn, Action<IntPtr> parse)
    {
        int size = 0;
        fn(IntPtr.Zero, ref size);
        if (size <= 0) return;
        size += 8192;
        var buf = Marshal.AllocHGlobal(size);
        try { if (fn(buf, ref size) == 0) parse(buf); }
        catch { }
        finally { Marshal.FreeHGlobal(buf); }
    }
}
