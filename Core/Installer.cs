using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>
/// Per-user install without a separate setup tool. The same executable acts as its own installer:
/// started with a file name containing "setup" (e.g. PCAsistan-4.1.0-Setup.exe) or with --install, it shows the setup window;
/// the installed copy uninstalls itself with --uninstall (used by Windows Settings > Apps).
/// No admin rights are needed: files go to %LocalAppData%\Programs\PC Asistan and registry entries to HKCU.
/// </summary>
public static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PCAsistan";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PC Asistan");
    public static string InstalledExe => Path.Combine(InstallDir, "PCAsistan.exe");
    private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "PC Asistan.lnk");
    private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PC Asistan.lnk");

    public static string Version
    {
        get
        {
            var v = typeof(Installer).Assembly.GetName().Version;
            return v == null ? "" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    private static string Self => Environment.ProcessPath ?? "";

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool RunningInstalled => string.Equals(Path.GetFullPath(Self), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when this run should show the setup window instead of the app.</summary>
    public static bool IsSetupLaunch(ICollection<string> args) =>
        !RunningInstalled && (args.Contains("--install") || Path.GetFileNameWithoutExtension(Self).Contains("setup", StringComparison.OrdinalIgnoreCase));

    /// <summary>Running copies of the installed app (they keep the file locked).</summary>
    private static List<Process> InstalledProcesses()
    {
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName("PCAsistan"))
        {
            if (p.Id == Environment.ProcessId) continue;
            try
            {
                var path = p.MainModule?.FileName;
                if (path != null && path.StartsWith(InstallDir + "\\", StringComparison.OrdinalIgnoreCase)) { list.Add(p); continue; }
            }
            catch { }
            p.Dispose();
        }
        return list;
    }

    public static bool InstalledRunning() { var l = InstalledProcesses(); l.ForEach(p => p.Dispose()); return l.Count > 0; }

    private static void CloseInstalled()
    {
        foreach (var p in InstalledProcesses())
            using (p)
                try { p.Kill(); p.WaitForExit(5000); } catch { }
    }

    /// <summary>Copies this executable to the install folder and registers it. Throws on failure.</summary>
    public static void Install(bool desktopShortcut)
    {
        CloseInstalled();
        Directory.CreateDirectory(InstallDir);
        if (File.Exists(InstalledExe))
        {
            // A copy that couldn't be closed still allows renaming; the app deletes PCAsistan.eski*.exe at startup
            try { File.Delete(InstalledExe); }
            catch { File.Move(InstalledExe, Path.Combine(InstallDir, $"PCAsistan.eski{DateTime.Now:yyyyMMddHHmmss}.exe")); }
        }
        File.Copy(Self, InstalledExe);

        CreateShortcut(StartMenuLink);
        if (desktopShortcut) CreateShortcut(DesktopLink);
        else if (File.Exists(DesktopLink)) File.Delete(DesktopLink);

        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey, true))
        {
            k.SetValue("DisplayName", "PC Asistan");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "PC Asistan");
            k.SetValue("DisplayIcon", InstalledExe);
            k.SetValue("InstallLocation", InstallDir);
            k.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
            k.SetValue("URLInfoAbout", "https://github.com/Unv3r/PC-Asistan");
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        // "Start with Windows" set from a portable copy: point it at the installed one
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true))
            if (run?.GetValue("PCAsistan") != null) run.SetValue("PCAsistan", $"\"{InstalledExe}\" --tray");
    }

    /// <summary>After an in-app update: show the new version in Settings > Apps.</summary>
    public static void SetRegisteredVersion(string version, long size)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallKey, true);
            if (k == null) return;
            k.SetValue("DisplayVersion", version);
            k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
        }
        catch { }
    }

    private static void CreateShortcut(string link)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell");
        dynamic shell = Activator.CreateInstance(t)!;
        try
        {
            dynamic s = shell.CreateShortcut(link);
            s.TargetPath = InstalledExe;
            s.WorkingDirectory = InstallDir;
            s.IconLocation = InstalledExe + ",0";
            s.Description = Tr("Bilgisayar bakım merkezi");
            s.Save();
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(s);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    private static bool TaskPointsHere()
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{Autostart.TaskName}\" /XML")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var xml = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return p.ExitCode == 0 && xml.Contains(InstallDir, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static void StartInstalled()
    {
        try { Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir }); } catch { }
    }

    /// <summary>Interactive uninstall (--uninstall). Removes what the app added to the system, then its own folder.</summary>
    public static void Uninstall()
    {
        if (!Sys.Confirm(Tr("PC Asistan bu bilgisayardan kaldırılsın mı?"), Tr("PC Asistan'ı kaldır"))) return;
        bool wipeData = Sys.Confirm(Tr("Ayarlar, işlem geçmişi, ekran süresi ve klasör büyümesi kayıtları da silinsin mi?\n\nHayır dersen yeniden kurduğunda kaldığın yerden devam eder."), Tr("PC Asistan'ı kaldır"));

        CloseInstalled();
        try
        {
            if (AppSettings.Current.FocusHostsApplied) FocusService.RemoveHosts();
            // Only remove entries that point at the installed copy (a portable copy may still be in use)
            using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (run?.GetValue("PCAsistan") is string cmd && cmd.Contains(InstallDir, StringComparison.OrdinalIgnoreCase))
                    run.DeleteValue("PCAsistan", false);
            if (TaskPointsHere()) Autostart.SetAutoClean(false, DayOfWeek.Sunday, 0);
        }
        catch { }
        foreach (var l in new[] { StartMenuLink, DesktopLink })
            try { if (File.Exists(l)) File.Delete(l); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        if (wipeData)
            try { Directory.Delete(History.Dir, true); } catch { }

        Sys.Info(Tr("PC Asistan kaldırıldı."));

        // The running exe can't delete itself: keep retrying for up to a minute until this process has exited
        var dir = InstallDir;
        if (Directory.Exists(dir))
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe",
                    $"/c for /l %i in (1,1,60) do @(ping 127.0.0.1 -n 2 >nul & rmdir /s /q \"{dir}\" 2>nul & if not exist \"{dir}\" exit /b)")
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
            }
            catch { }
        }
    }
}
