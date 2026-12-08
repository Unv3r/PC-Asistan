using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PCAsistan.Core;

public class BtDevice
{
    public ulong Address { get; init; }
    public string Name { get; init; } = "";
    public bool Connected { get; init; }
    public bool Remembered { get; init; }
    public DateTime? LastUsed { get; init; }
    public string StateText => Connected ? Tr("Bağlı") : Remembered ? Tr("Eşleşmiş, bağlı değil") : Tr("Görüldü");
    public string LastText => Connected ? Tr("Şimdi") : LastUsed is DateTime t ? Fmt.Ago(t) : "–";
}

/// <summary>Bluetooth (headphones that won't pair or keep dropping) and USB (device not recognized, keeps disconnecting).</summary>
public static class BtUsbService
{
    [StructLayout(LayoutKind.Sequential)] private struct FindRadioParams { public int dwSize; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Ms; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DeviceInfo
    {
        public int dwSize;
        public ulong Address;
        public uint ClassOfDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool Connected;
        [MarshalAs(UnmanagedType.Bool)] public bool Remembered;
        [MarshalAs(UnmanagedType.Bool)] public bool Authenticated;
        public SystemTime LastSeen;
        public SystemTime LastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SearchParams
    {
        public int dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool IssueInquiry;
        public byte TimeoutMultiplier;
        public IntPtr Radio;
    }

    [DllImport("bthprops.cpl", SetLastError = true)] private static extern IntPtr BluetoothFindFirstRadio(ref FindRadioParams p, out IntPtr radio);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport("bthprops.cpl", SetLastError = true)] private static extern IntPtr BluetoothFindFirstDevice(ref SearchParams p, ref DeviceInfo info);
    [DllImport("bthprops.cpl", SetLastError = true)] private static extern bool BluetoothFindNextDevice(IntPtr find, ref DeviceInfo info);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindDeviceClose(IntPtr find);
    [DllImport("bthprops.cpl")] private static extern int BluetoothRemoveDevice(ref ulong address);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    /// <summary>True when a Bluetooth radio is on (Windows doesn't list a radio that is switched off).</summary>
    public static bool RadioOn()
    {
        try
        {
            var p = new FindRadioParams { dwSize = Marshal.SizeOf<FindRadioParams>() };
            var f = BluetoothFindFirstRadio(ref p, out var radio);
            if (f == IntPtr.Zero) return false;
            CloseHandle(radio);
            BluetoothFindRadioClose(f);
            return true;
        }
        catch { return false; }
    }

    private static DateTime? Time(SystemTime t)
    {
        if (t.Year < 2000) return null;
        try { return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, DateTimeKind.Utc).ToLocalTime(); } catch { return null; }
    }

    /// <summary>Paired and connected Bluetooth devices.</summary>
    public static List<BtDevice> Paired()
    {
        var list = new List<BtDevice>();
        try
        {
            var sp = new SearchParams { dwSize = Marshal.SizeOf<SearchParams>(), ReturnAuthenticated = true, ReturnRemembered = true, ReturnConnected = true };
            var info = new DeviceInfo { dwSize = Marshal.SizeOf<DeviceInfo>() };
            var f = BluetoothFindFirstDevice(ref sp, ref info);
            if (f == IntPtr.Zero) return list;
            do
            {
                list.Add(new BtDevice { Address = info.Address, Name = string.IsNullOrWhiteSpace(info.Name) ? info.Address.ToString("X12") : info.Name, Connected = info.Connected, Remembered = info.Remembered, LastUsed = Time(info.LastUsed) });
                info = new DeviceInfo { dwSize = Marshal.SizeOf<DeviceInfo>() };
            } while (BluetoothFindNextDevice(f, ref info));
            BluetoothFindDeviceClose(f);
        }
        catch { }
        return list.GroupBy(d => d.Address).Select(g => g.First()).OrderByDescending(d => d.Connected).ThenByDescending(d => d.LastUsed).ToList();
    }

    /// <summary>Forgets a paired device so it can be paired fresh (the usual fix for "connected but no sound" or "won't connect").</summary>
    public static string Unpair(BtDevice d)
    {
        var a = d.Address;
        int r = BluetoothRemoveDevice(ref a);
        if (r != 0) return Trf("✗ Kaldırılamadı (hata {0}).", r);
        ActionLog.Add(ActionKind.Other, Trf("Bluetooth eşleşmesi kaldırıldı: {0}", d.Name));
        return Trf("✓ “{0}” unutuldu. Şimdi cihazı eşleştirme moduna al (genelde güç ya da Bluetooth tuşuna 5–7 saniye bas) ve “Cihaz ekle”ye bas.", d.Name);
    }

    public static List<PnpDevice> Adapters() =>
        Diags.Devices("PNPClass='Bluetooth'").Where(d => d.Present && !d.Id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) && !d.Id.StartsWith("SWD", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>USB and input devices Windows sees now (hubs and controllers left out).</summary>
    public static List<PnpDevice> UsbDevices()
    {
        var all = Diags.Devices("PNPDeviceID LIKE 'USB%' OR PNPDeviceID LIKE 'HID%' OR PNPClass='USB'");
        string[] skip = { "hub", "root", "composite", "host controller", "kök", "bileşik", "denetleyici", "uyumlu", "compliant", "input device", "giriş aygıtı" };
        return all.Where(d => d.Present && (d.Problem || d.Disabled || !skip.Any(s => d.Name.Contains(s, StringComparison.OrdinalIgnoreCase))))
            .GroupBy(d => d.Id).Select(g => g.First())
            .GroupBy(d => (d.Name, d.Class, d.Code)).Select(g => g.First() with { Count = g.Count() })
            .OrderByDescending(d => d.Problem).ThenBy(d => d.Name).ToList();
    }

    // ---------------- power saving that drops devices ----------------
    /// <summary>"Allow the computer to turn off this device to save power" for these devices (instance name → on).</summary>
    private static List<(ManagementObject o, string id)> PowerOff(IEnumerable<string> deviceIds)
    {
        var ids = deviceIds.Select(i => i.ToUpperInvariant()).ToList();
        var res = new List<(ManagementObject, string)>();
        try
        {
            using var q = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM MSPower_DeviceEnable");
            foreach (ManagementObject o in q.Get())
            {
                var inst = (o["InstanceName"]?.ToString() ?? "").ToUpperInvariant();
                var hit = ids.FirstOrDefault(i => inst.StartsWith(i + "_") || inst == i);
                if (hit != null && o["Enable"] is true) res.Add((o, hit));
                else o.Dispose();
            }
        }
        catch { }
        return res;
    }

    private static List<string> PowerDeviceIds() =>
        Adapters().Select(a => a.Id).Concat(Diags.Devices("PNPClass='USB'").Where(d => d.Present && d.Name.Contains("hub", StringComparison.OrdinalIgnoreCase)).Select(d => d.Id)).ToList();

    public static int PowerSavingCount()
    {
        var l = PowerOff(PowerDeviceIds());
        foreach (var (o, _) in l) o.Dispose();
        return l.Count;
    }

    private const string UsbSub = "2a737441-1930-4402-8d77-b2bebba308a3", UsbSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

    /// <summary>USB selective suspend in the active power plan (default on).</summary>
    public static bool SelectiveSuspendOn
    {
        get
        {
            try
            {
                using var ps = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
                var active = ps?.GetValue("ActivePowerScheme") as string;
                if (active == null) return true;
                using var k = ps!.OpenSubKey($@"{active}\{UsbSub}\{UsbSuspend}");
                if (k == null) return true;
                return !(k.GetValue("ACSettingIndex") is int ac && ac == 0 && k.GetValue("DCSettingIndex") is int dc && dc == 0);
            }
            catch { return true; }
        }
    }

    /// <summary>Stops Windows from switching off Bluetooth and USB devices to save power (the usual cause of drop-outs). Admin.</summary>
    public static string StopPowerSaving()
    {
        int n = 0;
        foreach (var (o, _) in PowerOff(PowerDeviceIds()))
            using (o) { try { o["Enable"] = false; o.Put(); n++; } catch { } }
        Shell.Run("powercfg.exe", $"/setacvalueindex SCHEME_CURRENT {UsbSub} {UsbSuspend} 0", null, 15_000);
        Shell.Run("powercfg.exe", $"/setdcvalueindex SCHEME_CURRENT {UsbSub} {UsbSuspend} 0", null, 15_000);
        Shell.Run("powercfg.exe", "/setactive SCHEME_CURRENT", null, 15_000);
        ActionLog.Add(ActionKind.Tweak, Tr("USB ve Bluetooth güç tasarrufu kapatıldı"), Trf("{0} aygıt", n));
        return Trf("✓ Windows artık güç tasarrufu için USB ve Bluetooth aygıtlarını kapatmayacak ({0} aygıt). Pil biraz daha hızlı bitebilir.", n);
    }

    // ---------------- checks ----------------
    public static List<Diag> CheckBluetooth()
    {
        var list = new List<Diag>();
        var adapters = Adapters();
        if (adapters.Count == 0)
        {
            list.Add(new Diag(Tr("Bluetooth adaptörü"), HopState.Bad, Tr("Bilgisayarda Bluetooth bulunamadı. Masaüstü bilgisayarlarda çoğu zaman Bluetooth yoktur; bir USB Bluetooth adaptörü gerekir. Dizüstünde uçak modu ya da BIOS'ta kapatılmış olabilir."),
                new DiagFix(Tr("Donanımı tara"), Diags.ScanDevices, Admin: true)));
            return list;
        }
        foreach (var a in adapters)
        {
            if (a.Disabled) list.Add(new Diag(a.Name, HopState.Bad, Tr("Bluetooth adaptörü devre dışı bırakılmış."), new DiagFix(Tr("Etkinleştir"), () => Diags.EnableDevice(a), Admin: true)));
            else if (a.Problem) list.Add(new Diag(a.Name, HopState.Bad, a.CodeText, new DiagFix(Tr("Sürücüyü yeniden yükle"), () => Diags.ReinstallDevice(a), Admin: true)));
            else list.Add(new Diag(a.Name, HopState.Ok, Tr("Çalışıyor. Bağlantı sorunlarında adaptörü yeniden başlatmak çoğu zaman yeter."), new DiagFix(Tr("Yeniden başlat"), () => Diags.RestartDevice(a), Admin: true)));
        }
        list.Add(Diags.Service("bthserv", Tr("Bluetooth hizmeti"), Tr("Cihazlar bağlanamaz, yeni cihaz eklenemez.")));
        if (adapters.Any(a => !a.Problem && !a.Disabled) && !RadioOn())
            list.Add(new Diag(Tr("Bluetooth kapalı"), HopState.Bad, Tr("Bluetooth Windows'ta kapalı (ya da uçak modu açık)."), new DiagFix(Tr("Ayarları aç"), () => { Diags.Open("ms-settings:bluetooth"); return Tr("Bluetooth ayarları açıldı: Bluetooth'u aç."); })));
        var paired = Paired();
        var bad = Diags.Devices("PNPDeviceID LIKE 'BTHENUM%' OR PNPDeviceID LIKE 'BTHLE%'").Where(d => d.Present && d.Problem).ToList();
        foreach (var d in bad.Take(5))
            list.Add(new Diag(d.Name, HopState.Bad, d.CodeText + ". " + Tr("Bu cihazın eşleşmesini aşağıdan kaldırıp yeniden eşleştir."), new DiagFix(Tr("Yeniden başlat"), () => Diags.RestartDevice(d), Admin: true)));
        if (paired.Count > 0)
            list.Add(new Diag(Tr("Eşleşmiş cihazlar"), HopState.Ok, Trf("{0} cihaz; bağlı: {1}", paired.Count, paired.Any(p => p.Connected) ? string.Join(", ", paired.Where(p => p.Connected).Select(p => p.Name)) : Tr("yok"))));
        int ps = PowerSavingCount();
        if (ps > 0 || SelectiveSuspendOn)
            list.Add(new Diag(Tr("Güç tasarrufu bağlantıyı koparabilir"), HopState.Skipped, Tr("Windows pil tasarrufu için Bluetooth ve USB aygıtlarını kapatabiliyor. Kulaklık ya da fare ara ara kopuyorsa sebep çoğu zaman budur."),
                new DiagFix(Tr("Kapatmasın"), StopPowerSaving, Admin: true)));
        return list;
    }

    public static List<Diag> CheckUsb()
    {
        var list = new List<Diag>();
        var devs = Diags.Devices("PNPDeviceID LIKE 'USB%' OR PNPDeviceID LIKE 'HID%' OR PNPClass='USB'").Where(d => d.Present).ToList();
        var problems = devs.Where(d => d.Problem).GroupBy(d => d.Id).Select(g => g.First()).ToList();
        foreach (var d in problems.Take(8))
        {
            var hint = d.Code == 43 ? Tr(" Aygıt Windows'a kendini tanıtamadı: başka bir USB girişine (tercihen arkadaki) tak, kabloyu değiştir, USB çoğaltıcı kullanıyorsan doğrudan tak.")
                : d.Code == 28 ? Tr(" Sürücü bulunamadı: Windows Update'te isteğe bağlı güncellemelere ya da üreticinin sitesine bak.") : "";
            list.Add(new Diag(d.Name, HopState.Bad, d.CodeText + "." + hint, new DiagFix(Tr("Sürücüyü yeniden yükle"), () => Diags.ReinstallDevice(d), Admin: true,
                Confirm: Trf("“{0}” kaldırılıp yeniden yüklensin mi?", d.Name))));
        }
        foreach (var d in devs.Where(d => d.Disabled).Take(5))
            list.Add(new Diag(d.Name, HopState.Warn, Tr("Devre dışı bırakılmış."), new DiagFix(Tr("Etkinleştir"), () => Diags.EnableDevice(d), Admin: true)));
        if (problems.Count == 0)
            list.Add(new Diag(Tr("USB aygıtları"), HopState.Ok, Trf("Sorunlu aygıt yok ({0} aygıt görülüyor). Taktığın bir şey hiç görünmüyorsa “Donanımı tara”ya bas, sonra başka bir girişe tak.", UsbDevices().Count),
                new DiagFix(Tr("Donanımı tara"), Diags.ScanDevices, Admin: true)));
        if (SelectiveSuspendOn)
            list.Add(new Diag(Tr("USB seçici askıya alma"), HopState.Skipped, Tr("Güç planı boştaki USB aygıtlarını uyutuyor. Fare, klavye ya da harici disk kendiliğinden kopuyorsa kapat."),
                new DiagFix(Tr("Uyutmasın"), StopPowerSaving, Admin: true)));
        return list;
    }
}
