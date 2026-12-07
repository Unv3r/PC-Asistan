using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCAsistan.Core;

public class LanDevice
{
    public string Ip { get; set; } = "";
    public string Mac { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Host { get; set; } = "";
    public string Name { get; set; } = "";          // the user's own label
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    // not saved
    [System.Text.Json.Serialization.JsonIgnore] public bool Online { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public double? PingMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool IsNew { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool IsMe { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool IsGateway { get; set; }

    public bool RandomMac => Mac.Length >= 2 && "26ae".Contains(char.ToLowerInvariant(Mac[1]));
    public string Kind => LanScanner.KindOf(this).kind;
    public string Icon => LanScanner.KindOf(this).icon;
    public string DisplayName => Name.Length > 0 ? Name : IsMe ? Tr("Bu bilgisayar") : IsGateway ? Tr("Modem") : Host.Length > 0 ? Host : Vendor.Length > 0 ? Vendor : Tr("Bilinmeyen cihaz");
    public string VendorText => Vendor.Length > 0 ? Vendor : RandomMac ? Tr("Gizli (rastgele) adres") : "–";
    public string StateText => Online ? (PingMs is double p ? Trf("Çevrimiçi · {0:0} ms", p) : Tr("Çevrimiçi")) : Trf("Son görülme {0}", LastSeen.ToString("dd MMM HH:mm", Loc.Culture));
    public string FirstSeenText => FirstSeen.ToString("dd MMM yyyy", Loc.Culture);
    public string Badge => IsNew ? Tr("YENİ") : "";
}

/// <summary>Finds the devices on the home network (ping sweep + ARP table), names their maker from the IEEE list,
/// remembers them, and can warn when an unknown one joins.</summary>
public static class LanScanner
{
    private static readonly string StoreFile = Path.Combine(History.Dir, "devices.json");
    private static readonly string OuiFile = Path.Combine(History.Dir, "oui.csv");
    private static Dictionary<string, string>? _oui;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly SemaphoreSlim ScanGate = new(1, 1);
    public static Action<string, string>? Notify;
    private static System.Threading.Timer? _watch;

    // ---------------- store ----------------
    public static Dictionary<string, LanDevice> Load()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, LanDevice>>(File.ReadAllText(StoreFile)) ?? new(); }
        catch { return new(); }
    }

    private static void Save(Dictionary<string, LanDevice> d)
    {
        try { Directory.CreateDirectory(History.Dir); File.WriteAllText(StoreFile, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true })); }
        catch { }
    }

    public static void Rename(string mac, string name)
    {
        var d = Load();
        if (d.TryGetValue(mac, out var x)) { x.Name = name.Trim(); Save(d); }
    }

    public static void Forget(string mac)
    {
        var d = Load();
        if (d.Remove(mac)) Save(d);
    }

    // ---------------- maker names (IEEE OUI list, cached for 180 days) ----------------
    private static async Task<Dictionary<string, string>> Oui()
    {
        if (_oui != null) return _oui;
        try
        {
            if (!File.Exists(OuiFile) || File.GetLastWriteTime(OuiFile) < DateTime.Now.AddDays(-180))
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://standards-oui.ieee.org/oui/oui.csv");
                req.Headers.UserAgent.ParseAdd("PCAsistan/1.0");
                using var r = await Http.SendAsync(req);
                if (r.IsSuccessStatusCode)
                {
                    var text = await r.Content.ReadAsStringAsync();
                    if (text.Length > 100_000) { Directory.CreateDirectory(History.Dir); await File.WriteAllTextAsync(OuiFile, text); }
                }
            }
        }
        catch { }
        var map = new Dictionary<string, string>();
        try
        {
            // Registry,Assignment,Organization Name,Organization Address
            var rx = new Regex("^[^,]*,([0-9A-F]{6}),(\"(?:[^\"]|\"\")*\"|[^,]*)", RegexOptions.Compiled);
            if (File.Exists(OuiFile))
                foreach (var line in File.ReadLines(OuiFile))
                {
                    var m = rx.Match(line);
                    if (m.Success) map[m.Groups[1].Value] = Tidy(m.Groups[2].Value.Trim('"').Replace("\"\"", "\""));
                }
        }
        catch { }
        return _oui = map;
    }

    /// <summary>"SAMSUNG ELECTRONICS CO.,LTD" → "Samsung Electronics".</summary>
    private static string Tidy(string s)
    {
        s = Cap(s.Trim());
        s = Regex.Replace(s, @"[,\s]+(co\.?,?\s*ltd\.?|ltd\.?|inc\.?|corporation|corp\.?|gmbh|llc|limited|s\.?a\.?|a\.?s\.?|b\.?v\.?|ag|technologies|technology|co\.)\s*$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"[,\s]+(co\.?,?\s*ltd\.?|ltd\.?|inc\.?|corporation|corp\.?|co\.)\s*$", "", RegexOptions.IgnoreCase);
        return s.Trim(' ', ',', '.');
    }

    /// <summary>All-caps or all-lower names read badly: "SHENZHEN ATEKO" → "Shenzhen Ateko", "zte" → "ZTE".</summary>
    private static string Cap(string s)
    {
        if (s.Length == 0 || (s != s.ToUpperInvariant() && s != s.ToLowerInvariant())) return s;
        return string.Join(' ', s.Split(' ').Select(w => w.Length <= 3 && w.All(char.IsLetter) ? w.ToUpperInvariant()
            : w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    }

    // ---------------- kind guess ----------------
    public static (string kind, string icon) KindOf(LanDevice d)
    {
        if (d.IsMe) return (Tr("Bilgisayar"), "");
        if (d.IsGateway) return (Tr("Modem / yönlendirici"), "");
        var s = (d.Vendor + " " + d.Host + " " + d.Name).ToLowerInvariant();
        bool Has(params string[] k) => k.Any(s.Contains);
        if (Has("iphone", "ipad", "android", "galaxy", "redmi", "xiaomi", "huawei", "oppo", "vivo", "oneplus", "realme", "honor", "motorola", "pixel", "phone", "telefon")) return (Tr("Telefon / tablet"), "");
        if (Has(" tv", "tv-", "television", "roku", "chromecast", "vestel", "tcl", "hisense", "lg electronics", "webos", "bravia", "firetv", "fire tv")) return (Tr("TV / yayın cihazı"), "");
        if (Has("printer", "hewlett", "canon", "epson", "brother", "kyocera", "xerox", "yazıcı")) return (Tr("Yazıcı"), "");
        if (Has("nintendo", "sony interactive", "playstation", "xbox")) return (Tr("Oyun konsolu"), "");
        if (Has("espressif", "tuya", "shelly", "sonoff", "itead", "broadlink", "philips lighting", "signify", "ezviz", "hikvision", "dahua", "xiaomi communications", "amazon", "echo", "google nest", "ring")) return (Tr("Akıllı ev cihazı"), "");
        if (Has("apple")) return (Tr("Apple cihazı"), "");
        if (Has("samsung")) return (Tr("Samsung cihazı"), "");
        if (Has("intel", "realtek", "liteon", "azurewave", "micro-star", "asustek", "gigabyte", "dell", "lenovo", "hp inc", "desktop-", "laptop-", "msi", "mediatek")) return (Tr("Bilgisayar"), "");
        if (Has("tp-link", "zyxel", "huawei device", "netgear", "d-link", "mercusys", "tenda", "ubiquiti", "mikrotik", "asus router")) return (Tr("Ağ cihazı"), "");
        if (d.RandomMac) return (Tr("Muhtemelen telefon / tablet"), "");
        return (Tr("Bilinmiyor"), "");
    }

    // ---------------- scan ----------------
    private static uint ToUint(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
    private static IPAddress FromUint(uint v) => new(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });

    /// <summary>ARP table rows for the given interface address: IP → MAC (aa-bb-cc-dd-ee-ff).</summary>
    private static Dictionary<string, string> Arp(string myIp)
    {
        var map = new Dictionary<string, string>();
        var r = Shell.Run("arp.exe", "-a -N " + myIp, null, 15_000);
        foreach (Match m in Regex.Matches(r.Output, @"(\d+\.\d+\.\d+\.\d+)\s+([0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})"))
        {
            var mac = m.Groups[2].Value.ToLowerInvariant();
            if (mac == "ff-ff-ff-ff-ff-ff" || mac.StartsWith("01-00-5e") || mac.StartsWith("33-33")) continue;
            map[m.Groups[1].Value] = mac;
        }
        return map;
    }

    /// <summary>Full scan. Returns every remembered device (online ones first) and marks new ones.</summary>
    public static async Task<(List<LanDevice> devices, string? error)> Scan(Action<string>? progress = null, CancellationToken ct = default)
    {
        await ScanGate.WaitAsync(ct);
        try
        {
            var c = NetHealthService.Connection();
            if (c == null || c.Ipv4.Length == 0 || !IPAddress.TryParse(c.Ipv4, out var me))
                return (Load().Values.ToList(), Tr("Ağa bağlı değilsin."));
            int prefix = Math.Clamp(c.Prefix, 22, 30);   // never sweep more than 1022 addresses
            uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
            uint net = ToUint(me) & mask, bcast = net | ~mask;

            var ouiTask = Oui();
            progress?.Invoke(Tr("Ağ taranıyor…"));
            var pings = new System.Collections.Concurrent.ConcurrentDictionary<string, double>();
            using var gate = new SemaphoreSlim(64);
            var tasks = new List<Task>();
            for (uint a = net + 1; a < bcast; a++)
            {
                var ip = FromUint(a);
                await gate.WaitAsync(ct);
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        using var p = new Ping();
                        var r = await p.SendPingAsync(ip, 900);
                        if (r.Status == IPStatus.Success) pings[ip.ToString()] = r.RoundtripTime;
                    }
                    catch { }
                    finally { gate.Release(); }
                }, ct));
            }
            await Task.WhenAll(tasks);
            await Task.Delay(300, ct);
            var arp = Arp(c.Ipv4);
            arp[c.Ipv4] = c.Mac.ToLowerInvariant().Replace(':', '-');

            progress?.Invoke(Tr("Cihaz adları öğreniliyor…"));
            var oui = await ouiTask;
            var store = Load();
            bool firstScan = store.Count == 0;
            var now = DateTime.Now;
            var online = new List<LanDevice>();
            var names = new Dictionary<string, Task<string>>();
            foreach (var ip in arp.Keys) names[ip] = ReverseName(ip);
            await Task.WhenAll(names.Values);

            foreach (var (ip, mac) in arp)
            {
                if (!IPAddress.TryParse(ip, out var a) || (ToUint(a) & mask) != net) continue;
                if (!store.TryGetValue(mac, out var d))
                {
                    d = new LanDevice { Mac = mac, FirstSeen = now };
                    store[mac] = d;
                    d.IsNew = !firstScan;
                }
                d.Ip = ip; d.LastSeen = now; d.Online = true;
                d.PingMs = pings.TryGetValue(ip, out var ms) ? ms : null;
                d.IsMe = ip == c.Ipv4; d.IsGateway = ip == c.Gateway;
                var key = mac.Replace("-", "")[..6].ToUpperInvariant();
                if (oui.TryGetValue(key, out var v)) d.Vendor = v;
                var host = names[ip].Result;
                if (host.Length > 0) d.Host = host;
                online.Add(d);
            }
            Save(store);
            var all = store.Values.ToList();
            foreach (var d in all.Where(d => !online.Contains(d))) { d.Online = false; d.IsMe = false; d.IsGateway = false; }
            var list = all.OrderByDescending(d => d.Online).ThenByDescending(d => d.IsGateway).ThenByDescending(d => d.IsMe)
                .ThenBy(d => IPAddress.TryParse(d.Ip, out var x) ? ToUint(x) : uint.MaxValue).ToList();
            return (list, null);
        }
        finally { ScanGate.Release(); }
    }

    private static async Task<string> ReverseName(string ip)
    {
        try
        {
            var t = Dns.GetHostEntryAsync(ip);
            if (await Task.WhenAny(t, Task.Delay(1500)) != t) return "";
            var n = t.Result.HostName;
            if (n == ip) return "";
            // "android-1a2b.home" → "android-1a2b"; keep it short
            foreach (var suffix in new[] { ".home", ".lan", ".local", ".localdomain", ".domain", ".router" })
                if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) n = n[..^suffix.Length];
            return n;
        }
        catch { return ""; }
    }

    // ---------------- new-device alert ----------------
    public static void StartWatch()
    {
        if (_watch != null || !AppSettings.Current.NewDeviceAlert) return;
        _watch = new System.Threading.Timer(async _ =>
        {
            try
            {
                var (list, err) = await Scan();
                if (err != null) return;
                foreach (var d in list.Where(d => d.IsNew))
                    Notify?.Invoke(Tr("Ağına yeni bir cihaz bağlandı"), $"{d.DisplayName} · {d.Ip}\n{d.VendorText}");
            }
            catch { }
        }, null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(15));
    }

    public static void StopWatch() { _watch?.Dispose(); _watch = null; }

    /// <summary>Sends a Wake-on-LAN magic packet.</summary>
    public static bool Wake(string mac)
    {
        try
        {
            var b = mac.Split('-', ':').Select(x => byte.Parse(x, NumberStyles.HexNumber)).ToArray();
            if (b.Length != 6) return false;
            var packet = Enumerable.Repeat((byte)0xFF, 6).Concat(Enumerable.Repeat(b, 16).SelectMany(x => x)).ToArray();
            using var u = new System.Net.Sockets.UdpClient { EnableBroadcast = true };
            u.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
            return true;
        }
        catch { return false; }
    }
}
