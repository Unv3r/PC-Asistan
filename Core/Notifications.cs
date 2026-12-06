using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Which apps send the most notifications, read from Windows' own notification database
/// (via the SQLite engine that ships with Windows), and a switch to silence them.
/// </summary>
public static class Notifications
{
    public record App(string Id, string Name, int Count, DateTime? Last, bool Enabled);

    private const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    public static List<App> Scan()
    {
        var counts = ReadDatabase();
        var list = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, (count, last)) in counts)
            list[id] = new App(id, WinUtil.AppName(id), count, last, IsEnabled(id));
        // Apps registered for notifications that have none waiting right now
        using (var k = Registry.CurrentUser.OpenSubKey(SettingsKey))
            foreach (var id in k?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (list.ContainsKey(id) || id.StartsWith("NotifyIconGeneratedAumid", StringComparison.OrdinalIgnoreCase) || id.StartsWith("Windows.SystemToast", StringComparison.OrdinalIgnoreCase) || id.StartsWith("Windows.Defender", StringComparison.OrdinalIgnoreCase)) continue;
                var name = WinUtil.AppName(id);
                if (name == id && id.Contains('{')) continue;   // unresolvable system IDs
                list[id] = new App(id, name, 0, null, IsEnabled(id));
            }
        return list.Values.ToList();
    }

    private static bool IsEnabled(string id)
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(SettingsKey + "\\" + id); return k?.GetValue("Enabled") is not int e || e != 0; }
        catch { return true; }
    }

    public static FixResult SetEnabled(IEnumerable<App> apps, bool enable)
    {
        var steps = new List<string>();
        var names = new List<string>();
        var errors = new List<string>();
        foreach (var a in apps.Where(a => a.Enabled != enable))
        {
            try
            {
                var key = SettingsKey + "\\" + a.Id;
                using var k = Registry.CurrentUser.CreateSubKey(key, true);
                var old = k.GetValue("Enabled") is int v ? v.ToString() : "";
                k.SetValue("Enabled", enable ? 1 : 0, RegistryValueKind.DWord);
                steps.Add(UndoSteps.Step("reg-dword", "HKCU", key, "Enabled", old));
                names.Add(a.Name);
            }
            catch (Exception ex) { errors.Add($"{a.Name}: {ex.Message}"); }
        }
        if (steps.Count > 0)
            ActionLog.Add(ActionKind.Steps, enable ? Trf("{0} uygulamanın bildirimleri açıldı", steps.Count) : Trf("{0} uygulamanın bildirimleri kapatıldı", steps.Count),
                string.Join(", ", names.Take(6)), steps);
        return new FixResult(steps.Count, errors);
    }

    // ---------------- Notification database ----------------

    private static Dictionary<string, (int count, DateTime? last)> ReadDatabase()
    {
        var result = new Dictionary<string, (int, DateTime?)>(StringComparer.OrdinalIgnoreCase);
        var src = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
        if (!File.Exists(src)) return result;
        // Work on a copy: the live file is held open by the notification service
        var dir = Path.Combine(Path.GetTempPath(), "PCAsistan", "wpn");
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "wpn.db");
        try
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var s = src + suffix;
                var d = copy + suffix;
                if (File.Exists(d)) File.Delete(d);
                if (!File.Exists(s)) continue;
                using var input = new FileStream(s, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var output = File.Create(d);
                input.CopyTo(output);
            }
            const string sql = "SELECT h.PrimaryId, COUNT(*), MAX(n.ArrivalTime) FROM Notification n JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Type = 'toast' GROUP BY h.PrimaryId";
            foreach (var row in Query(copy, sql))
            {
                if (row[0] is not string id || id.Length == 0) continue;
                DateTime? last = null;
                if (row[2] is long ft && ft > 0) try { last = DateTime.FromFileTime(ft); } catch { }
                result[id] = ((int)(row[1] as long? ?? 0), last);
            }
        }
        catch { }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" }) try { File.Delete(copy + suffix); } catch { }
        }
        return result;
    }

    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open_v2")] private static extern int Open(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_prepare_v2")] private static extern int Prepare(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_step")] private static extern int Step(IntPtr stmt);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_count")] private static extern int ColumnCount(IntPtr stmt);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_type")] private static extern int ColumnType(IntPtr stmt, int i);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_int64")] private static extern long ColumnInt64(IntPtr stmt, int i);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_text")] private static extern IntPtr ColumnText(IntPtr stmt, int i);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_finalize")] private static extern int Finalize(IntPtr stmt);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close")] private static extern int Close(IntPtr db);

    private static List<object?[]> Query(string file, string sql)
    {
        var rows = new List<object?[]>();
        if (Open(Encoding.UTF8.GetBytes(file + "\0"), out var db, 1 /* read-only */, IntPtr.Zero) != 0) { Close(db); return rows; }
        try
        {
            if (Prepare(db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out var stmt, IntPtr.Zero) != 0) return rows;
            try
            {
                int n = ColumnCount(stmt);
                while (Step(stmt) == 100 /* SQLITE_ROW */)
                {
                    var row = new object?[n];
                    for (int i = 0; i < n; i++)
                        row[i] = ColumnType(stmt, i) switch
                        {
                            1 => ColumnInt64(stmt, i),
                            3 => Marshal.PtrToStringUTF8(ColumnText(stmt, i)),
                            _ => null
                        };
                    rows.Add(row);
                }
            }
            finally { Finalize(stmt); }
        }
        finally { Close(db); }
        return rows;
    }
}
