using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PCAsistan.Core;

public enum PowerMode { Quiet = 1, Balanced = 2, Performance = 3 }

/// <summary>
/// Güç modları (Windows güç modu + Lenovo Legion/IdeaPad akıllı fan modu) ve Lenovo pil koruma modu.
/// </summary>
public static class PowerService
{
    // ---- Windows güç modu (Ayarlar > Sistem > Güç'teki "Güç modu") ----
    [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid g);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(Guid g);

    private static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid BestPerf = new("ded574b5-45a0-4f42-8737-46345c09c238");

    public static string ModeName(PowerMode m) => m switch
    {
        PowerMode.Quiet => Tr("Sessiz"),
        PowerMode.Performance => Tr("Performans"),
        _ => Tr("Dengeli")
    };

    public static PowerMode? WindowsMode()
    {
        try
        {
            if (PowerGetEffectiveOverlayScheme(out var g) != 0) return null;
            return g == Efficiency ? PowerMode.Quiet : g == BestPerf ? PowerMode.Performance : PowerMode.Balanced;
        }
        catch { return null; }
    }

    /// <summary>Hem Windows güç modunu hem (varsa ve yönetici ise) Lenovo fan modunu ayarlar.</summary>
    public static string? SetMode(PowerMode m)
    {
        string? err = null;
        try
        {
            var g = m switch { PowerMode.Quiet => Efficiency, PowerMode.Performance => BestPerf, _ => Guid.Empty };
            var r = PowerSetActiveOverlayScheme(g);
            if (r != 0) err = Trf("Windows güç modu değiştirilemedi (kod {0}).", r);
        }
        catch (Exception ex) { err = ex.Message; }
        if (LenovoAvailable) LenovoSetFanMode(m);
        Changed?.Invoke();
        return err;
    }

    public static event Action? Changed;

    public static PowerMode CurrentMode() => LenovoFanMode() ?? WindowsMode() ?? PowerMode.Balanced;

    // ---- Lenovo GameZone WMI (Legion serisi). Yönetici izni gerekir. ----
    private static bool? _lenovo;
    public static bool LenovoAvailable
    {
        get
        {
            if (_lenovo != null) return _lenovo.Value;
            if (!Sys.IsAdmin) return false;
            try { _lenovo = GameZone("IsSupportSmartFan") is int v && v > 0; }
            catch { _lenovo = false; }
            return _lenovo.Value;
        }
    }

    /// <summary>Lenovo GameZone sınıfı bilgisayarda var mı (yönetici olmadan da bakılabilir)?</summary>
    public static bool LenovoPresent()
    {
        try
        {
            using var c = new ManagementClass(@"root\WMI", "LENOVO_GAMEZONE_DATA", null);
            c.Get();
            return true;
        }
        catch { return false; }
    }

    private static int? GameZone(string method, int? arg = null)
    {
        using var mc = new ManagementClass(@"root\WMI", "LENOVO_GAMEZONE_DATA", null);
        foreach (ManagementObject o in mc.GetInstances())
        {
            ManagementBaseObject? inp = null;
            if (arg != null)
            {
                inp = o.GetMethodParameters(method);
                inp["Data"] = arg.Value;
            }
            var r = o.InvokeMethod(method, inp, null);
            return r?["Data"] is object d ? Convert.ToInt32(d) : 0;
        }
        return null;
    }

    public static PowerMode? LenovoFanMode()
    {
        if (!LenovoAvailable) return null;
        try { return GameZone("GetSmartFanMode") is int v && v is >= 1 and <= 3 ? (PowerMode)v : null; }
        catch { return null; }
    }

    private static void LenovoSetFanMode(PowerMode m)
    {
        try { GameZone("SetSmartFanMode", (int)m); } catch { }
    }

    /// <summary>Lenovo'nun kendi sensörleri: işlemci ve ekran kartı sıcaklığı, fan devirleri.</summary>
    public static (int? cpu, int? gpu, int? fan1, int? fan2) LenovoSensors()
    {
        if (!LenovoAvailable) return (null, null, null, null);
        int? T(string m) { try { var v = GameZone(m); return v is > 0 and < 150000 ? v : null; } catch { return null; } }
        return (T("GetCPUTemp"), T("GetGPUTemp"), T("GetFan1Speed"), T("GetFan2Speed"));
    }

    // ---- Lenovo pil koruma modu (Lenovo Energy Management sürücüsü) ----
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string n, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, ref uint inBuf, int inSize, out uint outBuf, int outSize, out int ret, IntPtr ov);

    private const uint IoctlChargeMode = 0x831020F8;

    public enum ChargeMode { Unavailable, Normal, Conservation, Rapid }

    private static SafeFileHandle OpenEnergy() => CreateFile(@"\\.\EnergyDrv", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);

    public static ChargeMode GetChargeMode()
    {
        try
        {
            using var h = OpenEnergy();
            if (h.IsInvalid) return ChargeMode.Unavailable;
            uint inb = 0xFF;
            if (!DeviceIoControl(h, IoctlChargeMode, ref inb, 4, out var outb, 4, out _, IntPtr.Zero)) return ChargeMode.Unavailable;
            uint s = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(outb);
            bool Bit(int n) => ((s >> n) & 1) != 0;
            if (Bit(17)) return Bit(26) ? ChargeMode.Rapid : ChargeMode.Normal;
            if (Bit(29)) return ChargeMode.Conservation;
            if (Bit(31)) return ChargeMode.Rapid;
            return ChargeMode.Normal;
        }
        catch { return ChargeMode.Unavailable; }
    }

    /// <summary>Koruma modunu açar/kapatır. Hata varsa açıklama döndürür.</summary>
    public static string? SetConservation(bool on)
    {
        var cur = GetChargeMode();
        if (cur == ChargeMode.Unavailable) return Tr("Lenovo Energy Management sürücüsü bulunamadı.");
        try
        {
            using var h = OpenEnergy();
            // Hızlı şarj açıkken önce onu kapat (aynı anda ikisi açık olamaz)
            var seq = on ? (cur == ChargeMode.Rapid ? new uint[] { 0x8, 0x3 } : new uint[] { 0x3 })
                         : (cur == ChargeMode.Conservation ? new uint[] { 0x5 } : Array.Empty<uint>());
            foreach (var v in seq)
            {
                uint inb = v;
                if (!DeviceIoControl(h, IoctlChargeMode, ref inb, 4, out _, 4, out _, IntPtr.Zero))
                    return Trf("Sürücü isteği reddetti (kod {0}).", Marshal.GetLastWin32Error());
            }
            ActionLog.Add(ActionKind.Other, Tr("Lenovo pil koruma modu ") + (on ? Tr("açıldı") : Tr("kapatıldı")));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ---- Yolculuk şarjı ----
    public static bool TravelChargeActive => AppSettings.Current.TravelChargeSince != null;

    /// <summary>Koruma modunu bir seferlik kapatır; fişten çekilince (ya da 24 saat sonra) yeniden açılır.</summary>
    public static string? StartTravelCharge()
    {
        if (GetChargeMode() != ChargeMode.Conservation) return Tr("Pil koruma modu zaten kapalı; pil %100'e kadar şarj oluyor.");
        var err = SetConservation(false);
        if (err != null) return err;
        var s = AppSettings.Current;
        s.TravelChargeSince = DateTime.Now;
        s.TravelChargeSawAc = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        s.Save();
        return null;
    }

    public static string? EndTravelCharge()
    {
        var s = AppSettings.Current;
        s.TravelChargeSince = null; s.TravelChargeSawAc = false; s.Save();
        return GetChargeMode() == ChargeMode.Conservation ? null : SetConservation(true);
    }

    /// <summary>Tepsiden dakikada bir çağrılır. Koruma modu yeniden açıldıysa true döner.</summary>
    public static bool CheckTravelCharge()
    {
        var s = AppSettings.Current;
        if (s.TravelChargeSince is not DateTime since) return false;
        bool ac = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        if (ac && !s.TravelChargeSawAc) { s.TravelChargeSawAc = true; s.Save(); }
        bool unplugged = !ac && s.TravelChargeSawAc;
        if (unplugged || (DateTime.Now - since).TotalHours >= 24)
        {
            EndTravelCharge();
            return true;
        }
        return false;
    }
}
