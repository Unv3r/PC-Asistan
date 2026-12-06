using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Installed fonts: broken registrations, duplicate copies, font files nothing refers to, and fonts programs added.
/// Windows' own fonts (owned by TrustedInstaller) are never offered for removal.
/// </summary>
public static class Fonts
{
    public enum Kind { Broken, Duplicate, Unregistered, Added }

    public record Font(Kind Kind, string Name, string File, bool Machine, string RegName, string RegData, long Size, DateTime? Added, string DuplicateOf = "");

    private const string Key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";
    private static readonly string[] Exts = { ".ttf", ".otf", ".ttc", ".fon", ".fnt", ".otc" };

    public static string SystemDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
    public static string UserDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Fonts");

    public record Result(List<Font> Fonts, int Total, int WindowsOwn);

    public static Result Scan(Action<string> progress)
    {
        progress(Tr("Yazı tipi kayıtları okunuyor…"));
        var list = new List<Font>();
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var registered = new List<(string name, string file, bool machine, string data)>();
        foreach (var machine in new[] { true, false })
        {
            using var k = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(Key);
            foreach (var name in k?.GetValueNames() ?? Array.Empty<string>())
            {
                if (k!.GetValue(name) is not string data || data.Length == 0) continue;
                var file = Path.IsPathRooted(data) ? data : Path.Combine(machine ? SystemDir : UserDir, data);
                if (!machine && !File.Exists(file) && File.Exists(Path.Combine(SystemDir, data))) file = Path.Combine(SystemDir, data);
                referenced.Add(file);
                registered.Add((name, file, machine, data));
            }
        }

        int windowsOwn = 0;
        var added = new List<(string name, string file, bool machine, string data, long size)>();
        progress(Tr("Yazı tipi dosyaları kontrol ediliyor…"));
        foreach (var (name, file, machine, data) in registered)
        {
            var fi = new FileInfo(file);
            if (!fi.Exists)
            {
                list.Add(new Font(Kind.Broken, Clean(name), file, machine, name, data, 0, null));
                continue;
            }
            if (IsWindowsOwn(file)) { windowsOwn++; continue; }
            added.Add((name, file, machine, data, fi.Length));
        }

        // Same font installed more than once (identical content): keep the first, offer the rest
        progress(Tr("Kopyalar aranıyor…"));
        var firstByHash = new Dictionary<string, string>();
        foreach (var a in added.OrderByDescending(a => a.machine))
        {
            var hash = Hash(a.file);
            if (hash != null && firstByHash.TryGetValue(hash, out var first) && !first.Equals(a.file, StringComparison.OrdinalIgnoreCase))
                list.Add(new Font(Kind.Duplicate, Clean(a.name), a.file, a.machine, a.name, a.data, a.size, Created(a.file), Clean(first)));
            else
            {
                if (hash != null) firstByHash.TryAdd(hash, a.name);
                list.Add(new Font(Kind.Added, Clean(a.name), a.file, a.machine, a.name, a.data, a.size, Created(a.file)));
            }
        }

        // Font files lying in the font folders that no registration refers to
        foreach (var (dir, machine) in new[] { (SystemDir, true), (UserDir, false) })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (!Exts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) || referenced.Contains(f)) continue;
                if (IsWindowsOwn(f)) continue;
                var fi = new FileInfo(f);
                list.Add(new Font(Kind.Unregistered, Path.GetFileNameWithoutExtension(f), f, machine, "", "", fi.Length, fi.CreationTime));
            }
        }
        return new Result(list, registered.Count, windowsOwn);
    }

    private static string Clean(string regName) =>
        System.Text.RegularExpressions.Regex.Replace(regName, @"\s*\((TrueType|OpenType|All res|VGA res|[^)]*res)\)\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();

    private static DateTime? Created(string f) { try { return File.GetCreationTime(f); } catch { return null; } }

    private static bool IsWindowsOwn(string file)
    {
        try
        {
            var owner = new FileInfo(file).GetAccessControl().GetOwner(typeof(NTAccount))?.Value ?? "";
            return owner.EndsWith("TrustedInstaller", StringComparison.OrdinalIgnoreCase);
        }
        catch { return true; }   // can't tell → treat as Windows' own, never offer it
    }

    private static string? Hash(string file)
    {
        try { using var s = File.OpenRead(file); return Convert.ToHexString(SHA1.HashData(s)) + s.Length; }
        catch { return null; }
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern int RemoveFontResourceEx(string name, uint fl, IntPtr pdv);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);

    /// <summary>Removes fonts: registration deleted, file moved to a backup folder. Both come back from Action History.</summary>
    public static FixResult Remove(IEnumerable<Font> fonts)
    {
        var steps = new List<string>();
        var errors = new List<string>();
        int done = 0;
        long bytes = 0;
        var backupDir = Path.Combine(UndoSteps.BackupDir, "fonts", DateTime.Now.ToString("yyyy-MM-dd_HHmmss"));
        foreach (var f in fonts)
        {
            if (f.Machine && !Sys.IsAdmin) { errors.Add(Trf("{0}: yönetici modu gerekir", f.Name)); continue; }
            try
            {
                if (f.Kind != Kind.Broken && File.Exists(f.File))
                {
                    RemoveFontResourceEx(f.File, 0, IntPtr.Zero);
                    Directory.CreateDirectory(backupDir);
                    var dest = Path.Combine(backupDir, Path.GetFileName(f.File));
                    try { File.Move(f.File, dest); }
                    catch (IOException) { errors.Add(Trf("{0}: kullanımda; bilgisayarı yeniden başlattıktan sonra tekrar dene", f.Name)); continue; }
                    steps.Add(UndoSteps.Step("move", dest, f.File));
                    bytes += f.Size;
                }
                if (f.RegName.Length > 0)
                {
                    using var k = (f.Machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(Key, true);
                    k?.DeleteValue(f.RegName, false);
                    steps.Add(UndoSteps.Step("reg-set", f.Machine ? "HKLM" : "HKCU", Key, f.RegName, f.RegData));
                }
                done++;
            }
            catch (Exception ex) { errors.Add($"{f.Name}: {ex.Message}"); }
        }
        if (steps.Count > 0)
        {
            SendMessageTimeout((IntPtr)0xffff, 0x001D /* WM_FONTCHANGE */, IntPtr.Zero, IntPtr.Zero, 2, 1000, out _);
            ActionLog.Add(ActionKind.Steps, Trf("{0} yazı tipi kaldırıldı ({1})", done, Fmt.Bytes(bytes)), backupDir, steps);
        }
        return new FixResult(done, errors, done > 0 ? Trf("✓ {0} yazı tipi kaldırıldı. Açık programlar listelerini yeniden açılınca günceller.", done) : null);
    }
}
