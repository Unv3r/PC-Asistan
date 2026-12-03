using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PCAsistan.Core;

/// <summary>
/// Telefondan komut: ntfy'de "&lt;konu&gt;-komut" konusuna "PIN komut" yazılır (ör. "4821 durum").
/// Bilgisayar 20 saniyede bir yeni mesajlara bakar, yanıtı normal bildirim konusuna gönderir.
/// </summary>
public static class RemoteService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static System.Threading.Timer? _timer;
    private static long _since;
    private static bool _busy;
    private static int _badPins;
    public static Func<Task<long>>? RunClean;
    public static Action? RunBackup;

    public static string CommandTopic => AppSettings.Current.NtfyTopic.Trim() + "-komut";
    public static bool Ready
    {
        get
        {
            var s = AppSettings.Current;
            return s.RemoteEnabled && NotifyService.Configured && s.RemotePin.Trim().Length >= 4;
        }
    }

    public static readonly string Help =
        "Komutlar (önce PIN, sonra komut; ör. \"1234 durum\"):\n" +
        "durum – işlemci, bellek, sıcaklık, pil, disk\n" +
        "temizle – güvenli hızlı temizlik\n" +
        "yedekle – yedeklemeyi şimdi başlat\n" +
        "kilitle – ekranı kilitle\n" +
        "uyku – uyku moduna al\n" +
        "kapat – 2 dakika içinde kapat (\"iptal\" ile durdurulur)\n" +
        "iptal – bekleyen kapatmayı iptal et";

    public static void Start()
    {
        _since = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _timer ??= new System.Threading.Timer(_ => _ = Poll(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20));
    }

    public static void Stop() { _timer?.Dispose(); _timer = null; }

    private static async Task Poll()
    {
        if (_busy || !Ready) return;
        _busy = true;
        try
        {
            var s = AppSettings.Current;
            var server = s.NtfyServer.TrimEnd('/');
            if (!server.StartsWith("http", StringComparison.OrdinalIgnoreCase)) server = "https://" + server;
            var url = $"{server}/{Uri.EscapeDataString(CommandTopic)}/json?poll=1&since={_since}";
            var body = await Http.GetStringAsync(url);
            foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                JsonElement m;
                try { m = JsonDocument.Parse(line).RootElement.Clone(); } catch { continue; }
                long ts = 0;
                if (m.TryGetProperty("time", out var t) && t.TryGetInt64(out ts)) _since = Math.Max(_since, ts + 1);
                if (!m.TryGetProperty("event", out var ev) || ev.GetString() != "message") continue;
                // 5 dakikadan eski komutları çalıştırma (bilgisayar kapalıyken gönderilenler)
                if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts > 300) continue;
                var text = m.TryGetProperty("message", out var msg) ? msg.GetString() ?? "" : "";
                await Handle(text.Trim());
            }
        }
        catch { }
        finally { _busy = false; }
    }

    private static async Task Handle(string text)
    {
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || parts[0] != AppSettings.Current.RemotePin.Trim())
        {
            if (++_badPins == 5) NotifyService.Fire("Yanlış PIN ile komut denemesi", "Komut konusuna yanlış PIN'li 5 mesaj geldi. Konu adını değiştirmeyi düşün.", 4, "warning");
            return;
        }
        var cmd = parts[1].ToLowerInvariant().Replace("ı", "i").Trim();
        string reply;
        switch (cmd)
        {
            case "durum": reply = await Task.Run(Status); break;
            case "temizle":
                long freed = RunClean != null ? await RunClean() : await Task.Run(Autostart.RunSafeClean);
                reply = $"Temizlik tamamlandı: {Fmt.Bytes(freed)} boşaltıldı."; break;
            case "yedekle":
                if (RunBackup == null) { reply = "Yedekleme başlatılamadı."; break; }
                RunBackup(); reply = "Yedekleme başladı; bitince haber vereceğim."; break;
            case "kilitle": LockWorkStation(); reply = "Ekran kilitlendi."; break;
            case "uyku":
                await NotifyService.SendAsync("PC Asistan", "Bilgisayar uyku moduna geçiyor.", 3, "zzz");
                await Task.Delay(1500);
                SetSuspendState(false, false, false);
                Log(cmd); return;
            case "kapat":
                Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 120 /c \"PC Asistan: telefondan kapatma komutu\"") { CreateNoWindow = true, UseShellExecute = false });
                reply = "Bilgisayar 2 dakika içinde kapanacak. Durdurmak için \"PIN iptal\" yaz."; break;
            case "iptal":
                Process.Start(new ProcessStartInfo("shutdown.exe", "/a") { CreateNoWindow = true, UseShellExecute = false });
                reply = "Kapatma iptal edildi."; break;
            case "yardim" or "yardım" or "?": reply = Help; break;
            default: reply = $"Bilinmeyen komut: {cmd}\n\n{Help}"; break;
        }
        Log(cmd);
        await NotifyService.SendAsync("PC Asistan", reply, 3, "computer");
    }

    private static void Log(string cmd) => ActionLog.Add(ActionKind.Other, $"Telefondan komut: {cmd}");

    public static string Status()
    {
        var lines = new List<string>();
        try
        {
            SystemInfo.CpuPercent(); Thread.Sleep(800);
            double cpu = SystemInfo.CpuPercent();
            var (total, avail) = SystemInfo.Memory();
            lines.Add($"İşlemci %{cpu:0} · Bellek %{(total - avail) * 100.0 / Math.Max(1, total):0}");
        }
        catch { }
        try
        {
            var smp = SensorsService.Sample();
            var cpuT = smp.LenovoCpu ?? smp.CpuTemp;
            var gpuT = smp.Gpus.FirstOrDefault()?.Temp;
            if (cpuT != null || gpuT != null) lines.Add("Sıcaklık: " + string.Join(", ", new[] { cpuT != null ? $"işlemci {cpuT:0}°C" : null, gpuT != null ? $"ekran kartı {gpuT:0}°C" : null }.Where(x => x != null)));
        }
        catch { }
        try
        {
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if (ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
                lines.Add($"Pil %{ps.BatteryLifePercent * 100:0} · {(ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? "prizde" : "pille çalışıyor")}");
        }
        catch { }
        foreach (var v in SystemInfo.Volumes()) lines.Add($"{v.Name.TrimEnd('\\')} %{v.Percent:0} dolu ({Fmt.Bytes(v.Free)} boş)");
        lines.Add($"Açık kalma süresi: {Fmt.Duration(TimeSpan.FromMilliseconds(Environment.TickCount64))}");
        if (GameModeService.ActiveGame is string g) lines.Add($"Oyun: {g}");
        if (ScreenTimeService.IdleSeconds() > 300) lines.Add($"Bilgisayar {ScreenTimeService.IdleSeconds() / 60:0} dakikadır boşta.");
        return string.Join("\n", lines);
    }

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
}
