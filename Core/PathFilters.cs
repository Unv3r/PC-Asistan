namespace PCAsistan.Core;

/// <summary>Analizlerde gizlenebilecek sistem ve geliştirici klasörleri.</summary>
public static class PathFilters
{
    private static readonly string[] SystemDirs =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
    };

    private static readonly string[] SystemParts =
        { "\\$Recycle.Bin\\", "\\System Volume Information\\", "\\Recovery\\", "\\$WinREAgent\\", "\\steamapps\\" };

    /// <summary>Paket yöneticisi önbellekleri ve proje bağımlılıkları: aynı dosyalar burada doğal olarak tekrarlanır.</summary>
    private static readonly string[] DevParts =
    {
        "\\node_modules\\", "\\.git\\", "\\.gradle\\", "\\.nuget\\", "\\.m2\\", "\\.android\\", "\\.cargo\\", "\\.rustup\\",
        "\\site-packages\\", "\\.venv\\", "\\venv\\", "\\__pycache__\\", "\\.cache\\", "\\.expo\\", "\\.vscode\\extensions\\",
        "\\.ollama\\", "\\Library\\PackageCache\\", "\\bin\\Debug\\", "\\bin\\Release\\", "\\obj\\", "\\.next\\", "\\dist\\", "\\build\\intermediates\\"
    };

    public static bool IsSystem(string path) =>
        SystemDirs.Any(d => d.Length > 0 && path.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase))
        || SystemParts.Any(n => path.Contains(n, StringComparison.OrdinalIgnoreCase));

    public static bool IsDev(string path) =>
        DevParts.Any(n => path.Contains(n, StringComparison.OrdinalIgnoreCase));
}
