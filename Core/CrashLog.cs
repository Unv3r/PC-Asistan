using System.IO;

namespace PCAsistan.Core;

/// <summary>Records PC Asistan's own unexpected errors (%LocalAppData%\PCAsistan\crash.log) so they can be found and fixed.</summary>
public static class CrashLog
{
    public static string FilePath => Path.Combine(History.Dir, "crash.log");
    private static readonly object Gate = new();

    public static void Write(string kind, Exception? ex)
    {
        if (ex == null) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(History.Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    // Keep the newer half
                    var text = File.ReadAllText(FilePath);
                    File.WriteAllText(FilePath, text[(text.Length / 2)..]);
                }
                File.AppendAllText(FilePath,
                    $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} [{kind}] {Installer.Version}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch { }
    }

    /// <summary>How many errors were recorded since a given time.</summary>
    public static int CountSince(DateTime from)
    {
        try
        {
            if (!File.Exists(FilePath)) return 0;
            int n = 0;
            foreach (var line in File.ReadLines(FilePath))
                if (line.StartsWith("==== ") && line.Length >= 24 && DateTime.TryParse(line[5..24], out var t) && t >= from) n++;
            return n;
        }
        catch { return 0; }
    }
}
