using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Management;

namespace PCAsistan.Core;

public class ServiceItem : Observable
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Description { get; init; } = "";
    public string Path { get; init; } = "";
    public string Company { get; init; } = "";
    public bool IsMicrosoft { get; init; }
    private string _state = "", _mode = "";
    public string State { get => _state; set { Set(ref _state, value); Raise(nameof(StateText)); Raise(nameof(StateColor)); } }
    /// <summary>auto, delayed-auto, demand, disabled</summary>
    public string Mode { get => _mode; set { Set(ref _mode, value); Raise(nameof(ModeText)); } }
    public string StateText => State switch { "Running" => Tr("Çalışıyor"), "Stopped" => Tr("Durdu"), "Paused" => Tr("Duraklatıldı"), "Start Pending" => Tr("Başlıyor"), "Stop Pending" => Tr("Duruyor"), var s => s };
    public string StateColor => State == "Running" ? "#3DD68C" : "#9AA0AE";
    public string ModeText => ServicesService.ModeName(Mode);
}

/// <summary>Windows hizmetlerini listeler, başlatır/durdurur ve başlangıç türünü değiştirir (sc.exe).</summary>
public static class ServicesService
{
    public static readonly string[] Modes = { "auto", "delayed-auto", "demand", "disabled" };

    public static string ModeName(string mode) => mode switch
    {
        "auto" => Tr("Otomatik"),
        "delayed-auto" => Tr("Otomatik (gecikmeli)"),
        "demand" => Tr("El ile"),
        "disabled" => Tr("Devre dışı"),
        "boot" or "system" => Tr("Sürücü (sistem)"),
        _ => Tr("Bilinmiyor")
    };

    private static readonly ConcurrentDictionary<string, string> _company = new(StringComparer.OrdinalIgnoreCase);

    public static List<ServiceItem> Load()
    {
        var list = new List<ServiceItem>();
        using var q = new ManagementObjectSearcher("SELECT Name, DisplayName, Description, State, StartMode, DelayedAutoStart, PathName FROM Win32_Service");
        foreach (ManagementObject o in q.Get())
        {
            var path = ExePath(o["PathName"]?.ToString() ?? "");
            var company = Company(path);
            string sm = (o["StartMode"]?.ToString() ?? "").ToLowerInvariant();
            bool delayed = o["DelayedAutoStart"] is bool b && b;
            list.Add(new ServiceItem
            {
                Name = o["Name"]?.ToString() ?? "",
                DisplayName = o["DisplayName"]?.ToString() ?? "",
                Description = o["Description"]?.ToString() ?? "",
                Path = path,
                Company = company,
                IsMicrosoft = company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
                              || path.EndsWith("svchost.exe", StringComparison.OrdinalIgnoreCase),
                State = o["State"]?.ToString() ?? "",
                Mode = sm switch { "auto" => delayed ? "delayed-auto" : "auto", "manual" => "demand", "disabled" => "disabled", _ => sm }
            });
        }
        return list.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string ExePath(string pathName)
    {
        var p = pathName.Trim();
        if (p.StartsWith('"')) { int e = p.IndexOf('"', 1); return e > 0 ? p[1..e] : p.Trim('"'); }
        int exe = p.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) p = p[..(exe + 4)];
        if (p.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            p = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + p[11..];
        else if (p.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase))
            p = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), p);
        return Environment.ExpandEnvironmentVariables(p);
    }

    private static string Company(string path) => path == "" ? "" : _company.GetOrAdd(path, p =>
    {
        try { return File.Exists(p) ? FileVersionInfo.GetVersionInfo(p).CompanyName?.Trim() ?? "" : ""; }
        catch { return ""; }
    });

    private static string? Sc(string args)
    {
        var r = Shell.Run("sc.exe", args, null, 30_000);
        if (r.ExitCode == 0) return null;
        var msg = r.Output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && !l.StartsWith("[SC]")) ?? r.Output.Trim();
        if (r.ExitCode == 5) msg = Tr("Erişim engellendi — yönetici olarak başlatman gerekiyor.");
        return msg;
    }

    /// <summary>Başlangıç türünü değiştirir. Hata varsa açıklamasını döndürür.</summary>
    public static string? SetStartMode(string name, string mode, string? previous = null, bool log = false)
    {
        if (log) SecurityService.AutoRestorePoint(Trf("{0} hizmeti değiştirilmeden önce", name));
        var err = Sc($"config \"{name}\" start= {mode}");
        if (err == null && log && previous != null)
            ActionLog.Add(ActionKind.ServiceStartMode, Trf("“{0}” hizmeti: {1} → {2}", name, ModeName(previous), ModeName(mode)), "", new[] { name, previous });
        return err;
    }

    public static string? Start(string name) => Sc($"start \"{name}\"");

    public static string? Stop(string name, string display)
    {
        var err = Sc($"stop \"{name}\"");
        if (err == null) ActionLog.Add(ActionKind.ServiceState, Trf("“{0}” hizmeti durduruldu", display), name);
        return err;
    }

    public static string CurrentState(string name)
    {
        try
        {
            using var q = new ManagementObjectSearcher($"SELECT State FROM Win32_Service WHERE Name='{name.Replace("'", "\\'")}'");
            foreach (ManagementObject o in q.Get()) return o["State"]?.ToString() ?? "";
        }
        catch { }
        return "";
    }
}
