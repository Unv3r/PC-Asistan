using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace PCAsistan.Core;

public class DriverInfo
{
    public string Device { get; init; } = "";
    public string Class { get; init; } = "";
    public string Provider { get; init; } = "";
    public string Version { get; init; } = "";
    public DateTime? Date { get; init; }
    public string DateText => Date?.ToString("dd.MM.yyyy") ?? "–";
    public string AgeText => Date is DateTime d ? Fmt.Ago(d) : "";
    public string AgeColor => Date is DateTime d && (DateTime.Now - d).TotalDays > 730 ? "#F5B83D" : "#9AA0AE";
}

public class DriverUpdate
{
    public string Title { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string Class { get; init; } = "";
    public DateTime? Date { get; init; }
    public string DateText => Date?.ToString("dd.MM.yyyy") ?? "";
}

public class VendorTool
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string Note { get; init; } = "";
}

/// <summary>Kurulu sürücüler ve Windows Update üzerinden sunulan sürücü güncellemeleri.</summary>
public static class DriversService
{
    private static readonly Dictionary<string, string> Classes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DISPLAY"] = Tr("Ekran kartı"), ["NET"] = Tr("Ağ"), ["MEDIA"] = Tr("Ses"), ["BLUETOOTH"] = "Bluetooth", ["SYSTEM"] = Tr("Sistem"),
        ["HDC"] = Tr("Depolama"), ["SCSIADAPTER"] = Tr("Depolama"), ["CAMERA"] = Tr("Kamera"), ["IMAGE"] = Tr("Kamera"), ["BIOMETRIC"] = Tr("Parmak izi"),
        ["HIDCLASS"] = Tr("Giriş aygıtı"), ["USB"] = "USB", ["FIRMWARE"] = Tr("Ürün yazılımı (BIOS)"), ["EXTENSION"] = Tr("Uzantı"), ["SOFTWARECOMPONENT"] = Tr("Yazılım bileşeni"), ["OtherHardware"] = Tr("Diğer donanım"), ["Printers"] = Tr("Yazıcı"), ["Video"] = Tr("Ekran kartı"), ["Networking"] = Tr("Ağ"), ["Bluetooth"] = "Bluetooth"
    };

    public static string ClassName(string c) => Classes.TryGetValue(c, out var n) ? n : c;

    public static List<DriverInfo> Installed()
    {
        var list = new List<DriverInfo>();
        try
        {
            using var q = new ManagementObjectSearcher("SELECT DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate FROM Win32_PnPSignedDriver");
            foreach (ManagementObject o in q.Get())
            {
                var cls = o["DeviceClass"]?.ToString() ?? "";
                var prov = o["DriverProviderName"]?.ToString() ?? "";
                var name = o["DeviceName"]?.ToString() ?? "";
                if (name == "" || prov.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) || !Classes.ContainsKey(cls)) continue;
                if (cls is "EXTENSION" or "SOFTWARECOMPONENT" or "HIDCLASS" or "USB") continue;
                DateTime? date = null;
                try { if (o["DriverDate"] is string ds && ds.Length >= 8) date = ManagementDateTimeConverter.ToDateTime(ds); } catch { }
                list.Add(new DriverInfo { Device = name, Class = ClassName(cls), Provider = prov, Version = o["DriverVersion"]?.ToString() ?? "", Date = date });
            }
        }
        catch { }
        return list.GroupBy(d => (d.Device, d.Version)).Select(g => g.First())
                   .OrderBy(d => d.Class).ThenBy(d => d.Device).ToList();
    }

    /// <summary>Windows Update'in bu bilgisayar için sunduğu (henüz kurulmamış) sürücüler. 10–90 saniye sürebilir.</summary>
    public static List<DriverUpdate> AvailableUpdates(out string? error)
    {
        error = null;
        var list = new List<DriverUpdate>();
        try
        {
            var t = Type.GetTypeFromProgID("Microsoft.Update.Session")!;
            dynamic session = Activator.CreateInstance(t)!;
            session.ClientApplicationID = "PC Asistan";
            dynamic searcher = session.CreateUpdateSearcher();
            searcher.Online = true;
            dynamic result = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
            foreach (dynamic u in result.Updates)
            {
                DateTime? d = null;
                try { d = (DateTime)u.DriverVerDate; } catch { }
                list.Add(new DriverUpdate
                {
                    Title = u.Title ?? "",
                    Manufacturer = (string?)u.DriverManufacturer ?? "",
                    Class = ClassName((string?)u.DriverClass ?? ""),
                    Date = d
                });
            }
            Marshal.FinalReleaseComObject(session);
        }
        catch (COMException ex) { error = Trf("Windows Update'e ulaşılamadı (0x{0:X8}).", ex.HResult); }
        catch (Exception ex) { error = ex.Message; }
        return list;
    }

    /// <summary>Üreticilerin kendi güncelleme araçları (kuruluysa).</summary>
    public static List<VendorTool> VendorTools()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var list = new List<VendorTool>();
        void Add(string name, string path, string note) { if (File.Exists(path)) list.Add(new VendorTool { Name = name, Path = path, Note = note }); }
        Add("NVIDIA App", Path.Combine(pf, @"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe"), Tr("Ekran kartı (GeForce) sürücüsü"));
        Add("NVIDIA GeForce Experience", Path.Combine(pf, @"NVIDIA Corporation\NVIDIA GeForce Experience\NVIDIA GeForce Experience.exe"), Tr("Ekran kartı (GeForce) sürücüsü"));
        Add("AMD Software", Path.Combine(pf, @"AMD\CNext\CNext\RadeonSoftware.exe"), Tr("AMD ekran kartı / yonga seti sürücüsü"));
        Add("Lenovo System Update", Path.Combine(pf86, @"Lenovo\System Update\tvsu.exe"), Tr("BIOS, yonga seti ve Lenovo sürücüleri"));
        Add("Lenovo Vantage", Path.Combine(pf, @"WindowsApps\LenovoVantage.exe"), Tr("Lenovo sürücü ve BIOS güncellemeleri"));
        Add("Dell Command Update", Path.Combine(pf, @"Dell\CommandUpdate\dcu-cli.exe"), Tr("Dell sürücüleri"));
        Add("HP Support Assistant", Path.Combine(pf86, @"Hewlett-Packard\HP Support Framework\HPSF.exe"), Tr("HP sürücüleri"));
        Add("MyASUS", Path.Combine(pf, @"ASUS\ARMOURY CRATE Service\ArmouryCrate.Service.exe"), Tr("ASUS sürücüleri"));
        Add(Tr("Intel Sürücü Yardımcısı"), Path.Combine(pf86, @"Intel\Driver and Support Assistant\DSATray.exe"), Tr("Intel sürücüleri"));
        return list;
    }
}
