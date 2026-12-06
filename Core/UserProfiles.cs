using System.IO;
using System.Management;
using System.Security.Principal;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>User profile folders under C:\Users: whose they are, whether the account still exists, how big and how old.</summary>
public static class UserProfiles
{
    public enum Kind { Current, Active, DeletedAccount, Orphan, Unknown }

    public record Profile(Kind Kind, string Sid, string Path, string Account, DateTime? LastUsed, long Size, bool Loaded);

    private const string ListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    private static readonly HashSet<string> SkipFolders = new(StringComparer.OrdinalIgnoreCase)
    { "Public", "Default", "Default User", "All Users", "desktop.ini" };

    public static List<Profile> Scan(Action<string> progress)
    {
        var list = new List<Profile>();
        var me = WindowsIdentity.GetCurrent().User?.Value ?? "";
        var loaded = new HashSet<string>(Registry.Users.GetSubKeyNames(), StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        progress(Tr("Profil kayıtları okunuyor…"));
        using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(ListKey))
        {
            foreach (var sid in root?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (!sid.StartsWith("S-1-5-21-") && !sid.StartsWith("S-1-12-")) continue;   // system accounts
                using var k = root!.OpenSubKey(sid);
                var path = Environment.ExpandEnvironmentVariables(k?.GetValue("ProfileImagePath") as string ?? "");
                if (path.Length == 0) continue;
                known.Add(path.TrimEnd('\\'));
                var clean = sid.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? sid[..^4] : sid;
                string account = "";
                Kind kind;
                try { account = new SecurityIdentifier(clean).Translate(typeof(NTAccount)).Value; kind = Kind.Active; }
                catch (IdentityNotMappedException) { kind = clean.StartsWith("S-1-12-") ? Kind.Unknown : Kind.DeletedAccount; }
                catch { kind = Kind.Unknown; }
                if (clean.Equals(me, StringComparison.OrdinalIgnoreCase)) kind = Kind.Current;
                // Only old profiles are measured: the size of a profile still in use isn't actionable here and takes long
                bool measure = kind is Kind.DeletedAccount or Kind.Unknown && Directory.Exists(path);
                if (measure) progress(Trf("{0} ölçülüyor…", path));
                list.Add(new Profile(kind, sid, path, account, LastUse(k!, path), measure ? WinUtil.FolderSize(path) : 0, loaded.Contains(clean)));
            }
        }

        // Folders in C:\Users that no profile entry points to
        var usersDir = System.IO.Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))!;
        foreach (var dir in Directory.GetDirectories(usersDir))
        {
            var name = System.IO.Path.GetFileName(dir);
            if (SkipFolders.Contains(name) || known.Contains(dir.TrimEnd('\\'))) continue;
            try { if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue; } catch { continue; }
            progress(Trf("{0} ölçülüyor…", dir));
            DateTime? last = null;
            try { last = new DirectoryInfo(dir).LastWriteTime; } catch { }
            list.Add(new Profile(Kind.Orphan, "", dir, "", last, WinUtil.FolderSize(dir), false));
        }
        return list;
    }

    private static DateTime? LastUse(RegistryKey k, string path)
    {
        try
        {
            if (k.GetValue("LocalProfileUnloadTimeHigh") is int hi && k.GetValue("LocalProfileUnloadTimeLow") is int lo && hi != 0)
                return DateTime.FromFileTime(((long)(uint)hi << 32) | (uint)lo);
        }
        catch { }
        try { var f = new FileInfo(System.IO.Path.Combine(path, "NTUSER.DAT")); if (f.Exists) return f.LastWriteTime; } catch { }
        return null;
    }

    public static FixResult Remove(IEnumerable<Profile> profiles)
    {
        if (!Sys.IsAdmin) return new FixResult(0, new() { Tr("Profil silmek için yönetici modu gerekir.") });
        var errors = new List<string>();
        var done = new List<string>();
        long bytes = 0;
        foreach (var p in profiles)
        {
            if (p.Kind is not (Kind.DeletedAccount or Kind.Orphan) || p.Loaded) continue;
            try
            {
                if (p.Kind == Kind.DeletedAccount)
                {
                    // Windows' own way: removes the folder and the profile entry together
                    using var s = new ManagementObjectSearcher($"SELECT * FROM Win32_UserProfile WHERE SID = '{p.Sid.Replace("'", "")}'");
                    var found = false;
                    foreach (ManagementObject o in s.Get()) using (o) { o.Delete(); found = true; }
                    if (!found) { errors.Add(Trf("{0}: profil kaydı bulunamadı", p.Path)); continue; }
                }
                else if (!RecycleBin.Send(new[] { p.Path }) || Directory.Exists(p.Path))
                {
                    errors.Add(Trf("{0}: silinemedi (bir program kullanıyor olabilir)", p.Path));
                    continue;
                }
                done.Add(p.Path);
                bytes += p.Size;
            }
            catch (Exception ex) { errors.Add($"{p.Path}: {ex.Message}"); }
        }
        if (done.Count > 0)
            ActionLog.Add(ActionKind.Other, Trf("{0} eski kullanıcı profili silindi ({1})", done.Count, Fmt.Bytes(bytes)), string.Join(", ", done));
        return new FixResult(done.Count, errors, done.Count > 0 ? Trf("✓ {0} profil silindi, {1} yer açıldı.", done.Count, Fmt.Bytes(bytes)) : null);
    }
}
