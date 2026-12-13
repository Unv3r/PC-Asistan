using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>A display mode (resolution and refresh rate) a monitor accepts.</summary>
public record DisplayMode(int Width, int Height, int Hz)
{
    public long Area => (long)Width * Height;
    public string Text => $"{Width} × {Height} · {Hz} Hz";
}

/// <summary>One monitor that is turned on, as Windows drives it.</summary>
public class MonitorInfo
{
    public string Device = "";           // \\.\DISPLAY1
    public string Name = "";             // friendly name from the monitor (EDID)
    public string DevicePath = "";
    public int Output;                   // DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY
    public bool Primary;
    public DisplayMode? Current;
    public List<DisplayMode> Modes = new();
    public int X, Y;
    public int Scale;                    // percent, 0 if unknown
    public double Inches;
    public int Year;
    public bool HdrSupported, HdrOn;
    public uint AdapterLow; public int AdapterHigh; public uint TargetId;
    /// <summary>The refresh rate the signal really runs at (display configuration); the older GDI value can be wrong.</summary>
    public int PathHz;

    public bool Internal => Output is 6 or 11 or 13 || Output == unchecked((int)0x80000000);
    public string Connection => Output switch
    {
        0 => "VGA", 4 => "DVI", 5 => "HDMI", 10 => "DisplayPort", 15 => "Miracast",
        6 or 11 or 13 => Tr("Dahili ekran"), 16 or 17 => Tr("USB / sanal"), _ when Output == unchecked((int)0x80000000) => Tr("Dahili ekran"), _ => Tr("Diğer")
    };
    /// <summary>The largest resolution the monitor offers: its own (native) resolution on practically every panel.</summary>
    public DisplayMode? Native => Modes.OrderByDescending(m => m.Area).ThenByDescending(m => m.Hz).FirstOrDefault();
    /// <summary>The highest refresh rate at the current resolution.</summary>
    public int MaxHzHere => Current == null ? 0 : Modes.Where(m => m.Width == Current.Width && m.Height == Current.Height).Select(m => m.Hz).DefaultIfEmpty(0).Max();
    public int MaxHz => Modes.Select(m => m.Hz).DefaultIfEmpty(0).Max();

    public string Title => Name.Length > 0 ? Name : Device.Replace(@"\\.\", "");
    public string SizeText => Inches > 0 ? $"{Inches:0.#}\"" : "–";
    public string ResText => Current == null ? "–" : $"{Current.Width} × {Current.Height}";
    public string HzText => Current == null ? "–" : MaxHzHere > Current.Hz ? Trf("{0} Hz (en fazla {1})", Current.Hz, MaxHzHere) : $"{Current.Hz} Hz";
    public string ScaleText => Scale > 0 ? $"%{Scale}" : "–";
    public string HdrText => !HdrSupported ? Tr("Desteklemiyor") : HdrOn ? Tr("Açık") : Tr("Kapalı");
    public string Role => Primary ? Tr("Ana ekran") : "";
}

/// <summary>Graphics card as Windows sees it.</summary>
public record GpuInfo(string Name, string DriverVersion, DateTime? DriverDate, string Inf, string PnpId, int Code)
{
    public bool BasicDriver => Inf.Equals("display.inf", StringComparison.OrdinalIgnoreCase) || PnpId.StartsWith(@"ROOT\BASICDISPLAY", StringComparison.OrdinalIgnoreCase);
    public string Vendor => PnpId.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
        : PnpId.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase) || PnpId.Contains("VEN_1022", StringComparison.OrdinalIgnoreCase) ? "AMD"
        : PnpId.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase) ? "Intel" : "";
    public string DriverPage => Vendor switch
    {
        "NVIDIA" => "https://www.nvidia.com/Download/index.aspx",
        "AMD" => "https://www.amd.com/en/support/download/drivers.html",
        "Intel" => "https://www.intel.com/content/www/us/en/support/detect.html",
        _ => "ms-settings:windowsupdate"
    };
}

/// <summary>
/// Display troubleshooter: monitors, resolution, refresh rate, scaling, HDR, graphics driver, and the switches to fix them.
/// Resolution and refresh changes are applied for this session first and only saved once the user confirms they can see the picture.
/// </summary>
public static class DisplayService
{
    // ---------------- Monitors ----------------

    public static List<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        try { ReadPaths(list); } catch { }
        // Fallback (no display config): the attached GDI devices
        if (list.Count == 0)
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++, dd.cb = Marshal.SizeOf<DISPLAY_DEVICE>())
                if ((dd.StateFlags & 1) != 0) list.Add(new MonitorInfo { Device = dd.DeviceName, Name = "", Primary = (dd.StateFlags & 4) != 0 });
        }
        var sizes = MonitorWmi();
        foreach (var m in list)
        {
            ReadModes(m);
            m.Scale = ScaleOf(m.Device);
            var key = PathKey(m.DevicePath);
            if (key.Length > 0 && sizes.FirstOrDefault(s => s.key.StartsWith(key, StringComparison.OrdinalIgnoreCase)) is { key.Length: > 0 } s)
            {
                m.Inches = s.inches; m.Year = s.year;
                if (m.Name.Length == 0) m.Name = s.name;
            }
            if (m.Name.Length == 0 && m.Internal) m.Name = Tr("Dahili ekran");
        }
        return list.OrderByDescending(m => m.Primary).ThenBy(m => m.Device).ToList();
    }

    private static void ReadPaths(List<MonitorInfo> list)
    {
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var np, out var nm) != 0) return;
        var paths = new DISPLAYCONFIG_PATH_INFO[np];
        var modes = new DISPLAYCONFIG_MODE_INFO[nm];
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return;
        for (int i = 0; i < np; i++)
        {
            var p = paths[i];
            var src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME { header = Header(1, Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(), p.sourceInfo.adapterId, p.sourceInfo.id) };
            if (DisplayConfigGetDeviceInfo(ref src) != 0) continue;
            var tgt = new DISPLAYCONFIG_TARGET_DEVICE_NAME { header = Header(2, Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(), p.targetInfo.adapterId, p.targetInfo.id) };
            DisplayConfigGetDeviceInfo(ref tgt);
            var m = new MonitorInfo
            {
                Device = src.viewGdiDeviceName, Name = tgt.monitorFriendlyDeviceName ?? "", DevicePath = tgt.monitorDevicePath ?? "",
                Output = tgt.outputTechnology, AdapterLow = p.targetInfo.adapterId.Low, AdapterHigh = p.targetInfo.adapterId.High, TargetId = p.targetInfo.id,
                PathHz = p.targetInfo.refreshRate.Den > 0 ? (int)Math.Round((double)p.targetInfo.refreshRate.Num / p.targetInfo.refreshRate.Den) : 0
            };
            var color = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO { header = Header(9, Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(), p.targetInfo.adapterId, p.targetInfo.id) };
            if (DisplayConfigGetDeviceInfo(ref color) == 0)
            {
                m.HdrSupported = (color.value & 1) != 0 && (color.value & 8) == 0;
                m.HdrOn = (color.value & 2) != 0;
            }
            if (list.All(x => x.Device != m.Device)) list.Add(m);   // a duplicated picture is one source on two paths
        }
    }

    private static void ReadModes(MonitorInfo m)
    {
        var dm = NewDevMode();
        if (EnumDisplaySettings(m.Device, ENUM_CURRENT_SETTINGS, ref dm))
        {
            m.Current = new DisplayMode(dm.dmPelsWidth, dm.dmPelsHeight, m.PathHz > 1 ? m.PathHz : dm.dmDisplayFrequency);
            m.X = dm.dmPositionX; m.Y = dm.dmPositionY;
            m.Primary = dm.dmPositionX == 0 && dm.dmPositionY == 0;
        }
        var seen = new HashSet<(int, int, int)>();
        dm = NewDevMode();
        for (int i = 0; EnumDisplaySettings(m.Device, i, ref dm); i++)
        {
            if ((dm.dmDisplayFlags & DM_INTERLACED) != 0 || dm.dmBitsPerPel < 24 || dm.dmDisplayFrequency <= 1) continue;
            if (seen.Add((dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency)))
                m.Modes.Add(new DisplayMode(dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency));
        }
    }

    /// <summary>"\\?\DISPLAY#LEN40A9#4&amp;1a2b&amp;0&amp;UID256#{...}" → "DISPLAY\LEN40A9\4&amp;1a2b&amp;0&amp;UID256", the start of the WMI instance name.</summary>
    private static string PathKey(string path)
    {
        var parts = path.Replace(@"\\?\", "").Split('#');
        return parts.Length >= 3 ? $"{parts[0]}\\{parts[1]}\\{parts[2]}" : "";
    }

    private static List<(string key, double inches, int year, string name)> MonitorWmi()
    {
        var list = new List<(string, double, int, string)>();
        try
        {
            var names = new Dictionary<string, (int year, string name)>(StringComparer.OrdinalIgnoreCase);
            using (var q = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName, YearOfManufacture FROM WmiMonitorID"))
                foreach (ManagementObject o in q.Get())
                {
                    var n = o["UserFriendlyName"] is ushort[] u ? new string(u.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim() : "";
                    names[o["InstanceName"]?.ToString() ?? ""] = (Convert.ToInt32(o["YearOfManufacture"] ?? 0), n);
                    o.Dispose();
                }
            using (var q = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, MaxHorizontalImageSize, MaxVerticalImageSize FROM WmiMonitorBasicDisplayParams"))
                foreach (ManagementObject o in q.Get())
                {
                    var key = o["InstanceName"]?.ToString() ?? "";
                    double w = Convert.ToDouble(o["MaxHorizontalImageSize"] ?? 0), h = Convert.ToDouble(o["MaxVerticalImageSize"] ?? 0);
                    var inches = w > 0 && h > 0 ? Math.Sqrt(w * w + h * h) / 2.54 : 0;
                    names.TryGetValue(key, out var n);
                    list.Add((key, inches, n.year, n.name ?? ""));
                    o.Dispose();
                }
        }
        catch { }
        return list;
    }

    private static int ScaleOf(string device)
    {
        int scale = 0;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfo(h, ref mi) && mi.szDevice == device && GetDpiForMonitor(h, 0, out var dx, out _) == 0)
                    scale = (int)Math.Round(dx * 100 / 96.0);
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return scale;
    }

    // ---------------- Graphics card ----------------

    public static List<GpuInfo> Gpus()
    {
        var list = new List<GpuInfo>();
        try
        {
            using var q = new ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate, InfFilename, PNPDeviceID, ConfigManagerErrorCode FROM Win32_VideoController");
            foreach (ManagementObject o in q.Get())
            {
                DateTime? date = null;
                try { if (o["DriverDate"] is string ds && ds.Length >= 8) date = ManagementDateTimeConverter.ToDateTime(ds); } catch { }
                list.Add(new GpuInfo(o["Name"]?.ToString() ?? Tr("Ekran kartı"), o["DriverVersion"]?.ToString() ?? "", date,
                    o["InfFilename"]?.ToString() ?? "", o["PNPDeviceID"]?.ToString() ?? "", Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0)));
                o.Dispose();
            }
        }
        catch { }
        return list;
    }

    // ---------------- Changing the picture ----------------

    /// <summary>Set by the display page: tries a mode, asks “can you see the picture?” and keeps or reverts it. Returns the sentence to show.</summary>
    public static Func<MonitorInfo, DisplayMode, string>? ApplyWithConfirm;

    private static string Apply(MonitorInfo m, DisplayMode mode) => ApplyWithConfirm?.Invoke(m, mode) ?? Tr("Ekran sayfasını açıp yeniden dene.");

    /// <summary>Applies a mode for this session only (nothing saved). Returns null when it worked, else the reason.</summary>
    public static string? TryMode(string device, DisplayMode mode)
    {
        var dm = NewDevMode();
        if (!EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref dm)) return Tr("Ekran ayarları okunamadı.");
        dm.dmPelsWidth = mode.Width; dm.dmPelsHeight = mode.Height; dm.dmDisplayFrequency = mode.Hz;
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
        int r = ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
        if (r != 0) return Tr("Ekran bu ayarı kabul etmiyor.");
        r = ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
        return r == 0 ? null : r == 1 ? Tr("Ayarın uygulanması için yeniden başlatmak gerekiyor.") : Trf("Ayar uygulanamadı (kod {0}).", r);
    }

    /// <summary>Saves the mode that is on screen now (after the user confirmed they can see it).</summary>
    public static string Keep(MonitorInfo m, DisplayMode mode)
    {
        var dm = NewDevMode();
        EnumDisplaySettings(m.Device, ENUM_CURRENT_SETTINGS, ref dm);
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
        int r = ChangeDisplaySettingsEx(m.Device, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
        if (r != 0) return Trf("✗ Ayar kaydedilemedi (kod {0}).", r);
        ActionLog.Add(ActionKind.Other, Trf("{0}: ekran {1} yapıldı", m.Title, mode.Text));
        return Trf("✓ {0} artık {1}.", m.Title, mode.Text);
    }

    /// <summary>Goes back to the saved settings (undoes <see cref="TryMode"/>).</summary>
    public static void Revert(string device) => ChangeDisplaySettingsEx(device, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

    /// <summary>Turns HDR on or off for a monitor.</summary>
    public static string SetHdr(MonitorInfo m, bool on)
    {
        var s = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
        {
            header = Header(10, Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>(), new LUID { Low = m.AdapterLow, High = m.AdapterHigh }, m.TargetId),
            value = on ? 1u : 0u
        };
        int r = DisplayConfigSetDeviceInfo(ref s);
        if (r != 0) return Trf("✗ HDR değiştirilemedi (kod {0}).", r);
        ActionLog.Add(ActionKind.Other, on ? Trf("{0}: HDR açıldı", m.Title) : Trf("{0}: HDR kapatıldı", m.Title));
        return on ? Trf("✓ {0} için HDR açıldı.", m.Title) : Trf("✓ {0} için HDR kapatıldı.", m.Title);
    }

    /// <summary>Projection: 1 this screen only, 2 duplicate, 4 extend, 8 second screen only.</summary>
    public static int Topology()
    {
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_DATABASE_CURRENT, out var np, out var nm) != 0) return 0;
            var paths = new DISPLAYCONFIG_PATH_INFO[np];
            var modes = new DISPLAYCONFIG_MODE_INFO[nm];
            return QueryDisplayConfig(QDC_DATABASE_CURRENT, ref np, paths, ref nm, modes, out int t) == 0 ? t : 0;
        }
        catch { return 0; }
    }

    public static string? SetTopology(int topology)
    {
        int r = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_APPLY | (uint)topology);
        return r == 0 ? null : Tr("Windows bu görünümü uygulayamadı: ikinci ekran bağlı ve açık mı?");
    }

    /// <summary>Win+Ctrl+Shift+B: Windows restarts the graphics driver (the screen blinks once). Fixes a frozen or black picture.</summary>
    public static string ResetGraphics()
    {
        byte[] keys = { 0x5B, 0x11, 0x10, 0x42 };
        foreach (var k in keys) keybd_event(k, 0, 0, UIntPtr.Zero);
        foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, UIntPtr.Zero);
        return Tr("✓ Ekran kartı sürücüsü yeniden başlatıldı (ekran bir kez kararıp geri gelir).");
    }

    // ---------------- Sharpness of text ----------------

    public static bool ClearTypeOn()
    {
        int on = 0, type = 0;
        SystemParametersInfo(SPI_GETFONTSMOOTHING, 0, ref on, 0);
        SystemParametersInfo(SPI_GETFONTSMOOTHINGTYPE, 0, ref type, 0);
        return on != 0 && type == 2;
    }

    public static string EnableClearType()
    {
        int none = 0;
        SystemParametersInfo(SPI_SETFONTSMOOTHING, 1, ref none, 3);
        SystemParametersInfo(SPI_SETFONTSMOOTHINGTYPE, 0, (IntPtr)2, 3);
        ActionLog.Add(ActionKind.Other, Tr("ClearType açıldı"));
        return ClearTypeOn() ? Tr("✓ ClearType açıldı: yazılar daha net görünür.") : Tr("✗ ClearType açılamadı.");
    }

    /// <summary>Settings → Display → "Let Windows try to fix apps so they're not blurry".</summary>
    public static bool FixBlurryApps
    {
        get { try { return Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "EnablePerProcessSystemDPI", 0) is int v && v == 1; } catch { return false; } }
    }

    public static string EnableFixBlurryApps()
    {
        try
        {
            Registry.SetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "EnablePerProcessSystemDPI", 1, RegistryValueKind.DWord);
            ActionLog.Add(ActionKind.Other, Tr("Bulanık uygulamaları düzeltme açıldı"));
            return Tr("✓ Açıldı. Bulanık görünen bir uygulama varsa onu kapatıp yeniden aç.");
        }
        catch (Exception e) { return "✗ " + e.Message; }
    }

    // ---------------- Checks ----------------

    public static List<Diag> Check()
    {
        var list = new List<Diag>();
        var gpus = Gpus();
        var mons = Monitors();

        foreach (var g in gpus)
        {
            if (g.BasicDriver)
                list.Add(new Diag(Tr("Ekran kartı sürücüsü kurulu değil"), HopState.Bad,
                    Tr("Windows'un geçici “Temel Görüntü Bağdaştırıcısı” kullanılıyor: çözünürlük ve yenileme hızı takılı kalır, parlaklık ayarı çalışmayabilir, oyunlar ve videolar kasar. Ekran kartının sürücüsünü kur."),
                    new DiagFix(Tr("Sürücüyü indir"), () => { Diags.Open(g.DriverPage); return Tr("İndirme sayfası açıldı: ekran kartını seçip sürücüyü kur, sonra bilgisayarı yeniden başlat."); })));
            else if (g.Code != 0 && g.Code != 22)
                list.Add(new Diag(g.Name, HopState.Bad, Diags.CodeText(g.Code) + ". " + Tr("Sürücüyü üreticinin sitesinden yeniden kur."),
                    new DiagFix(Tr("Sürücüyü indir"), () => { Diags.Open(g.DriverPage); return Tr("İndirme sayfası açıldı."); })));
            else
            {
                var age = g.DriverDate is DateTime d ? (DateTime.Now - d).TotalDays : 0;
                list.Add(age > 730
                    ? new Diag(g.Name, HopState.Skipped, Trf("Sürücü {0:yyyy} yılından. Görüntü sorunu ya da oyunlarda hata varsa güncel sürücüyü kur.", g.DriverDate),
                        new DiagFix(Tr("Güncel sürücü"), () => { Diags.Open(g.DriverPage); return Tr("İndirme sayfası açıldı."); }))
                    : new Diag(g.Name, HopState.Ok, g.DriverDate is DateTime dd ? Trf("Sürücü kurulu ({0}, {1:dd.MM.yyyy}).", g.DriverVersion, dd) : Tr("Sürücü kurulu.")));
            }
        }

        foreach (var m in mons)
        {
            if (m.Current == null) continue;
            var t = m.Title;
            if (m.Native is { } n && n.Area > m.Current.Area)
            {
                var best = m.Modes.Where(x => x.Width == n.Width && x.Height == n.Height).OrderByDescending(x => x.Hz).First();
                list.Add(new Diag(Trf("{0}: çözünürlük", t), HopState.Warn,
                    Trf("Ekran kendi çözünürlüğünde çalışmıyor ({0} yerine {1} × {2}): yazılar ve görüntü bulanık görünür.", m.ResText, n.Width, n.Height),
                    new DiagFix(Trf("{0} × {1} yap", n.Width, n.Height), () => Apply(m, best))));
            }
            else list.Add(new Diag(Trf("{0}: çözünürlük", t), HopState.Ok, Trf("{0}, ekranın kendi çözünürlüğü.", m.ResText)));

            int maxHz = m.MaxHzHere;
            if (maxHz > m.Current.Hz + 1)
                list.Add(new Diag(Trf("{0}: yenileme hızı", t), HopState.Warn,
                    Trf("Ekran {0} Hz'e kadar destekliyor ama {1} Hz'de çalışıyor. Yüksek hızda fare, kaydırma ve oyunlar çok daha akıcı görünür.", maxHz, m.Current.Hz),
                    new DiagFix(Trf("{0} Hz yap", maxHz), () => Apply(m, new DisplayMode(m.Current.Width, m.Current.Height, maxHz)))));
            else
                list.Add(new Diag(Trf("{0}: yenileme hızı", t), HopState.Ok,
                    m.Current.Hz >= 100 ? Trf("{0} Hz, ekranın en yüksek hızı.", m.Current.Hz)
                    : Trf("{0} Hz, bu çözünürlükte ekranın en yüksek hızı. Monitörün kutusunda daha yüksek bir hız yazıyorsa aşağıdaki ipuçlarına bak.", m.Current.Hz)));

            if (m.Scale > 0)
                list.Add(new Diag(Trf("{0}: ölçek", t), HopState.Ok, Trf("Yazılar ve simgeler %{0} boyutunda. Çok küçük ya da büyük geliyorsa Ekran ayarlarından değiştir.", m.Scale),
                    new DiagFix(Tr("Ekran ayarları"), () => { Diags.Open("ms-settings:display"); return Tr("Ekran ayarları açıldı."); })));
        }

        list.Add(ClearTypeOn()
            ? new Diag("ClearType", HopState.Ok, Tr("Açık: yazılar ekrana göre yumuşatılıyor."))
            : new Diag("ClearType", HopState.Warn, Tr("Kapalı: yazılar tırtıklı ya da soluk görünebilir."), new DiagFix(Tr("Aç"), EnableClearType)));
        list.Add(FixBlurryApps
            ? new Diag(Tr("Bulanık uygulamalar"), HopState.Ok, Tr("Windows bulanık görünen eski uygulamaları düzeltmeyi deniyor."))
            : new Diag(Tr("Bulanık uygulamalar"), HopState.Skipped, Tr("Ölçek değişince bazı eski uygulamalar bulanık görünebilir; Windows bunu düzeltmeyi deneyebilir."),
                new DiagFix(Tr("Düzeltmeyi aç"), EnableFixBlurryApps)));
        return list;
    }

    // ---------------- Win32 ----------------

    private const uint QDC_ONLY_ACTIVE_PATHS = 2, QDC_DATABASE_CURRENT = 4, SDC_APPLY = 0x80;
    private const int ENUM_CURRENT_SETTINGS = -1, DM_INTERLACED = 2, CDS_UPDATEREGISTRY = 1, CDS_TEST = 2;
    private const int DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;
    private const uint SPI_GETFONTSMOOTHING = 0x004A, SPI_SETFONTSMOOTHING = 0x004B, SPI_GETFONTSMOOTHINGTYPE = 0x200A, SPI_SETFONTSMOOTHINGTYPE = 0x200B;

    [StructLayout(LayoutKind.Sequential)] private struct LUID { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_RATIONAL { public uint Num, Den; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id, modeInfoIdx, statusFlags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId; public uint id, modeInfoIdx; public int outputTechnology, rotation, scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate; public int scanLineOrdering, targetAvailable; public uint statusFlags;
    }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_PATH_INFO { public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo; public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo; public uint flags; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_MODE_INFO { public int infoType; public uint id; public LUID adapterId; public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_DEVICE_INFO_HEADER { public int type, size; public LUID adapterId; public uint id; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint flags; public int outputTechnology;
        public ushort edidManufactureId, edidProductCodeId; public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint value; public int colorEncoding, bitsPerColorChannel; }
    [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint value; }

    private static DISPLAYCONFIG_DEVICE_INFO_HEADER Header(int type, int size, LUID adapter, uint id) => new() { type = type, size = size, adapterId = adapter, id = id };

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPath, out uint numMode);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint numPath, [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint numMode, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr topology);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint numPath, [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint numMode, [Out] DISPLAYCONFIG_MODE_INFO[] modes, out int topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME info);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME info);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO info);
    [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE info);
    [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint numPath, IntPtr paths, uint numMode, IntPtr modes, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    private static DEVMODE NewDevMode() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>(), dmDeviceName = "", dmFormName = "" };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString; public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX { public int cbSize; public int l, t, r, b, wl, wt, wr, wb; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string device, IntPtr dm, IntPtr hwnd, int flags, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref DISPLAY_DEVICE dd, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX mi);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hMonitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint winIni);
}
