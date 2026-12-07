using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PCAsistan.Core;

public enum HopState { Pending, Running, Ok, Warn, Bad, Skipped }

/// <summary>One link of the path PC → adapter → router → provider → internet (and DNS).</summary>
public class DiagStep
{
    public string Key { get; init; } = "";
    public string Title { get; set; } = "";
    public HopState State { get; set; } = HopState.Pending;
    public string Value { get; set; } = "";     // short, shown under the node ("4 ms", "-62 dBm")
    public string Detail { get; set; } = "";    // one sentence explaining the result
}

public record PingStats(int Sent, int Ok, double Avg, double Min, double Max, double Jitter)
{
    public double Loss => Sent == 0 ? 0 : (Sent - Ok) * 100.0 / Sent;
}

/// <summary>Network troubleshooter: tests each link of the connection in order, and one-click repairs.</summary>
public static class NetDiagService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static async Task<PingStats> PingMany(IPAddress ip, int count, int gapMs = 150, int timeout = 1500, int ttl = 128)
    {
        var ok = new List<double>();
        using var p = new Ping();
        for (int i = 0; i < count; i++)
        {
            try
            {
                var r = await p.SendPingAsync(ip, timeout, new byte[32], new PingOptions(ttl, true));
                if (r.Status == IPStatus.Success) ok.Add(r.RoundtripTime);
            }
            catch { }
            if (gapMs > 0) await Task.Delay(gapMs);
        }
        double jitter = ok.Count > 1 ? ok.Zip(ok.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
        return new PingStats(count, ok.Count, ok.Count > 0 ? ok.Average() : 0, ok.Count > 0 ? ok.Min() : 0, ok.Count > 0 ? ok.Max() : 0, jitter);
    }

    private static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        if (b.Length != 4) return false;
        return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
               || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) /* CGNAT */ || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>First router outside the home network (the provider's side), found like traceroute.</summary>
    public static async Task<IPAddress?> FirstProviderHop(IPAddress target)
    {
        using var p = new Ping();
        IPAddress? lastPrivate = null;
        for (int ttl = 1; ttl <= 8; ttl++)
        {
            try
            {
                var r = await p.SendPingAsync(target, 1200, new byte[32], new PingOptions(ttl, true));
                if (r.Status is IPStatus.TtlExpired or IPStatus.TimeExceeded && r.Address != null)
                {
                    if (!IsPrivate(r.Address)) return r.Address;
                    lastPrivate = r.Address;
                }
                else if (r.Status == IPStatus.Success) return ttl > 1 ? lastPrivate : null;
            }
            catch { }
        }
        return null;
    }

    public static bool ProxyEnabled(out string server)
    {
        server = "";
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            server = k?.GetValue("ProxyServer") as string ?? "";
            return k?.GetValue("ProxyEnable") is int i && i == 1;
        }
        catch { return false; }
    }

    /// <summary>Runs all checks in order. <paramref name="update"/> is called after every change (on a worker thread).</summary>
    public static async Task<List<DiagStep>> Run(Action<List<DiagStep>> update, CancellationToken ct)
    {
        var steps = new List<DiagStep>
        {
            new() { Key = "pc", Title = Tr("Bilgisayar") },
            new() { Key = "link", Title = Tr("Wi-Fi / Kablo") },
            new() { Key = "router", Title = Tr("Modem") },
            new() { Key = "isp", Title = Tr("Operatör") },
            new() { Key = "net", Title = Tr("İnternet") },
            new() { Key = "dns", Title = "DNS" },
        };
        DiagStep S(string k) => steps.First(s => s.Key == k);
        void Set(string key, HopState st, string value, string detail)
        {
            var s = S(key); s.State = st; s.Value = value; s.Detail = detail;
            update(steps);
        }
        void Skip(params string[] keys)
        {
            foreach (var k in keys) { var s = S(k); s.State = HopState.Skipped; s.Value = "–"; s.Detail = Tr("Önceki adım çalışmadığı için denenmedi."); }
            update(steps);
        }

        // 1. This PC: an adapter that is up with an address
        S("pc").State = HopState.Running; update(steps);
        var c = await Task.Run(NetHealthService.Connection, ct);
        if (c == null || c.Ipv4.Length == 0)
        {
            Set("pc", HopState.Bad, Tr("Bağlı değil"), Tr("Etkin bir ağ bağlantısı yok: Wi-Fi kapalı, kablo takılı değil ya da ağ kartı devre dışı."));
            Skip("link", "router", "isp", "net", "dns");
            return steps;
        }
        if (c.Ipv4.StartsWith("169.254."))
        {
            Set("pc", HopState.Bad, c.Ipv4, Tr("Modemden IP adresi alınamadı (169.254.x.x). Modemi yeniden başlatmak ya da aşağıdan “IP adresini yenile” işe yarar."));
            Skip("link", "router", "isp", "net", "dns");
            return steps;
        }
        bool proxy = ProxyEnabled(out var proxyServer);
        Set("pc", proxy ? HopState.Warn : HopState.Ok, c.Ipv4,
            proxy ? Trf("Bir proxy sunucusu ayarlı ({0}). Bilerek kurmadıysan internet sorunlarına yol açabilir.", proxyServer)
                  : Trf("{0} bağdaştırıcısı çalışıyor, IP adresi {1}.", c.Description.Length > 0 ? c.Description : c.Adapter, c.Ipv4));

        // 2. The link: Wi-Fi signal, or cable speed
        S("link").State = HopState.Running; update(steps);
        if (c.Type == "Wi-Fi")
        {
            var (w, _, _) = await Task.Run(NetHealthService.Wifi, ct);
            int rssi = w?.Rssi ?? -100;
            var st = rssi >= -65 ? HopState.Ok : rssi >= -72 ? HopState.Warn : HopState.Bad;
            Set("link", st, w?.Rssi is int r ? $"{r} dBm" : "–",
                (w == null ? Tr("Wi-Fi bilgisi okunamadı.") : Trf("{0}, {1} kanal {2}, bağlantı hızı {3:0} Mbps. ", w.Ssid, w.Band, w.Channel, w.RxMbps)) +
                (st == HopState.Ok ? Tr("Sinyal iyi.") : st == HopState.Warn ? Tr("Sinyal orta: hız düşebilir, arada takılmalar olabilir.") : Tr("Sinyal zayıf: kopmaların ve yavaşlığın en olası sebebi. Modeme yaklaş ya da 2,4 GHz'i dene.")));
        }
        else
        {
            var st = c.SpeedBps >= 1_000_000_000 ? HopState.Ok : c.SpeedBps >= 100_000_000 ? HopState.Warn : HopState.Bad;
            Set("link", st, c.SpeedBps >= 1_000_000_000 ? $"{c.SpeedBps / 1e9:0.#} Gbps" : $"{c.SpeedBps / 1e6:0} Mbps",
                st == HopState.Ok ? Tr("Kablo bağlantısı tam hızda.") :
                Trf("Kablo {0:0} Mbps hızda bağlı. 1 Gbit hat için kablo (Cat5e veya üstü) ve port 1 Gbps olmalı; kabloyu ya da modemdeki portu değiştirmeyi dene.", c.SpeedBps / 1e6));
        }

        // 3. Router
        S("router").State = HopState.Running; update(steps);
        if (!IPAddress.TryParse(c.Gateway, out var gw))
        {
            Set("router", HopState.Bad, Tr("Yok"), Tr("Ağ geçidi (modem) adresi yok. IP adresini yenilemek ya da modemi yeniden başlatmak gerekebilir."));
            Skip("isp", "net", "dns");
            return steps;
        }
        var g = await PingMany(gw, 20, 100);
        if (g.Ok == 0)
            Set("router", HopState.Warn, Tr("Yanıt yok"), Tr("Modem ping'e yanıt vermiyor. Bazı modemler bunu kapatır; internet çalışıyorsa sorun değil."));
        else
        {
            var st = g.Loss >= 5 || g.Avg > 30 || g.Max > 150 ? HopState.Bad : g.Loss > 0 || g.Avg > 8 || g.Max > 50 ? HopState.Warn : HopState.Ok;
            Set("router", st, $"{g.Avg:0} ms",
                Trf("Ortalama {0:0} ms, en kötü {1:0} ms, kayıp %{2:0}. ", g.Avg, g.Max, g.Loss) +
                (st == HopState.Ok ? Tr("Bilgisayar ile modem arası sağlıklı.") :
                 c.Type == "Wi-Fi" ? Tr("Bilgisayar ile modem arası sorunlu: Wi-Fi sinyali zayıf ya da kanal kalabalık. Kablo ile modem arası 1–2 ms olmalı.")
                                   : Tr("Kabloya rağmen modem yavaş yanıt veriyor: modem yoğun ya da yeniden başlatılmalı.")));
        }

        // 4. Provider (first hop outside the home)
        S("isp").State = HopState.Running; update(steps);
        var target = IPAddress.Parse("1.1.1.1");
        var hop = await FirstProviderHop(target);
        if (hop == null)
            Set("isp", HopState.Skipped, "–", Tr("Operatörün ilk yönlendiricisi yanıt vermedi (çoğu zaman normaldir)."));
        else
        {
            var h = await PingMany(hop, 10, 100);
            if (h.Ok == 0) Set("isp", HopState.Skipped, "–", Trf("Operatörün yönlendiricisi ({0}) ping'e yanıt vermiyor (çoğu zaman normaldir).", hop));
            else
            {
                double extra = Math.Max(0, h.Avg - g.Avg);
                var st = h.Loss >= 10 || extra > 40 ? HopState.Bad : h.Loss > 0 || extra > 15 ? HopState.Warn : HopState.Ok;
                Set("isp", st, $"{h.Avg:0} ms", Trf("Operatöre ulaşma {0:0} ms (modemden sonra +{1:0} ms), kayıp %{2:0}. ", h.Avg, extra, h.Loss) +
                    (st == HopState.Ok ? Tr("Modem ile operatör arası (hat) sağlıklı.") : Tr("Hat tarafında gecikme ya da kayıp var: modemi yeniden başlat, sürerse operatörü ara.")));
            }
        }

        // 5. Internet
        S("net").State = HopState.Running; update(steps);
        var i1 = await PingMany(target, 10, 100);
        var i2 = await PingMany(IPAddress.Parse("8.8.8.8"), 5, 100);
        bool web = false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            var body = await Http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt", cts.Token);
            web = body.Contains("Microsoft Connect Test");
        }
        catch { }
        if (i1.Ok + i2.Ok == 0 && !web)
            Set("net", HopState.Bad, Tr("Yok"), Tr("İnternete ulaşılamıyor. Modem çalışıyorsa sorun hatta ya da operatörde: modemin internet ışığına bak, modemi yeniden başlat."));
        else
        {
            var best = i1.Ok > 0 ? i1 : i2;
            double loss = (i1.Loss + i2.Loss) / 2;
            var st = !web ? HopState.Warn : loss >= 5 || best.Avg > 80 ? HopState.Bad : loss > 0 || best.Avg > 40 || best.Jitter > 15 ? HopState.Warn : HopState.Ok;
            Set("net", st, best.Ok > 0 ? $"{best.Avg:0} ms" : "–",
                (!web ? Tr("Ping çalışıyor ama web sayfası açılamadı: proxy, güvenlik duvarı ya da otel/kafe giriş sayfası olabilir. ") : "") +
                (best.Ok > 0 ? Trf("Ortalama {0:0} ms, dalgalanma {1:0} ms, kayıp %{2:0}.", best.Avg, best.Jitter, loss) : ""));
        }

        // 6. DNS (the system's resolver)
        S("dns").State = HopState.Running; update(steps);
        var names = new[] { "google.com", "microsoft.com", "wikipedia.org", "cloudflare.com" };
        var times = new List<double>(); int fail = 0;
        foreach (var n in names)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var t = Dns.GetHostAddressesAsync(Guid.NewGuid().ToString("N")[..8] + "." + n, ct);   // random name: skips the cache
                await Task.WhenAny(t, Task.Delay(3000, ct));
                if (t.IsCompleted) times.Add(sw.Elapsed.TotalMilliseconds);
                else fail++;
            }
            catch (SocketException) { times.Add(sw.Elapsed.TotalMilliseconds); }   // "no such host" is still an answer
            catch { fail++; }
        }
        if (times.Count == 0)
            Set("dns", HopState.Bad, Tr("Yanıt yok"), Tr("DNS yanıt vermiyor: siteler açılmaz. “DNS önbelleğini temizle”yi dene ya da İnternet ve Wi-Fi sayfasından başka bir DNS seç."));
        else
        {
            times.Sort();
            double med = times[times.Count / 2];
            var st = fail > 0 || med > 150 ? HopState.Bad : med > 60 ? HopState.Warn : HopState.Ok;
            Set("dns", st, $"{med:0} ms", Trf("Ad çözümleme ortanca {0:0} ms{1}. ", med, fail > 0 ? Trf(", {0} istek yanıtsız", fail) : "") +
                (st == HopState.Ok ? Tr("Hızlı.") : Tr("Yavaş: İnternet ve Wi-Fi sayfasındaki DNS karşılaştırmasıyla daha hızlısını seçebilirsin.")));
        }
        return steps;
    }

    /// <summary>Plain-language verdict from the steps.</summary>
    public static (HopState state, string title, string text) Verdict(List<DiagStep> steps)
    {
        var bad = steps.FirstOrDefault(s => s.State == HopState.Bad);
        var warn = steps.FirstOrDefault(s => s.State == HopState.Warn);
        var s0 = bad ?? warn;
        if (s0 == null) return (HopState.Ok, Tr("Bağlantın sağlıklı görünüyor"), Tr("Hiçbir adımda sorun bulunmadı. Sorun ara ara oluyorsa Bağlantı Geçmişi sayfası ne zaman olduğunu gösterir."));
        string where = s0.Key switch
        {
            "pc" => Tr("Sorun bu bilgisayarda"),
            "link" => Tr("Sorun Wi-Fi bağlantısında"),
            "router" => Tr("Sorun bilgisayar ile modem arasında"),
            "isp" => Tr("Sorun hatta / operatörde"),
            "net" => Tr("Sorun internete çıkışta"),
            _ => Tr("Sorun DNS'te"),
        };
        return (s0.State, where, s0.Detail);
    }

    // ---------------- Latency under load (bufferbloat) ----------------
    /// <summary>Pings while the line is busy downloading. Returns idle and loaded latency; a big jump means calls and games lag when someone downloads.</summary>
    public static async Task<(double idle, double loaded)> LoadedLatency(Action<string, double>? live, CancellationToken ct)
    {
        var ip = IPAddress.Parse("1.1.1.1");
        var idle = await PingMany(ip, 10, 100);
        live?.Invoke("idle", idle.Avg);
        var samples = new List<double>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sw = Stopwatch.StartNew();
        var load = Enumerable.Range(0, 4).Select(async _ =>
        {
            try
            {
                var b = new byte[81920];
                while (sw.Elapsed.TotalSeconds < 10 && !stop.IsCancellationRequested)
                {
                    using var r = await Http.GetAsync("https://speed.cloudflare.com/__down?bytes=50000000", HttpCompletionOption.ResponseHeadersRead, stop.Token);
                    using var s = await r.Content.ReadAsStreamAsync(stop.Token);
                    while (sw.Elapsed.TotalSeconds < 10 && await s.ReadAsync(b, stop.Token) > 0) { }
                }
            }
            catch { }
        }).ToList();
        using var p = new Ping();
        await Task.Delay(1500, ct);   // let the download ramp up
        while (sw.Elapsed.TotalSeconds < 10)
        {
            try
            {
                var r = await p.SendPingAsync(ip, 2000);
                if (r.Status == IPStatus.Success) { samples.Add(r.RoundtripTime); live?.Invoke("loaded", samples.Average()); }
            }
            catch { }
            await Task.Delay(200, ct);
        }
        stop.Cancel();
        await Task.WhenAll(load);
        return (idle.Avg, samples.Count > 0 ? samples.Average() : 0);
    }

    public static string BloatGrade(double idle, double loaded)
    {
        double d = Math.Max(0, loaded - idle);
        return d < 5 ? "A+" : d < 30 ? "A" : d < 60 ? "B" : d < 200 ? "C" : d < 400 ? "D" : "F";
    }

    // ---------------- Repairs ----------------
    public record Repair(string Id, string Title, string Description, bool NeedsAdmin, bool NeedsRestart);

    public static readonly Repair[] Repairs =
    {
        new("flushdns", Tr("DNS önbelleğini temizle"), Tr("Eski ya da bozuk ad kayıtlarını siler. Bir site açılmıyor ama diğerleri açılıyorsa ilk denenecek şey."), false, false),
        new("renew", Tr("IP adresini yenile"), Tr("Modemden yeni bir IP adresi ister. “Kısıtlı bağlantı” ya da 169.254 ile başlayan adreste işe yarar. Bağlantı birkaç saniye kopar."), true, false),
        new("arp", Tr("Yerel ağ önbelleğini temizle (ARP)"), Tr("Ev ağındaki cihaz adres listesini sıfırlar. Modem değiştikten sonra ya da yerel cihazlara ulaşılamıyorsa."), true, false),
        new("adapter", Tr("Ağ kartını yeniden başlat"), Tr("Wi-Fi ya da Ethernet kartını kapatıp açar; takılan sürücüyü düzeltir. Bağlantı 5–10 saniye kopar."), true, false),
        new("proxy", Tr("Proxy ayarını kapat"), Tr("Bir program ya da eski ayar sistem proxy'si bıraktıysa kapatır. Şirket ağında bilerek kullanıyorsan yapma."), false, false),
        new("winsock", Tr("Ağ yığınını sıfırla (Winsock + TCP/IP)"), Tr("Bozulan ağ ayarlarını Windows varsayılanına döndürür. Hiçbir şey işe yaramadığında son çare. Yeniden başlatma gerekir; VPN programları yeniden kurulmak isteyebilir."), true, true),
    };

    private static string ActiveAdapter() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderByDescending(i => i.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .Select(i => i.Name).FirstOrDefault() ?? "";

    /// <summary>Runs one repair. Returns null on success, else the error text.</summary>
    public static string? RunRepair(string id)
    {
        Shell.Result r;
        string Q(string s) => "'" + s.Replace("'", "''") + "'";
        switch (id)
        {
            case "flushdns":
                r = Shell.Run("ipconfig.exe", "/flushdns", null, 20_000);
                break;
            case "renew":
                Shell.Run("ipconfig.exe", "/release", null, 30_000);
                r = Shell.Run("ipconfig.exe", "/renew", null, 60_000);
                break;
            case "arp":
                r = Shell.Run("netsh.exe", "interface ip delete arpcache", null, 20_000);
                break;
            case "adapter":
            {
                var name = ActiveAdapter();
                if (name.Length == 0) return Tr("Etkin ağ bağdaştırıcısı bulunamadı.");
                r = WinUtil.PowerShell($"$ProgressPreference='SilentlyContinue'; Restart-NetAdapter -Name {Q(name)} -Confirm:$false", 60_000);
                break;
            }
            case "proxy":
                try
                {
                    using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", true);
                    k?.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);
                    r = new Shell.Result(0, "");
                }
                catch (Exception ex) { return ex.Message; }
                break;
            case "winsock":
                r = Shell.Run("netsh.exe", "winsock reset", null, 60_000);
                if (r.ExitCode == 0) Shell.Run("netsh.exe", "int ip reset", null, 60_000);
                break;
            default:
                return Tr("Bilinmeyen işlem.");
        }
        if (r.ExitCode != 0) return r.Output.Trim().Length > 0 ? r.Output.Trim() : Trf("Hata kodu {0}", r.ExitCode);
        var rep = Repairs.First(x => x.Id == id);
        ActionLog.Add(ActionKind.Other, Tr("Ağ onarımı: ") + rep.Title);
        return null;
    }
}
