using System.Net.Http;
using System.Net.Http.Json;

namespace PCAsistan.Core;

/// <summary>
/// Telefona bildirim: ntfy (https://ntfy.sh) üzerinden. Telefona ntfy uygulamasını kurup aynı konuya (topic)
/// abone olmak yeterli. Hesap gerekmez; konu adı tahmin edilemeyecek kadar uzun ve rastgele olmalı.
/// </summary>
public static class NotifyService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static bool Configured => AppSettings.Current.NtfyEnabled && !string.IsNullOrWhiteSpace(AppSettings.Current.NtfyTopic);

    public static string NewTopic() => "pcasistan-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    /// <summary>Bildirim gönderir. priority: 1 (en düşük) – 5 (acil). Hata varsa açıklama döndürür.</summary>
    public static async Task<string?> SendAsync(string title, string message, int priority = 3, string tag = "computer", bool force = false)
    {
        var s = AppSettings.Current;
        if (!force && !Configured) return Tr("Telefon bildirimleri kapalı.");
        if (string.IsNullOrWhiteSpace(s.NtfyTopic)) return Tr("Konu adı boş.");
        try
        {
            var server = s.NtfyServer.TrimEnd('/');
            if (!server.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !server.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                server = "https://" + server;
            var body = new { topic = s.NtfyTopic.Trim(), title, message, priority, tags = new[] { tag } };
            var r = await Http.PostAsJsonAsync(server, body);
            return r.IsSuccessStatusCode ? null : Trf("Sunucu yanıtı: {0} {1}", (int)r.StatusCode, r.ReasonPhrase);
        }
        catch (Exception ex) { return ex.Message; }
    }

    public static void Fire(string title, string message, int priority = 3, string tag = "computer")
    {
        if (Configured) _ = SendAsync(title, message, priority, tag);
    }
}
