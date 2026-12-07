using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;

namespace PCAsistan.Core;

/// <summary>Health of one physical disk from Windows' storage reliability counters (SMART).</summary>
public class DiskHealth
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public long Size { get; set; }
    /// <summary>0 healthy, 1 warning, 2 unhealthy (Windows' own verdict); 5 unknown.</summary>
    public int Status { get; set; } = 5;
    public double? Temp, TempMax, Wear, PowerOnHours, ReadErrors, WriteErrors, StartStops;
    public bool CountersRead { get; set; }
    public HopState State => Status == 2 || ReadErrors > 0 || WriteErrors > 0 || Wear >= 90 ? HopState.Bad
        : Status == 1 || Wear >= 70 || Temp >= 65 ? HopState.Warn : Status == 0 ? HopState.Ok : HopState.Skipped;
}

/// <summary>A device Windows reports a problem for (yellow mark in Device Manager).</summary>
public record DeviceProblem(string Name, string Class, int Code, string Id)
{
    public string CodeText => Code switch
    {
        1 or 18 => Tr("Sürücü düzgün kurulmamış"),
        3 => Tr("Sürücü bozuk ya da bellek yetersiz"),
        10 => Tr("Aygıt başlatılamıyor"),
        12 => Tr("Yeterli kaynak bulunamadı"),
        14 => Tr("Yeniden başlatma gerekiyor"),
        19 => Tr("Kayıt defteri bilgisi bozuk"),
        21 or 47 => Tr("Kaldırılıyor / güvenle çıkarıldı"),
        22 => Tr("Devre dışı bırakılmış"),
        24 => Tr("Aygıt bağlı değil ya da sürücüsü eksik"),
        28 => Tr("Sürücü yüklü değil"),
        31 => Tr("Sürücü yüklenemedi"),
        32 => Tr("Sürücü hizmeti devre dışı"),
        39 => Tr("Sürücü bozuk ya da eksik"),
        43 => Tr("Windows aygıtı durdurdu (hata bildirdi)"),
        45 => Tr("Aygıt şu an bağlı değil"),
        52 => Tr("Sürücü imzası doğrulanamadı"),
        _ => Trf("Hata kodu {0}", Code)
    };
}

/// <summary>Counts of hardware-related problems in the event logs.</summary>
public record HwEvents(int Whea, int DiskErrors, int Shutdowns, int BlueScreens, int DisplayResets, DateTime? LastMemTest, bool? MemTestOk);

public record BatterySummary(double Health, int Cycles);

/// <summary>Hardware health: disks (SMART), battery, devices with problems, hardware errors and the memory test.</summary>
public static class HwHealthService
{
    public static List<DiskHealth> Disks()
    {
        var list = new List<DiskHealth>();
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            using var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk"));
            foreach (ManagementObject d in q.Get())
            {
                int media = Convert.ToInt32(d["MediaType"] ?? 0), bus = Convert.ToInt32(d["BusType"] ?? 0);
                var h = new DiskHealth
                {
                    Name = d["FriendlyName"]?.ToString()?.Trim() ?? "Disk",
                    Kind = media == 3 ? "HDD" : bus == 17 ? "NVMe SSD" : media == 4 ? "SSD" : bus == 7 ? "USB" : Tr("Disk"),
                    Size = Convert.ToInt64(d["Size"] ?? 0L),
                    Status = Convert.ToInt32(d["HealthStatus"] ?? 5)
                };
                try
                {
                    foreach (ManagementObject rc in d.GetRelated("MSFT_StorageReliabilityCounter"))
                    {
                        double? V(string n) { try { var v = rc[n]; return v == null ? null : Convert.ToDouble(v); } catch { return null; } }
                        h.CountersRead = true;
                        h.Temp = V("Temperature") is > 0 and < 120 and var t ? t : null;
                        h.TempMax = V("TemperatureMax") is > 0 and < 120 and var tm ? tm : null;
                        h.Wear = V("Wear");
                        h.PowerOnHours = V("PowerOnHours");
                        h.ReadErrors = V("ReadErrorsUncorrected");
                        h.WriteErrors = V("WriteErrorsUncorrected");
                        h.StartStops = V("StartStopCycleCount");
                    }
                }
                catch { }
                list.Add(h);
            }
        }
        catch { }
        return list;
    }

    public static BatterySummary? Battery()
    {
        try
        {
            long design = 0, full = 0; int cycles = 0;
            using (var a = new ManagementObjectSearcher(@"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData"))
                foreach (ManagementObject o in a.Get()) design = Convert.ToInt64(o["DesignedCapacity"]);
            using (var b = new ManagementObjectSearcher(@"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"))
                foreach (ManagementObject o in b.Get()) full = Convert.ToInt64(o["FullChargedCapacity"]);
            try
            {
                using var c = new ManagementObjectSearcher(@"root\wmi", "SELECT CycleCount FROM BatteryCycleCount");
                foreach (ManagementObject o in c.Get()) cycles = Convert.ToInt32(o["CycleCount"]);
            }
            catch { }
            return design > 0 && full > 0 ? new BatterySummary(Math.Min(100, full * 100.0 / design), cycles) : null;
        }
        catch { return null; }
    }

    public static List<DeviceProblem> Devices()
    {
        var list = new List<DeviceProblem>();
        try
        {
            using var q = new ManagementObjectSearcher("SELECT Name, PNPClass, ConfigManagerErrorCode, PNPDeviceID, Present FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0");
            foreach (ManagementObject o in q.Get())
            {
                int code = Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0);
                // 22 = disabled on purpose, 45 = not plugged in now: not problems
                if (code is 0 or 22 or 45) continue;
                try { if (o["Present"] is bool present && !present) continue; } catch { }
                list.Add(new DeviceProblem(o["Name"]?.ToString() ?? Tr("Bilinmeyen aygıt"), o["PNPClass"]?.ToString() ?? "", code, o["PNPDeviceID"]?.ToString() ?? ""));
            }
        }
        catch { }
        return list;
    }

    private const long Day = 86_400_000L;

    private static int Count(string xpath)
    {
        int n = 0;
        try
        {
            using var r = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath));
            for (EventRecord? e; n < 5000 && (e = r.ReadEvent()) != null; n++) e.Dispose();
        }
        catch { }
        return n;
    }

    public static HwEvents Events(int days = 30)
    {
        string w = $"TimeCreated[timediff(@SystemTime) <= {days * Day}]";
        int whea = Count($"*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and Level<=3 and {w}]]");
        int disk = Count($"*[System[((Provider[@Name='disk'] and (EventID=7 or EventID=51 or EventID=153)) or (Provider[@Name='Ntfs'] and EventID=55) or ((Provider[@Name='stornvme'] or Provider[@Name='storahci']) and EventID=129)) and {w}]]");
        int shut = Count($"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and {w}]]");
        int bsod = Count($"*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001 and {w}]]");
        int disp = Count($"*[System[Provider[@Name='Display'] and EventID=4101 and {w}]]");
        DateTime? memAt = null; bool? memOk = null;
        try
        {
            using var r = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                "*[System[Provider[@Name='Microsoft-Windows-MemoryDiagnostics-Results'] and (EventID=1101 or EventID=1201 or EventID=1102 or EventID=1202)]]") { ReverseDirection = true });
            using var e = r.ReadEvent();
            if (e != null) { memAt = e.TimeCreated; memOk = e.Id is 1101 or 1201; }
        }
        catch { }
        return new HwEvents(whea, disk, shut, bsod, disp, memAt, memOk);
    }

    /// <summary>Asks Windows to look for hardware changes again (often brings a missing device back). Admin.</summary>
    public static string? ScanDevices()
    {
        var r = Shell.Run("pnputil.exe", "/scan-devices", null, 60_000);
        ActionLog.Add(ActionKind.Other, Tr("Aygıtlar yeniden tarandı"), Tr("Donanım Sağlığı sayfasından"));
        return r.ExitCode == 0 ? null : r.Output.Trim();
    }

    /// <summary>Restarts a device with a problem (disable + enable). Admin.</summary>
    public static string? RestartDevice(DeviceProblem d)
    {
        var r = Shell.Run("pnputil.exe", $"/restart-device \"{d.Id}\"", null, 60_000);
        ActionLog.Add(ActionKind.Other, Trf("“{0}” yeniden başlatıldı", d.Name), Tr("Donanım Sağlığı sayfasından"));
        return r.ExitCode == 0 ? null : r.Output.Trim();
    }

    public static void OpenDeviceManager()
    {
        try { Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true }); } catch { }
    }

    /// <summary>Opens Windows Memory Diagnostic (the user chooses "restart now" or "next time").</summary>
    public static void MemoryTest()
    {
        try { Process.Start(new ProcessStartInfo("mdsched.exe") { UseShellExecute = true }); } catch { }
    }
}
