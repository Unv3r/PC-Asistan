using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace PCAsistan.Core;

public class WifiInfo
{
    public string Ssid { get; init; } = "";
    public string Adapter { get; init; } = "";
    public int Quality { get; init; }
    public int? Rssi { get; init; }
    public int Channel { get; init; }
    public string Band => Channel == 0 ? "" : Channel <= 14 ? "2,4 GHz" : "5 GHz";
    public string Standard { get; init; } = "";
    public double RxMbps { get; init; }
    public double TxMbps { get; init; }
}

public class WifiNeighbor
{
    public string Ssid { get; init; } = "";
    public int Rssi { get; init; }
    public int Quality { get; init; }
    public int Channel { get; init; }
    public string Band { get; init; } = "";
    public bool Mine { get; init; }
    public string SsidText => Ssid == "" ? Tr("(gizli ağ)") : Ssid + (Mine ? Tr("  ← bağlı olduğun") : "");
    public string RssiText => $"{Rssi} dBm";
}

public class DnsResult
{
    public string Name { get; init; } = "";
    public string Server { get; init; } = "";
    public bool Current { get; init; }
    public double Median { get; set; } = -1;
    public int Failures { get; set; }
    public string MedianText => Median < 0 ? Tr("Yanıt yok") : $"{Median:0} ms";
    public string NameText => Current ? Name + Tr(" (şu an kullanılan)") : Name;
}

/// <summary>The active connection's addresses and settings.</summary>
public record ConnectionInfo(string Adapter, string Description, string Type, string Mac, string Ipv4, int Prefix, string Gateway,
    List<string> Dns, bool DnsAutomatic, bool Dhcp, List<string> Ipv6, long SpeedBps);

/// <summary>What the internet sees: public address and provider (from Cloudflare, the same server the speed test uses).</summary>
public record PublicInfo(string Ip, string Provider, string Place);

/// <summary>Wi-Fi bilgisi, gecikme ölçümü, DNS karşılaştırması ve hız testi.</summary>
public static class NetHealthService
{
    // ---------------- Connection details ----------------

    public static ConnectionInfo? Connection()
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderByDescending(i => i.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .FirstOrDefault();
        if (nic == null) return null;
        var ip = nic.GetIPProperties();
        var v4 = ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
        var gw = ip.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
        var dns = ip.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
        bool dhcp = false;
        try { dhcp = ip.GetIPv4Properties()?.IsDhcpEnabled ?? false; } catch { }
        var mac = string.Join("-", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
        var v6 = ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal)
            .Select(a => a.Address.ToString()).ToList();
        string type = nic.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => "Wi-Fi",
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => Tr("Kablolu (Ethernet)"),
            NetworkInterfaceType.Ppp => "PPP / VPN",
            _ => nic.NetworkInterfaceType.ToString()
        };
        return new ConnectionInfo(nic.Name, nic.Description, type, mac, v4?.Address.ToString() ?? "", v4?.PrefixLength ?? 0, gw,
            dns, DnsIsAutomatic(nic.Id), dhcp, v6, nic.Speed);
    }

    /// <summary>True when DNS comes from the router (no static NameServer set on the adapter).</summary>
    private static bool DnsIsAutomatic(string id)
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + id);
            return string.IsNullOrWhiteSpace(k?.GetValue("NameServer") as string);
        }
        catch { return true; }
    }

    public static async Task<PublicInfo?> Public()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            // IPv4 address people expect to see (the meta call may come back over IPv6)
            var v4Task = Http.GetStringAsync("https://1.1.1.1/cdn-cgi/trace", cts.Token);
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://speed.cloudflare.com/meta");
            req.Headers.Referrer = new Uri("https://speed.cloudflare.com/");   // returns {} without it
            using var resp = await Http.SendAsync(req, cts.Token);
            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            string S(string n) => doc.RootElement.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
            var place = string.Join(", ", new[] { S("city"), S("country") }.Where(x => x.Length > 0));
            string ip = S("clientIp");
            try
            {
                var line = (await v4Task).Split('\n').FirstOrDefault(l => l.StartsWith("ip="));
                if (line != null) ip = line[3..].Trim() + (ip.Contains(':') ? "  ·  " + ip : "");
            }
            catch { }
            return ip.Length == 0 ? null : new PublicInfo(ip, S("asOrganization"), place);
        }
        catch { return null; }
    }

    // ---------------- Wi-Fi (Native WiFi API) ----------------
    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint ver, IntPtr r, out uint neg, out IntPtr h);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr h, IntPtr r);
    [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr h, IntPtr r, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern uint WlanQueryInterface(IntPtr h, ref Guid g, uint op, IntPtr r, out uint size, out IntPtr data, IntPtr type);
    [DllImport("wlanapi.dll")] private static extern uint WlanGetNetworkBssList(IntPtr h, ref Guid g, IntPtr ssid, int bssType, bool sec, IntPtr r, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr p);
    [DllImport("wlanapi.dll")] private static extern uint WlanScan(IntPtr h, ref Guid g, IntPtr ssid, IntPtr ie, IntPtr r);

    /// <summary>Asks every Wi-Fi adapter to scan again (results arrive within a few seconds).</summary>
    public static void Rescan()
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var h) != 0) return;
            try
            {
                if (WlanEnumInterfaces(h, IntPtr.Zero, out var list) != 0) return;
                try
                {
                    int n = Marshal.ReadInt32(list);
                    for (int i = 0; i < n; i++)
                    {
                        var guid = Marshal.PtrToStructure<Guid>(list + 8 + i * 532);
                        WlanScan(h, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                finally { WlanFreeMemory(list); }
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }
        catch { }
    }

    // ---------------- Wi-Fi band (adapter driver setting) ----------------
    /// <summary>The driver's band setting. Strict = "2.4 GHz only / 5 GHz only" exists; otherwise only a preference.
    /// Values maps "auto" / "24" / "5" to the registry value to write.</summary>
    public record WifiBand(string Adapter, string Description, string Keyword, string Setting, bool Strict, string Current, Dictionary<string, string> Values);

    private static string? BandOf(string display)
    {
        var d = display.ToLowerInvariant().Replace(',', '.');
        bool is24 = d.Contains("2.4");
        bool is5 = System.Text.RegularExpressions.Regex.IsMatch(d, @"(^|[^.\d])5\s?(g|ghz)");
        if (is24 && is5 || d.Contains("dual") || d.Contains("auto") || d.Contains("no pref")) return "auto";
        if (is24) return "24";
        if (is5) return "5";
        return null;
    }

    public static WifiBand? GetBand()
    {
        var r = WinUtil.PowerShell(
            "$ProgressPreference='SilentlyContinue'; $a = Get-NetAdapter -Physical | Where-Object { $_.NdisPhysicalMedium -eq 9 } | Select-Object -First 1; if (-not $a) { return }; " +
            "Get-NetAdapterAdvancedProperty -Name $a.Name | Where-Object { $_.DisplayName -match 'band' } | " +
            "Select-Object @{n='Adapter';e={$a.Name}}, @{n='Desc';e={$a.InterfaceDescription}}, DisplayName, RegistryKeyword, " +
            "@{n='Val';e={$_.RegistryValue -join ''}}, @{n='Disp';e={$_.ValidDisplayValues -join '|'}}, @{n='Reg';e={$_.ValidRegistryValues -join '|'}} | ConvertTo-Json -Depth 3 -Compress",
            30_000);
        // stderr is mixed into the output (e.g. CLIXML progress records): keep only the JSON line
        var json = r.Output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith('[') || l.StartsWith('{')) ?? "";
        if (json.Length == 0) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var items = doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : new() { doc.RootElement };
            WifiBand? strict = null, prefer = null;
            foreach (var it in items)
            {
                string S(string n) => it.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
                List<string> L(string n) => S(n).Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
                var name = S("DisplayName").ToLowerInvariant();
                if (name.Contains("width") || name.Contains("miracast") || name.Contains("roam")) continue;
                var disp = L("Disp"); var reg = L("Reg");
                if (disp.Count == 0 || disp.Count != reg.Count) continue;
                var map = new Dictionary<string, string>();
                for (int i = 0; i < disp.Count; i++)
                    if (BandOf(disp[i]) is string b && !map.ContainsKey(b)) map[b] = reg[i];
                if (!map.ContainsKey("auto") || !map.ContainsKey("24") || !map.ContainsKey("5")) continue;
                var cur = map.FirstOrDefault(kv => kv.Value == S("Val")).Key ?? "auto";
                var band = new WifiBand(S("Adapter"), S("Desc"), S("RegistryKeyword"), S("DisplayName"), !name.Contains("prefer"), cur, map);
                if (band.Strict) strict ??= band; else prefer ??= band;
            }
            return strict ?? prefer;
        }
        catch { return null; }
    }

    /// <summary>Changes the band setting (needs admin; the adapter reconnects for a few seconds).</summary>
    public static string? SetBand(WifiBand b, string mode)
    {
        if (!b.Values.TryGetValue(mode, out var value)) return Tr("Bu ayar bu Wi-Fi kartında yok.");
        string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var r = WinUtil.PowerShell($"$ProgressPreference='SilentlyContinue'; Set-NetAdapterAdvancedProperty -Name {Q(b.Adapter)} -RegistryKeyword {Q(b.Keyword)} -RegistryValue {Q(value)} -ErrorAction Stop", 60_000);
        if (r.ExitCode != 0) return r.Output.Trim();
        ActionLog.Add(ActionKind.Other, Trf("Wi-Fi bandı: {0} ({1})", BandName(mode, b.Strict), b.Adapter));
        return null;
    }

    public static string BandName(string mode, bool strict) => mode switch
    {
        "24" => strict ? Tr("Yalnızca 2,4 GHz") : Tr("2,4 GHz tercih edilsin"),
        "5" => strict ? Tr("Yalnızca 5 GHz") : Tr("5 GHz tercih edilsin"),
        _ => Tr("Otomatik (iki bant)")
    };

    private static string Std(int phy) => phy switch
    {
        4 => "Wi-Fi (802.11a)", 5 => "Wi-Fi 1 (802.11b)", 6 => "Wi-Fi 3 (802.11g)", 7 => "Wi-Fi 4 (802.11n)", 8 => "Wi-Fi 5 (802.11ac)",
        10 => "Wi-Fi 6 (802.11ax)", 11 => "Wi-Fi 7 (802.11be)", _ => ""
    };

    private static int ChannelOf(uint khz)
    {
        int mhz = (int)(khz / 1000);
        if (mhz >= 2412 && mhz <= 2484) return mhz == 2484 ? 14 : (mhz - 2407) / 5;
        if (mhz >= 5000 && mhz < 5925) return (mhz - 5000) / 5;
        if (mhz >= 5925) return (mhz - 5950) / 5;
        return 0;
    }

    /// <summary>Bağlı Wi-Fi ağı ve çevredeki ağlar. Wi-Fi yoksa null; çevre taraması konum izni ister.</summary>
    public static (WifiInfo? info, List<WifiNeighbor> neighbors, string? note) Wifi() => Wifi(true);

    /// <summary>Without neighbours it is cheap enough to call every second (live signal meter).</summary>
    public static (WifiInfo? info, List<WifiNeighbor> neighbors, string? note) Wifi(bool withNeighbors)
    {
        var neighbors = new List<WifiNeighbor>();
        string? note = null;
        WifiInfo? info = null;
        IntPtr h;
        try { if (WlanOpenHandle(2, IntPtr.Zero, out _, out h) != 0) return (null, neighbors, null); }
        catch { return (null, neighbors, null); }
        try
        {
            if (WlanEnumInterfaces(h, IntPtr.Zero, out var list) != 0) return (null, neighbors, null);
            try
            {
                int n = Marshal.ReadInt32(list);
                for (int i = 0; i < n && info == null; i++)
                {
                    var item = list + 8 + i * 532;
                    var guid = Marshal.PtrToStructure<Guid>(item);
                    var desc = Marshal.PtrToStringUni(item + 16) ?? "";
                    int state = Marshal.ReadInt32(item + 528);
                    if (state != 1) continue; // bağlı değil
                    if (WlanQueryInterface(h, ref guid, 7, IntPtr.Zero, out _, out var ca, IntPtr.Zero) != 0) continue;
                    string ssid; int phy, q; uint rx, tx;
                    try
                    {
                        int len = Marshal.ReadInt32(ca + 520);
                        var b = new byte[Math.Clamp(len, 0, 32)];
                        Marshal.Copy(ca + 524, b, 0, b.Length);
                        ssid = Encoding.UTF8.GetString(b);
                        phy = Marshal.ReadInt32(ca + 568);
                        q = Marshal.ReadInt32(ca + 576);
                        rx = (uint)Marshal.ReadInt32(ca + 580); tx = (uint)Marshal.ReadInt32(ca + 584);
                    }
                    finally { WlanFreeMemory(ca); }
                    int ch = 0; int? rssi = null;
                    if (WlanQueryInterface(h, ref guid, 8, IntPtr.Zero, out _, out var cp, IntPtr.Zero) == 0) { ch = Marshal.ReadInt32(cp); WlanFreeMemory(cp); }
                    if (WlanQueryInterface(h, ref guid, 0x10000102, IntPtr.Zero, out _, out var rp, IntPtr.Zero) == 0) { rssi = Marshal.ReadInt32(rp); WlanFreeMemory(rp); }
                    info = new WifiInfo { Ssid = ssid, Adapter = desc, Quality = q, Rssi = rssi, Channel = ch, Standard = Std(phy), RxMbps = rx / 1000.0, TxMbps = tx / 1000.0 };

                    if (!withNeighbors) continue;
                    uint err = WlanGetNetworkBssList(h, ref guid, IntPtr.Zero, 3, false, IntPtr.Zero, out var bl);
                    if (err != 0) { note = err == 5 ? Tr("Çevredeki ağları görmek için Windows konum izni gerekir (Ayarlar > Gizlilik > Konum > “Masaüstü uygulamalarının konumuna erişmesine izin ver”).") : null; continue; }
                    try
                    {
                        int cnt = Marshal.ReadInt32(bl + 4);
                        for (int k = 0; k < cnt; k++)
                        {
                            var e = bl + 8 + k * 360;
                            int sl = Math.Clamp(Marshal.ReadInt32(e), 0, 32);
                            var sb = new byte[sl]; Marshal.Copy(e + 4, sb, 0, sl);
                            var s = Encoding.UTF8.GetString(sb);
                            int r = Marshal.ReadInt32(e + 56);
                            int lq = Marshal.ReadInt32(e + 60);
                            uint f = (uint)Marshal.ReadInt32(e + 92);
                            int c = ChannelOf(f);
                            neighbors.Add(new WifiNeighbor { Ssid = s, Rssi = r, Quality = lq, Channel = c, Band = f / 1000 >= 5925 ? "6 GHz" : f / 1000 >= 5000 ? "5 GHz" : "2,4 GHz", Mine = s == ssid && c == ch });
                        }
                    }
                    finally { WlanFreeMemory(bl); }
                }
            }
            finally { WlanFreeMemory(list); }
        }
        catch { }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
        // Aynı ağın birden fazla yayıcısı: en güçlüsünü tut
        neighbors = neighbors.GroupBy(x => (x.Ssid, x.Channel)).Select(g => g.OrderByDescending(x => x.Rssi).First()).OrderByDescending(x => x.Rssi).ToList();
        return (info, neighbors, note);
    }

    /// <summary>Belirli bir kanalla çakışan (aynı/komşu kanal) diğer ağ sayısı.</summary>
    public static int Crowding(List<WifiNeighbor> n, int channel) =>
        channel <= 14 ? n.Count(x => !x.Mine && x.Channel <= 14 && Math.Abs(x.Channel - channel) < 5 && x.Rssi > -85)
                      : n.Count(x => !x.Mine && x.Channel == channel && x.Rssi > -85);

    // ---------------- Gecikme ----------------
    public static IPAddress? Gateway() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(i => i.GetIPProperties().GatewayAddresses)
            .Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));

    public static async Task<double?> PingAsync(IPAddress? ip, int timeout = 1500)
    {
        if (ip == null) return null;
        try
        {
            using var p = new Ping();
            var r = await p.SendPingAsync(ip, timeout);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }

    // ---------------- DNS karşılaştırması ----------------
    private static readonly string[] Domains =
    {
        "google.com", "youtube.com", "instagram.com", "whatsapp.net", "github.com", "microsoft.com", "wikipedia.org",
        "trendyol.com", "hepsiburada.com", "sahibinden.com", "eksisozluk.com", "netflix.com", "spotify.com", "steampowered.com", "cloudflare.com"
    };

    public static List<DnsResult> DnsCandidates()
    {
        var list = new List<DnsResult>();
        var current = NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up && i.GetIPProperties().GatewayAddresses.Count > 0)
            .SelectMany(i => i.GetIPProperties().DnsAddresses).Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.ToString()).Distinct().ToList();
        foreach (var c in current.Take(2))
            list.Add(new DnsResult { Name = Known(c) ?? (c.StartsWith("192.168.") || c.StartsWith("10.") || c.StartsWith("172.") ? Tr("Modem / operatör") : c), Server = c, Current = true });
        foreach (var (name, ip) in new[] { ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Quad9", "9.9.9.9"), (Tr("AdGuard (reklam engelli)"), "94.140.14.14"), ("OpenDNS", "208.67.222.222") })
            if (!current.Contains(ip)) list.Add(new DnsResult { Name = name, Server = ip });
        return list;
    }

    private static string? Known(string ip) => ip switch
    {
        "1.1.1.1" or "1.0.0.1" => "Cloudflare", "8.8.8.8" or "8.8.4.4" => "Google", "9.9.9.9" or "149.112.112.112" => "Quad9",
        "94.140.14.14" or "94.140.15.15" => "AdGuard", "208.67.222.222" or "208.67.220.220" => "OpenDNS", _ => null
    };

    public static async Task BenchDns(List<DnsResult> servers, Action<DnsResult> updated, CancellationToken ct)
    {
        foreach (var s in servers)
        {
            var times = new List<double>();
            foreach (var d in Domains)
            {
                ct.ThrowIfCancellationRequested();
                var t = await Query(s.Server, d);
                if (t is double v) times.Add(v); else s.Failures++;
            }
            times.Sort();
            s.Median = times.Count == 0 ? -1 : times[times.Count / 2];
            updated(s);
        }
    }

    private static async Task<double?> Query(string server, string domain)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Connect(IPAddress.Parse(server), 53);
            var q = new List<byte>();
            ushort id = (ushort)Random.Shared.Next(1, 65535);
            q.AddRange(new byte[] { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 });
            foreach (var label in domain.Split('.')) { q.Add((byte)label.Length); q.AddRange(Encoding.ASCII.GetBytes(label)); }
            q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(q.ToArray());
            var recv = udp.ReceiveAsync();
            if (await Task.WhenAny(recv, Task.Delay(2000)) != recv) return null;
            var r = recv.Result.Buffer;
            if (r.Length < 4 || r[0] != (byte)(id >> 8) || r[1] != (byte)id) return null;
            return sw.Elapsed.TotalMilliseconds;
        }
        catch { return null; }
    }

    /// <summary>Ağ bağdaştırıcısının DNS'ini değiştirir (yönetici). servers boşsa otomatiğe (DHCP) döner.</summary>
    public static string? SetDns(string[] servers)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(i => i.OperationalStatus == OperationalStatus.Up && i.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork));
        if (nic == null) return Tr("Etkin ağ bağdaştırıcısı bulunamadı.");
        Shell.Result r;
        if (servers.Length == 0) r = Shell.Run("netsh.exe", $"interface ipv4 set dnsservers name=\"{nic.Name}\" source=dhcp", null, 20_000);
        else
        {
            r = Shell.Run("netsh.exe", $"interface ipv4 set dnsservers name=\"{nic.Name}\" static {servers[0]} primary validate=no", null, 20_000);
            if (r.ExitCode == 0 && servers.Length > 1) Shell.Run("netsh.exe", $"interface ipv4 add dnsservers name=\"{nic.Name}\" {servers[1]} index=2 validate=no", null, 20_000);
        }
        if (r.ExitCode != 0) return r.Output.Trim();
        Shell.Run("ipconfig.exe", "/flushdns", null, 10_000);
        ActionLog.Add(ActionKind.Other, servers.Length == 0 ? Trf("DNS otomatiğe döndürüldü ({0})", nic.Name) : Trf("DNS değiştirildi: {0} ({1})", string.Join(", ", servers), nic.Name));
        return null;
    }

    public static string[] Pair(string primary) => primary switch
    {
        "1.1.1.1" => new[] { "1.1.1.1", "1.0.0.1" }, "8.8.8.8" => new[] { "8.8.8.8", "8.8.4.4" }, "9.9.9.9" => new[] { "9.9.9.9", "149.112.112.112" },
        "94.140.14.14" => new[] { "94.140.14.14", "94.140.15.15" }, "208.67.222.222" => new[] { "208.67.222.222", "208.67.220.220" }, _ => new[] { primary }
    };

    // ---------------- Hız testi (Cloudflare) ----------------
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>
    /// Runs latency, download and upload tests. <paramref name="live"/> gets the phase ("ping", "down", "up")
    /// and the current value a few times a second, for a live gauge.
    /// </summary>
    public static async Task<(double down, double up, double ping)> SpeedTest(Action<string> progress, CancellationToken ct, Action<string, double>? live = null)
    {
        // Reports the running average speed while a phase is measuring
        async Task Report(string phase, Stopwatch sw, Func<long> total, Task work)
        {
            while (!work.IsCompleted)
            {
                await Task.WhenAny(work, Task.Delay(250));
                if (sw.Elapsed.TotalSeconds > 0.3) live?.Invoke(phase, total() * 8 / sw.Elapsed.TotalSeconds / 1e6);
            }
        }

        progress(Tr("Gecikme ölçülüyor…"));
        var pings = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            using (var r = await Http.GetAsync("https://speed.cloudflare.com/__down?bytes=0", ct)) r.EnsureSuccessStatusCode();
            pings.Add(sw.Elapsed.TotalMilliseconds);
            live?.Invoke("ping", pings.Min());
        }
        pings.Sort();

        // Bağlantı yavaş da olsa test sabit sürede biter: belli bir miktar veri yerine 8 saniye boyunca ölçülür.
        const double Seconds = 8;

        progress(Tr("İndirme hızı ölçülüyor…"));
        double down;
        {
            long total = 0;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(TimeSpan.FromSeconds(Seconds + 4));
            var sw = Stopwatch.StartNew();
            var tasks = Enumerable.Range(0, 4).Select(async _ =>
            {
                try
                {
                    // Cloudflare tek istekte en fazla ~100 MB verir; hızlı bağlantıda süre dolana kadar yeni istek açılır
                    var b = new byte[81920];
                    while (sw.Elapsed.TotalSeconds < Seconds)
                    {
                        using var r = await Http.GetAsync("https://speed.cloudflare.com/__down?bytes=50000000", HttpCompletionOption.ResponseHeadersRead, stop.Token);
                        r.EnsureSuccessStatusCode();
                        using var s = await r.Content.ReadAsStreamAsync(stop.Token);
                        int n;
                        while (sw.Elapsed.TotalSeconds < Seconds && (n = await s.ReadAsync(b, stop.Token)) > 0) Interlocked.Add(ref total, n);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }).ToList();
            var all = Task.WhenAll(tasks);
            await Report("down", sw, () => Interlocked.Read(ref total), all);
            await all;
            if (total == 0) throw new Exception(Tr("İndirme sırasında veri alınamadı."));
            down = total * 8 / sw.Elapsed.TotalSeconds / 1e6;
        }

        progress(Tr("Yükleme hızı ölçülüyor…"));
        double up;
        {
            var block = new byte[64 * 1024];
            Random.Shared.NextBytes(block);
            long total = 0;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(TimeSpan.FromSeconds(Seconds + 25));
            var sw = Stopwatch.StartNew();
            var tasks = Enumerable.Range(0, 2).Select(async _ =>
            {
                try
                {
                    using var content = new TimedUpload(block, () => sw.Elapsed.TotalSeconds < Seconds, n => Interlocked.Add(ref total, n));
                    using var r = await Http.PostAsync("https://speed.cloudflare.com/__up", content, stop.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                catch (HttpRequestException) when (Interlocked.Read(ref total) > 0) { }
            }).ToList();
            var all = Task.WhenAll(tasks);
            await Report("up", sw, () => Interlocked.Read(ref total), all);
            await all;
            if (total == 0) throw new Exception(Tr("Yükleme sırasında veri gönderilemedi."));
            // Sunucu yanıt verdiğinde gönderilen her şey ona ulaşmıştır; süreyi o ana kadar say
            up = total * 8 / sw.Elapsed.TotalSeconds / 1e6;
        }
        return (down, up, pings[pings.Count / 2]);
    }

    /// <summary>Süre dolana kadar aynı bloğu gönderen, boyutu önceden bilinmeyen (chunked) yükleme içeriği.</summary>
    private sealed class TimedUpload(byte[] block, Func<bool> keepGoing, Action<int> sent) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(System.IO.Stream stream, System.Net.TransportContext? context)
        {
            while (keepGoing())
            {
                await stream.WriteAsync(block);
                sent(block.Length);
            }
        }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }
}
