using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>How fast the battery drains while the laptop sleeps, from Windows' own battery report.</summary>
public static class SleepDrain
{
    public record Session(DateTime Start, DateTime End, double PercentLost, double PerHour, bool Modern);

    public record Info(bool HasBattery, bool ModernStandby, bool HibernateOn, int? HibernateAfterDcSeconds, List<Session> Sessions)
    {
        public double AveragePerHour => Sessions.Count == 0 ? 0 : Sessions.Sum(s => s.PercentLost) / Math.Max(0.01, Sessions.Sum(s => (s.End - s.Start).TotalHours));
    }

    private static readonly string[] SleepTypes = { "Suspend", "ConnectedStandby", "ModernStandby", "Standby" };

    public static Info Load()
    {
        var report = BatteryService.Load();
        var modern = IsModernStandby();
        var sessions = new List<Session>();
        var u = report.Usage.OrderBy(x => x.time).ToList();
        for (int i = 0; i + 1 < u.Count; i++)
        {
            var (t, type, ac, charge, full) = u[i];
            if (!SleepTypes.Contains(type, StringComparer.OrdinalIgnoreCase) || ac || full <= 0) continue;
            var next = u[i + 1];
            var hours = (next.time - t).TotalHours;
            if (hours < 0.25) continue;                       // too short to say anything
            if (next.charge > charge) continue;               // plugged in while asleep: charged, not drained
            double lost = (charge - next.charge) * 100.0 / full;
            sessions.Add(new Session(t, next.time, lost, lost / hours, type.Contains("Standby", StringComparison.OrdinalIgnoreCase) || modern));
        }
        return new Info(report.HasBattery, modern, HibernateEnabled(), HibernateAfter(), sessions);
    }

    private static bool IsModernStandby()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            if (k?.GetValue("CsEnabled") is int cs && cs == 1) return true;
            if (k?.GetValue("PlatformAoAcOverride") is int ov && ov == 0) return false;
        }
        catch { }
        // The first block of "powercfg /a" lists the states that are available
        var available = Shell.Run("powercfg.exe", "/a", null, 15_000).Output.Replace("\r", "").Split("\n\n")[0];
        return available.Contains("(S0", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HibernateEnabled()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            if (k?.GetValue("HibernateEnabled") is int h) return h == 1;
        }
        catch { }
        return File.Exists(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "hiberfil.sys"));
    }

    /// <summary>"Hibernate after" on battery, in seconds (0 = never). Null if it couldn't be read.</summary>
    public static int? HibernateAfter()
    {
        var r = Shell.Run("powercfg.exe", "/q SCHEME_CURRENT SUB_SLEEP HIBERNATEIDLE", null, 15_000);
        var hex = Regex.Matches(r.Output, @"0x([0-9a-fA-F]{8})").Select(m => m.Groups[1].Value).ToList();
        // min, max, increment, AC index, DC index → the last one is the battery value
        return hex.Count >= 2 ? Convert.ToInt32(hex[^1], 16) : null;
    }

    /// <summary>Makes the laptop hibernate after the given time asleep on battery. Logged with an undo step.</summary>
    public static string? SetHibernateAfter(int seconds)
    {
        var old = HibernateAfter();
        var r = Shell.Run("powercfg.exe", $"/setdcvalueindex SCHEME_CURRENT SUB_SLEEP HIBERNATEIDLE {seconds}", null, 15_000);
        if (r.ExitCode != 0) return r.Output.Trim();
        Shell.Run("powercfg.exe", "/setactive SCHEME_CURRENT", null, 15_000);
        if (old != null)
            ActionLog.Add(ActionKind.Steps, Trf("Pilde {0} uykudan sonra hazırda bekleme ayarlandı", Fmt.Duration(TimeSpan.FromSeconds(seconds))),
                Trf("Önceki: {0}", old == 0 ? Tr("hiçbir zaman") : Fmt.Duration(TimeSpan.FromSeconds(old.Value))),
                new[]
                {
                    // undo steps run last-to-first: put the old value back, then re-apply the scheme
                    UndoSteps.Step("run", "powercfg.exe", "/setactive SCHEME_CURRENT"),
                    UndoSteps.Step("run", "powercfg.exe", $"/setdcvalueindex SCHEME_CURRENT SUB_SLEEP HIBERNATEIDLE {old}")
                });
        return null;
    }

    /// <summary>Windows' detailed modern-standby report (which components kept the PC awake). Returns the HTML path or an error.</summary>
    public static (string? path, string? error) SleepStudy()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PCAsistan");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "uyku-raporu.html");
        var r = Shell.Run("powercfg.exe", $"/sleepstudy /output \"{file}\"", null, 120_000);
        return File.Exists(file) ? (file, null) : (null, r.Output.Trim());
    }
}
