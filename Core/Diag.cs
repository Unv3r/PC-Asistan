using System.Management;

namespace PCAsistan.Core;

/// <summary>A one-click fix offered next to a check. Run returns the sentence to show afterwards.</summary>
public record DiagFix(string Label, Func<string> Run, bool Admin = false, string? Confirm = null);

/// <summary>One line of a troubleshooter: what was checked, how it is, and the fix if there is one.</summary>
public record Diag(string Title, HopState State, string Detail, DiagFix? Fix = null);

/// <summary>A Plug and Play device as Windows sees it.</summary>
public record PnpDevice(string Name, string Class, int Code, string Id, bool Present, string Status)
{
    public bool Disabled => Code == 22;
    public bool Problem => Code != 0 && Code != 22 && Code != 45;
    public string CodeText => Diags.CodeText(Code);
    public string ClassText => Class switch
    {
        "DiskDrive" => Tr("Disk"), "Keyboard" => Tr("Klavye"), "Mouse" => Tr("Fare"), "HIDClass" => Tr("Giriş aygıtı"), "Image" or "Camera" => Tr("Kamera"),
        "MEDIA" or "AudioEndpoint" => Tr("Ses"), "Net" => Tr("Ağ"), "WPD" => Tr("Telefon / taşınabilir"), "Printer" or "PrintQueue" => Tr("Yazıcı"),
        "Bluetooth" => "Bluetooth", "USB" => "USB", "Biometric" => Tr("Parmak izi / yüz"), "SmartCardReader" => Tr("Kart okuyucu"), "Ports" => Tr("Seri bağlantı"),
        "" => "–", _ => Class
    };
    /// <summary>How many identical devices this row stands for (the list groups them).</summary>
    public int Count { get; init; } = 1;
    public string NameText => Count > 1 ? $"{Name} (×{Count})" : Name;
}

/// <summary>Helpers shared by the troubleshooters (sound, printers, Bluetooth and USB).</summary>
public static class Diags
{
    public static List<PnpDevice> Devices(string where)
    {
        var list = new List<PnpDevice>();
        try
        {
            using var q = new ManagementObjectSearcher($"SELECT Name, PNPClass, ConfigManagerErrorCode, PNPDeviceID, Present, Status FROM Win32_PnPEntity WHERE {where}");
            foreach (ManagementObject o in q.Get())
            {
                bool present = true;
                try { if (o["Present"] is bool p) present = p; } catch { }
                list.Add(new PnpDevice(o["Name"]?.ToString() ?? Tr("Bilinmeyen aygıt"), o["PNPClass"]?.ToString() ?? "",
                    Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0), o["PNPDeviceID"]?.ToString() ?? "", present, o["Status"]?.ToString() ?? ""));
                o.Dispose();
            }
        }
        catch { }
        return list;
    }

    /// <summary>What a Device Manager error code means, in plain words.</summary>
    public static string CodeText(int code) => code switch
    {
        0 => Tr("Çalışıyor"),
        1 or 18 => Tr("Sürücü yeniden kurulmalı"),
        3 => Tr("Sürücü bozuk ya da bellek yetersiz"),
        10 => Tr("Başlatılamıyor (kod 10)"),
        12 => Tr("Kaynak çakışması (kod 12)"),
        14 => Tr("Yeniden başlatma gerekiyor"),
        19 => Tr("Kayıt defteri ayarları bozuk (kod 19)"),
        21 => Tr("Kaldırılıyor"),
        22 => Tr("Devre dışı bırakılmış"),
        24 => Tr("Bulunamıyor ya da sürücüsü yok (kod 24)"),
        28 => Tr("Sürücüsü kurulu değil (kod 28)"),
        31 => Tr("Sürücü yüklenemedi (kod 31)"),
        37 or 39 => Tr("Sürücü bozuk ya da eksik"),
        43 => Tr("Aygıt sorun bildirdi ve durduruldu (kod 43)"),
        45 => Tr("Şu an takılı değil"),
        48 => Tr("Sürücü engellendi (kod 48)"),
        52 => Tr("Sürücü imzası doğrulanamadı (kod 52)"),
        _ => Trf("Sorun var (kod {0})", code)
    };

    /// <summary>Restarts a device (disable + enable). Admin. Returns the sentence to show.</summary>
    public static string RestartDevice(PnpDevice d)
    {
        var r = Shell.Run("pnputil.exe", $"/restart-device \"{d.Id}\"", null, 60_000);
        ActionLog.Add(ActionKind.Other, Trf("“{0}” yeniden başlatıldı", d.Name));
        return r.ExitCode == 0 ? Trf("✓ “{0}” yeniden başlatıldı.", d.Name) : Trf("✗ Yeniden başlatılamadı: {0}", r.Output.Trim());
    }

    public static string EnableDevice(PnpDevice d)
    {
        var r = Shell.Run("pnputil.exe", $"/enable-device \"{d.Id}\"", null, 60_000);
        ActionLog.Add(ActionKind.Other, Trf("“{0}” etkinleştirildi", d.Name));
        return r.ExitCode == 0 ? Trf("✓ “{0}” etkinleştirildi.", d.Name) : Trf("✗ Etkinleştirilemedi: {0}", r.Output.Trim());
    }

    /// <summary>Removes a device so Windows installs it again on the next hardware scan. Admin.</summary>
    public static string ReinstallDevice(PnpDevice d)
    {
        var r = Shell.Run("pnputil.exe", $"/remove-device \"{d.Id}\"", null, 60_000);
        if (r.ExitCode != 0) return Trf("✗ Kaldırılamadı: {0}", r.Output.Trim());
        Shell.Run("pnputil.exe", "/scan-devices", null, 60_000);
        ActionLog.Add(ActionKind.Other, Trf("“{0}” sürücüsü yeniden yüklendi", d.Name));
        return Trf("✓ “{0}” kaldırıldı ve yeniden arandı; Windows sürücüsünü yeniden yükler.", d.Name);
    }

    public static string ScanDevices()
    {
        var r = Shell.Run("pnputil.exe", "/scan-devices", null, 60_000);
        return r.ExitCode == 0 ? Tr("✓ Donanım değişiklikleri tarandı.") : Trf("✗ Taranamadı: {0}", r.Output.Trim());
    }

    /// <summary>Checks that a Windows service runs; offers to (re)start it.</summary>
    public static Diag Service(string name, string title, string why)
    {
        var st = ServicesService.CurrentState(name);
        if (st.Equals("Running", StringComparison.OrdinalIgnoreCase))
            return new Diag(title, HopState.Ok, Tr("Çalışıyor."), new DiagFix(Tr("Yeniden başlat"), () => RestartService(name, title), Admin: true));
        if (st.Length == 0) return new Diag(title, HopState.Skipped, Tr("Durumu okunamadı."));
        return new Diag(title, HopState.Bad, Trf("Çalışmıyor ({0}). {1}", st, why), new DiagFix(Tr("Başlat"), () => RestartService(name, title), Admin: true));
    }

    public static string RestartService(string name, string title)
    {
        Shell.Run("net.exe", $"stop \"{name}\" /y", null, 60_000);
        var r = Shell.Run("net.exe", $"start \"{name}\"", null, 60_000);
        ActionLog.Add(ActionKind.ServiceState, Trf("“{0}” hizmeti yeniden başlatıldı", title), name);
        return ServicesService.CurrentState(name).Equals("Running", StringComparison.OrdinalIgnoreCase)
            ? Trf("✓ {0} çalışıyor.", title) : Trf("✗ {0} başlatılamadı: {1}", title, r.Output.Trim());
    }

    public static void Open(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }

    public static void Open2(string exe, string args)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = true }); } catch { }
    }
}
