using System.Globalization;
using System.Management;

namespace PCAsistan.Core;

public class CoreLoad : Observable
{
    public int Index { get; init; }
    public string Label => Trf("İş parçacığı {0}", Index);
    private double _load; public double Load { get => _load; set { Set(ref _load, value); Raise(nameof(LoadText)); } }
    private double _mhz; public double Mhz { get => _mhz; set { Set(ref _mhz, value); Raise(nameof(LoadText)); } }
    public string LoadText => Trf("%{0:0} · {1:0.0} GHz", Load, Mhz / 1000);
}

public class GpuSample
{
    public string Name = "";
    public double? Temp, Load, Power, Clock, Fan;
    public long? VramUsed, VramTotal;
}

public class DiskTemp
{
    public string Name = "";
    public double? Temp;
    public double? Wear;
}

public class SensorSample
{
    public double CpuLoad;
    public double CpuMhz;
    public List<(int index, double load, double mhz)> Cores = new();
    public double? CpuTemp;          // ACPI termal bölge (anakart/işlemci yakını)
    public List<GpuSample> Gpus = new();
    public List<DiskTemp> Disks = new();
    public double RamPercent;
    /// <summary>Lenovo'nun kendi sensörlerinden gerçek işlemci sıcaklığı ve fan devirleri (yönetici + Legion).</summary>
    public int? LenovoCpu, LenovoGpu, Fan1, Fan2;
}

/// <summary>Sıcaklık ve canlı yük ölçümleri. Yönetici izni gerektirmeyen kaynakları tercih eder.</summary>
public static class SensorsService
{
    private static readonly string? NvidiaSmi = Shell.FindOnPath("nvidia-smi.exe",
        @"C:\Windows\System32\nvidia-smi.exe", @"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe");

    private static DateTime _lastDisk = DateTime.MinValue;
    private static List<DiskTemp> _disks = new();

    public static SensorSample Sample()
    {
        var s = new SensorSample();
        try
        {
            using var q = new ManagementObjectSearcher("SELECT Name, PercentProcessorTime, ProcessorFrequency, PercentProcessorPerformance FROM Win32_PerfFormattedData_Counters_ProcessorInformation");
            foreach (ManagementObject o in q.Get())
            {
                var name = (string)o["Name"];
                double load = Convert.ToDouble(o["PercentProcessorTime"]);
                double mhz = Convert.ToDouble(o["ProcessorFrequency"]) * Convert.ToDouble(o["PercentProcessorPerformance"]) / 100.0;
                if (name == "_Total") { s.CpuLoad = load; s.CpuMhz = mhz; continue; }
                if (name.EndsWith("_Total")) continue;
                var parts = name.Split(',');
                if (parts.Length == 2 && int.TryParse(parts[1], out var idx))
                    s.Cores.Add((idx, load, mhz));
            }
            s.Cores.Sort((a, b) => a.index.CompareTo(b.index));
        }
        catch { }

        try
        {
            using var q = new ManagementObjectSearcher("SELECT HighPrecisionTemperature, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            double? max = null;
            foreach (ManagementObject o in q.Get())
            {
                double k = Convert.ToDouble(o["HighPrecisionTemperature"]) / 10.0;
                if (k <= 0) k = Convert.ToDouble(o["Temperature"]);
                double c = k - 273.15;
                if (c > 5 && c < 125) max = Math.Max(max ?? 0, c);
            }
            s.CpuTemp = max;
        }
        catch { }

        if (NvidiaSmi != null)
        {
            try
            {
                var r = Shell.Run(NvidiaSmi, "--query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,power.draw,clocks.gr,fan.speed --format=csv,noheader,nounits", null, 5000);
                foreach (var line in r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = line.Split(',').Select(x => x.Trim()).ToArray();
                    if (p.Length < 8) continue;
                    double? D(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
                    s.Gpus.Add(new GpuSample
                    {
                        Name = p[0], Temp = D(p[1]), Load = D(p[2]),
                        VramUsed = D(p[3]) is double u ? (long)(u * 1024 * 1024) : null,
                        VramTotal = D(p[4]) is double t ? (long)(t * 1024 * 1024) : null,
                        Power = D(p[5]), Clock = D(p[6]), Fan = D(p[7])
                    });
                }
            }
            catch { }
        }

        // Disk sıcaklıkları yavaş değişir; 30 saniyede bir oku
        if ((DateTime.UtcNow - _lastDisk).TotalSeconds > 30)
        {
            _lastDisk = DateTime.UtcNow;
            _disks = ReadDisks();
        }
        s.Disks = _disks;

        (s.LenovoCpu, s.LenovoGpu, s.Fan1, s.Fan2) = PowerService.LenovoSensors();

        var (total, avail) = SystemInfo.Memory();
        s.RamPercent = total == 0 ? 0 : (total - avail) * 100.0 / total;
        return s;
    }

    /// <summary>NVMe/SATA disk sıcaklığı (Windows depolama güvenilirlik sayaçları; genelde yönetici izni ister).</summary>
    private static List<DiskTemp> ReadDisks()
    {
        var list = new List<DiskTemp>();
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            using var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, FriendlyName FROM MSFT_PhysicalDisk"));
            foreach (ManagementObject d in q.Get())
            {
                var dt = new DiskTemp { Name = d["FriendlyName"]?.ToString() ?? "Disk" };
                try
                {
                    foreach (ManagementObject rc in d.GetRelated("MSFT_StorageReliabilityCounter"))
                    {
                        var t = Convert.ToDouble(rc["Temperature"] ?? 0);
                        if (t > 0 && t < 120) dt.Temp = t;
                        var w = Convert.ToDouble(rc["Wear"] ?? 0);
                        if (w > 0) dt.Wear = w;
                    }
                }
                catch { }
                list.Add(dt);
            }
        }
        catch { }
        return list;
    }
}
