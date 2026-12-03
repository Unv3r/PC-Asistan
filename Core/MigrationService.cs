using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCAsistan.Core;

public record MigrationResult(string Folder, int WingetCount, List<string> Manual, int VsCodeExtensions, string? Error);

/// <summary>
/// "Yeni bilgisayar paketi": kurulu programların winget listesi, elle kurulması gerekenler, VS Code eklentileri
/// ve hepsini yeni bilgisayarda kuran bir betik.
/// </summary>
public static class MigrationService
{
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PC Asistan", $"Yeni Bilgisayar Paketi {DateTime.Now:yyyy-MM-dd}");

    public static MigrationResult Create(string folder, Action<string>? progress)
    {
        Directory.CreateDirectory(folder);
        var winget = UpdatesService.Winget;
        if (winget == null) return new(folder, 0, new(), 0, "winget bulunamadı.");

        progress?.Invoke("Kurulu programlar winget ile eşleştiriliyor (1–2 dakika)…");
        var json = Path.Combine(folder, "programlar.json");
        var r = Shell.Run(winget, $"export -o \"{json}\" --accept-source-agreements --disable-interactivity", Encoding.UTF8, 300_000);
        int count = 0;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(json));
            foreach (var src in doc.RootElement.GetProperty("Sources").EnumerateArray())
                count += src.GetProperty("Packages").GetArrayLength();
        }
        catch { return new(folder, 0, new(), 0, "winget listesi oluşturulamadı.\n" + r.Output.Trim()); }

        // winget'te karşılığı olmayan programlar → elle kurulacak
        var manual = new List<string>();
        foreach (var line in r.Output.Split('\n'))
        {
            var m = Regex.Match(line, @"(?:not available from any source|hiçbir kaynakta|kaynaktan kullanılamıyor)[^:]*:\s*(.+)$", RegexOptions.IgnoreCase);
            if (m.Success) manual.Add(m.Groups[1].Value.Trim());
        }
        manual = manual.Distinct(StringComparer.OrdinalIgnoreCase)
                       .Where(n => !Regex.IsMatch(n, @"^(Microsoft (Visual C\+\+|\.NET|Edge|Update Health|Windows Desktop Runtime)|Windows |Intel|NVIDIA|Realtek|Lenovo (Vantage Service|System Interface))", RegexOptions.IgnoreCase))
                       .OrderBy(n => n).ToList();

        // VS Code eklentileri
        progress?.Invoke("VS Code eklentileri listeleniyor…");
        var exts = new List<string>();
        var code = Shell.FindOnPath("code.cmd", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Microsoft VS Code\bin\code.cmd"));
        if (code != null)
        {
            var c = Shell.Run("cmd.exe", $"/c \"\"{code}\" --list-extensions\"", Encoding.UTF8, 60_000);
            exts = c.Output.Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"^[\w-]+\.[\w.-]+$")).ToList();
            if (exts.Count > 0) File.WriteAllLines(Path.Combine(folder, "vscode-eklentileri.txt"), exts);
        }

        // WSL dağıtımları (bilgi için)
        var wsl = Shell.Run("wsl.exe", "-l -q", Encoding.Unicode, 20_000);
        var distros = wsl.ExitCode == 0 ? wsl.Output.Split('\n').Select(l => l.Trim('\0', ' ', '\r')).Where(l => l.Length > 0).ToList() : new();

        // Kurulum betiği
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine("echo PC Asistan - Yeni bilgisayar kurulumu");
        sb.AppendLine("echo.");
        sb.AppendLine($"echo {count} program winget ile kurulacak. Lisans sorularini sen onaylayacaksin.");
        sb.AppendLine("pause");
        sb.AppendLine("winget import -i \"%~dp0programlar.json\" --ignore-unavailable");
        if (exts.Count > 0)
        {
            sb.AppendLine("echo.");
            sb.AppendLine("echo VS Code eklentileri kuruluyor...");
            sb.AppendLine("where code >nul 2>nul && (for /f \"usebackq delims=\" %%e in (\"%~dp0vscode-eklentileri.txt\") do call code --install-extension %%e)");
        }
        sb.AppendLine("echo.");
        sb.AppendLine("echo Bitti. Elle kurulmasi gereken programlar icin BENIOKU.txt dosyasina bak.");
        sb.AppendLine("pause");
        File.WriteAllText(Path.Combine(folder, "kur.cmd"), sb.ToString(), new UTF8Encoding(false));

        var readme = new StringBuilder();
        readme.AppendLine("PC Asistan · Yeni Bilgisayar Paketi");
        readme.AppendLine($"Oluşturulma: {DateTime.Now:dd.MM.yyyy HH:mm} · Bilgisayar: {Environment.MachineName}");
        readme.AppendLine();
        readme.AppendLine("NASIL KULLANILIR");
        readme.AppendLine("1. Bu klasörü bir USB belleğe ya da buluta kopyala.");
        readme.AppendLine("2. Yeni bilgisayarda kur.cmd dosyasına çift tıkla.");
        readme.AppendLine($"3. winget {count} programı sırayla kurar; çıkan lisans sorularını onayla.");
        readme.AppendLine();
        if (manual.Count > 0)
        {
            readme.AppendLine($"ELLE KURULMASI GEREKENLER ({manual.Count}) — winget'te bulunamadı, üreticinin sitesinden indir:");
            foreach (var m in manual) readme.AppendLine("  • " + m);
            readme.AppendLine();
        }
        if (exts.Count > 0) readme.AppendLine($"VS Code: {exts.Count} eklenti kur.cmd tarafından kurulur (VS Code önce kurulmuş olmalı).");
        if (distros.Count > 0)
        {
            readme.AppendLine();
            readme.AppendLine("WSL DAĞITIMLARI (yeni bilgisayarda 'wsl --install -d <ad>' ile kur; dosyaları ayrıca yedekle):");
            foreach (var d in distros) readme.AppendLine("  • " + d);
        }
        readme.AppendLine();
        readme.AppendLine("UNUTMA: Tarayıcı yer imleri/parolalar hesabınla eşitlenir; Belgeler, Masaüstü ve proje klasörlerini ayrıca taşı.");
        File.WriteAllText(Path.Combine(folder, "BENİOKU.txt"), readme.ToString(), new UTF8Encoding(true));

        // PC Asistan ayarları
        try { File.Copy(Path.Combine(History.Dir, "settings.json"), Path.Combine(folder, "pc-asistan-ayarlari.json"), true); } catch { }

        ActionLog.Add(ActionKind.Other, "Yeni bilgisayar paketi oluşturuldu", folder);
        return new(folder, count, manual, exts.Count, null);
    }
}
