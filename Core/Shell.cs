using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace PCAsistan.Core;

/// <summary>Komut satırı araçlarını (wsl, diskpart, winget, powercfg, nvidia-smi) çalıştırma yardımcıları.</summary>
public static class Shell
{
    static Shell() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Oem => Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);

    public record Result(int ExitCode, string Output);

    public static Result Run(string exe, string args, Encoding? encoding = null, int timeoutMs = 600_000, Action<string>? onLine = null)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = encoding ?? Oem, StandardErrorEncoding = encoding ?? Oem
        };
        var sb = new StringBuilder();
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) { sb.AppendLine(e.Data); onLine?.Invoke(e.Data); } };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) { sb.AppendLine(e.Data); onLine?.Invoke(e.Data); } };
        p.Start();
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return new Result(-1, sb + Tr("\n(zaman aşımı)")); }
        p.WaitForExit();
        return new Result(p.ExitCode, sb.ToString());
    }

    /// <summary>Kullanıcının görüp etkileşebileceği bir konsol penceresinde komut açar.</summary>
    public static void OpenConsole(string command, bool keepOpen = true)
    {
        Process.Start(new ProcessStartInfo("cmd.exe", (keepOpen ? "/k " : "/c ") + command) { UseShellExecute = true });
    }

    public static string? FindOnPath(string exe, params string[] extraCandidates)
    {
        foreach (var c in extraCandidates)
            if (File.Exists(c)) return c;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                var full = Path.Combine(dir.Trim(), exe);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }

    public static long FolderSize(string dir, CancellationToken ct = default)
    {
        long s = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions
                     { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                ct.ThrowIfCancellationRequested();
                s += f.Length;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return s;
    }

    /// <summary>Klasörü kalıcı olarak siler (salt okunur dosyalar dahil). Silinemeyen dosya sayısını döndürür.</summary>
    public static int DeleteFolder(string dir)
    {
        int fail = 0;
        if (!Directory.Exists(dir)) return 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions
                     { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = 0 }))
            {
                try { if (f.IsReadOnly) f.IsReadOnly = false; } catch { }
            }
            Directory.Delete(dir, true);
        }
        catch
        {
            // Kısmen silinmiş olabilir: kalanları tek tek dene
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    try { File.Delete(f); } catch { fail++; }
                Directory.Delete(dir, true);
            }
            catch { fail = Math.Max(fail, 1); }
        }
        return fail;
    }
}
