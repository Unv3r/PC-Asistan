using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace PCAsistan.Core;

public class BatteryReport
{
    public bool HasBattery { get; set; }
    public string Name { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Chemistry { get; set; } = "";
    public long Design { get; set; }
    public long Full { get; set; }
    public int Cycles { get; set; }
    public TimeSpan? RuntimeFull { get; set; }
    public TimeSpan? RuntimeDesign { get; set; }
    public double HealthPercent => Design == 0 ? 0 : Math.Min(100, Full * 100.0 / Design);
    /// <summary>(tarih, tam şarj kapasitesinin tasarım kapasitesine oranı %)</summary>
    public List<(DateTime date, double health, int cycles)> History { get; } = new();
    /// <summary>(zaman, şarj %, prizde mi)</summary>
    public List<(DateTime time, double charge, bool ac)> Recent { get; } = new();
    /// <summary>Ham kullanım kayıtları: tür (Active, Suspend, ConnectedStandby…), şarj (mWh), tam kapasite.</summary>
    public List<(DateTime time, string type, bool ac, long charge, long full)> Usage { get; } = new();
    public string HtmlPath { get; set; } = "";
}

/// <summary>Windows'un yerleşik pil raporunu (powercfg /batteryreport) okur.</summary>
public static class BatteryService
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "PCAsistan");

    public static BatteryReport Load()
    {
        Directory.CreateDirectory(Dir);
        var xmlPath = Path.Combine(Dir, "battery.xml");
        var r = new BatteryReport { HtmlPath = Path.Combine(Dir, "pil-raporu.html") };
        Shell.Run("powercfg.exe", $"/batteryreport /xml /output \"{xmlPath}\"", null, 60_000);
        if (!File.Exists(xmlPath)) return r;

        var doc = XDocument.Load(xmlPath);
        XNamespace ns = doc.Root!.Name.Namespace;
        var bat = doc.Root.Element(ns + "Batteries")?.Element(ns + "Battery");
        if (bat == null) return r;

        string V(XElement? e, string n) => e?.Element(ns + n)?.Value ?? "";
        r.HasBattery = true;
        r.Name = V(bat, "Id");
        r.Manufacturer = V(bat, "Manufacturer");
        r.Chemistry = V(bat, "Chemistry") switch { "Li-I" => Tr("Lityum iyon"), "LiP" => Tr("Lityum polimer"), var c => c };
        long.TryParse(V(bat, "DesignCapacity"), out var design); r.Design = design;
        long.TryParse(V(bat, "FullChargeCapacity"), out var full); r.Full = full;
        int.TryParse(V(bat, "CycleCount"), out var cyc); r.Cycles = cyc;

        var est = doc.Root.Element(ns + "RuntimeEstimates");
        r.RuntimeFull = Dur(est?.Element(ns + "FullChargeCapacity")?.Element(ns + "ActiveRuntime")?.Value);
        r.RuntimeDesign = Dur(est?.Element(ns + "DesignCapacity")?.Element(ns + "ActiveRuntime")?.Value);

        foreach (var h in doc.Root.Element(ns + "History")?.Elements(ns + "HistoryEntry") ?? Enumerable.Empty<XElement>())
        {
            if (!DateTime.TryParse((string?)h.Attribute("LocalEndDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
            long.TryParse((string?)h.Attribute("DesignCapacity"), out var dc);
            long.TryParse((string?)h.Attribute("FullChargeCapacity"), out var fc);
            int.TryParse((string?)h.Attribute("CycleCount"), out var cc);
            if (dc > 0 && fc > 0) r.History.Add((d, Math.Min(100, fc * 100.0 / dc), cc));
        }

        foreach (var u in doc.Root.Element(ns + "RecentUsage")?.Elements(ns + "UsageEntry") ?? Enumerable.Empty<XElement>())
        {
            if (!DateTime.TryParse((string?)u.Attribute("LocalTimestamp"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) continue;
            long.TryParse((string?)u.Attribute("ChargeCapacity"), out var ch);
            long.TryParse((string?)u.Attribute("FullChargeCapacity"), out var fc);
            if (fc > 0) r.Recent.Add((t, Math.Min(100, ch * 100.0 / fc), (string?)u.Attribute("Ac") == "1"));
            r.Usage.Add((t, (string?)u.Attribute("EntryType") ?? "", (string?)u.Attribute("Ac") == "1", ch, fc));
        }
        return r;
    }

    public static void OpenHtml(BatteryReport r)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(r.HtmlPath)!);
        Shell.Run("powercfg.exe", $"/batteryreport /output \"{r.HtmlPath}\"", null, 60_000);
        if (File.Exists(r.HtmlPath))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r.HtmlPath) { UseShellExecute = true });
    }

    private static TimeSpan? Dur(string? iso)
    {
        if (string.IsNullOrEmpty(iso)) return null;
        try { var t = System.Xml.XmlConvert.ToTimeSpan(iso); return t.TotalSeconds > 0 ? t : null; } catch { return null; }
    }
}
