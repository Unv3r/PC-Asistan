using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;

namespace PCAsistan.Core;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

public static class Fmt
{
    public static string Bytes(long b)
    {
        if (b < 0) b = 0;
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = b; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{v:0} {u[i]}" : $"{v:0.#} {u[i]}";
    }

    public static string Ago(DateTime? t)
    {
        if (t is null || t.Value.Year < 1990) return Tr("Bilinmiyor");
        var d = DateTime.Now - t.Value;
        if (d.TotalDays < 1) return Tr("Bugün");
        if (d.TotalDays < 2) return Tr("Dün");
        if (d.TotalDays < 30) return Trf("{0} gün önce", (int)d.TotalDays);
        if (d.TotalDays < 365) return Trf("{0} ay önce", (int)(d.TotalDays / 30));
        return Trf("{0:0.#} yıl önce", d.TotalDays / 365);
    }

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? (t.Hours == 0 ? Trf("{0} gün", (int)t.TotalDays) : Trf("{0} gün {1} sa", (int)t.TotalDays, t.Hours))
        : t.Hours == 0 ? Trf("{0} dk", t.Minutes)
        : t.Minutes == 0 ? Trf("{0} sa", t.Hours)
        : Trf("{0} sa {1} dk", t.Hours, t.Minutes);
}

public static class Sys
{
    public static bool IsAdmin
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static void RestartAsAdmin()
    {
        try
        {
            var exe = Environment.ProcessPath!;
            Process.Start(new ProcessStartInfo(exe, "--elevated") { UseShellExecute = true, Verb = "runas" });
            ((App)Application.Current).ExitApp();
        }
        catch { /* kullanıcı UAC'yi reddetti */ }
    }

    public static void OpenInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Directory.Exists(path))
                Process.Start("explorer.exe", $"\"{path}\"");
        }
        catch { }
    }

    public static bool Confirm(string message, string? title = null) =>
        MessageBox.Show(message, title ?? Tr("Onay"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public static void Info(string message, string title = "PC Asistan") =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
}

/// <summary>Dosya/klasörleri Geri Dönüşüm Kutusu'na gönderir (geri alınabilir silme).</summary>
public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

    public static bool Send(IEnumerable<string> paths)
    {
        var list = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (list.Count == 0) return true;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = string.Join('\0', list) + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
        };
        return SHFileOperation(ref op) == 0;
    }

    public static (long size, long count) Query()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    public static void Empty() => SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
}

public static class FileCategories
{
    public static readonly string[] Order =
        { "Video", Tr("Resim"), Tr("Müzik"), Tr("Belge"), Tr("Arşiv"), "Program", Tr("Kod"), Tr("Oyun / Veri"), Tr("Sanal disk"), Tr("Sistem"), Tr("Diğer") };

    private static readonly Dictionary<string, string> Map = Build();

    private static Dictionary<string, string> Build()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string cat, string exts) { foreach (var e in exts.Split(' ')) d["." + e] = cat; }
        Add("Video", "mp4 mkv avi mov wmv flv webm m4v mpg mpeg 3gp ts m2ts vob");
        Add(Tr("Resim"), "jpg jpeg png gif bmp tif tiff webp heic heif raw cr2 nef arw dng psd svg ico avif");
        Add(Tr("Müzik"), "mp3 wav flac aac ogg m4a wma opus aiff mid");
        Add(Tr("Belge"), "pdf doc docx xls xlsx ppt pptx odt ods odp txt rtf csv md epub");
        Add(Tr("Arşiv"), "zip rar 7z tar gz bz2 xz iso img cab tgz");
        Add("Program", "exe msi msix appx dll msp");
        Add(Tr("Sanal disk"), "vhd vhdx vdi vmdk qcow2 avhdx");
        Add(Tr("Kod"), "cs js ts py java cpp c h html css json xml yml yaml sql go rs php rb sh ps1 bat ipynb");
        Add(Tr("Oyun / Veri"), "pak bin dat db sqlite vpk bundle assets unity3d bsa ba2 ucas utoc");
        Add(Tr("Sistem"), "log tmp bak old cache etl dmp evtx sys");
        return d;
    }

    public static string Of(string ext) => Map.TryGetValue(ext, out var c) ? c : Tr("Diğer");

    // Kategori adları dile göre çevrildiği için renkler de çevrilmiş adla eşleştirilir
    private static readonly Dictionary<string, string> Colors = new()
    {
        [Tr("Video")] = "#FF6B8B", [Tr("Resim")] = "#4FC3F7", [Tr("Müzik")] = "#BA8CFF", [Tr("Belge")] = "#3DD68C",
        [Tr("Arşiv")] = "#F5B83D", [Tr("Program")] = "#4F8CFF", [Tr("Kod")] = "#2DD4BF", [Tr("Oyun / Veri")] = "#FF8A4C",
        [Tr("Sanal disk")] = "#E879F9", [Tr("Sistem")] = "#8B93A7",
    };

    public static string Color(string cat) => Colors.TryGetValue(cat, out var c) ? c : "#5C6273";
}
