using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace PCAsistan.Core;

/// <summary>One thing that can make the PC slow, with its state now and an optional one-click fix.</summary>
public class SlowCheck
{
    public string Key { get; init; } = "";
    public string Icon { get; init; } = "";
    public string Title { get; init; } = "";
    public HopState State { get; set; } = HopState.Ok;
    public string Value { get; set; } = "";
    public string Detail { get; set; } = "";
    /// <summary>Button text and action ("kill:name", "open:page", "power", "explorer"); empty = no button.</summary>
    public string FixLabel { get; set; } = "";
    public string FixAction { get; set; } = "";
    /// <summary>Display name of the program a "kill:" fix closes.</summary>
    public string FixTarget { get; set; } = "";
    /// <summary>0–1 how much this slows the PC right now; used to pick the main cause.</summary>
    public double Weight { get; set; }
}

public record SlowResult(List<SlowCheck> Checks, PerfNow Avg, List<ProcUse> Procs);

/// <summary>"Why is my PC slow?": measures for a few seconds and checks the usual causes one by one.</summary>
public static class SlowDiagService
{
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus s);
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte AcLine, Flag, Percent, SaverOn; public int Life, Full; }

    public static SlowResult Run(int seconds = 5, CancellationToken ct = default)
    {
        var (procs, avg, _) = PerfService.Measure(seconds, ct);
        var list = new List<SlowCheck> { Cpu(avg, procs), Ram(avg, procs), Disk(avg, procs), Space(), Heat(avg), Power(), Startup(), Uptime(), DiskType() };
        return new SlowResult(list, avg, procs);
    }

    private static string Pct(double v) => Trf("%{0:0}", v);

    private static string Names(IEnumerable<ProcUse> top, Func<ProcUse, string> val) =>
        string.Join(", ", top.Select(p => $"{p.Title} ({val(p)})"));

    /// <summary>The heaviest program the user can close, if it is clearly the problem.</summary>
    private static ProcUse? Closable(IEnumerable<ProcUse> ordered) => ordered.FirstOrDefault(p => !PerfService.IsProtected(p.Name));

    private static SlowCheck Cpu(PerfNow a, List<ProcUse> procs)
    {
        var c = new SlowCheck { Key = "cpu", Icon = "\uE950", Title = Tr("İşlemci"), Value = Pct(a.Cpu) };
        var top = procs.OrderByDescending(p => p.Cpu).Where(p => p.Cpu >= 1).Take(3).ToList();
        c.State = a.Cpu >= 85 ? HopState.Bad : a.Cpu >= 60 ? HopState.Warn : HopState.Ok;
        c.Weight = Math.Clamp((a.Cpu - 50) / 50, 0, 1);
        if (top.Count == 0) { c.Detail = Tr("İşlemci boşta; yavaşlık buradan değil."); return c; }
        c.Detail = (c.State == HopState.Ok ? Tr("Yük normal. En çok kullananlar: ") : Tr("İşlemci zorlanıyor. En çok kullananlar: ")) + Names(top, p => Pct(p.Cpu));
        var bg = top.FirstOrDefault(p => PerfService.IsWindowsBackground(p.Name) && p.Cpu >= 15);
        if (bg != null) c.Detail += " " + Trf("{0} arka planda çalışıyor; birkaç dakika içinde kendiliğinden biter.", bg.Title);
        if (c.State != HopState.Ok && Closable(top) is { Cpu: >= 20 } k)
        {
            c.FixLabel = Trf("“{0}” kapat", k.Title);
            c.FixAction = "kill:" + k.Name;
            c.FixTarget = k.Title;
        }
        return c;
    }

    private static SlowCheck Ram(PerfNow a, List<ProcUse> procs)
    {
        var c = new SlowCheck { Key = "ram", Icon = "\uE964", Title = Tr("Bellek (RAM)"), Value = Pct(a.Ram) };
        double totalGb = a.RamTotal / 1024.0 / 1024 / 1024;
        c.State = a.Ram >= 90 ? HopState.Bad : a.Ram >= 80 ? HopState.Warn : HopState.Ok;
        c.Weight = Math.Clamp((a.Ram - 75) / 20, 0, 1);
        var top = procs.OrderByDescending(p => p.Memory).Take(3).ToList();
        c.Detail = Trf("{0} / {1} kullanılıyor.", Fmt.Bytes(a.RamTotal - a.RamAvail), Fmt.Bytes(a.RamTotal)) + " " +
                   (c.State == HopState.Ok ? Tr("Yeterli boş bellek var.") : Tr("Bellek dolunca Windows diske yazmaya başlar ve her şey yavaşlar.")) +
                   " " + Tr("En çok kullananlar: ") + Names(top, p => Fmt.Bytes(p.Memory));
        if (totalGb < 7.5) { c.Detail += " " + Trf("Bu bilgisayarda yalnızca {0:0} GB bellek var; bugünün programları için 16 GB rahat eder.", totalGb); if (c.State == HopState.Ok) c.State = HopState.Warn; }
        if (c.State != HopState.Ok && Closable(top) is { } k && k.Memory > a.RamTotal / 10)
        {
            c.FixLabel = Trf("“{0}” kapat", k.Title);
            c.FixAction = "kill:" + k.Name;
            c.FixTarget = k.Title;
        }
        return c;
    }

    private static SlowCheck Disk(PerfNow a, List<ProcUse> procs)
    {
        var c = new SlowCheck { Key = "disk", Icon = "\uEDA2", Title = Tr("Disk etkinliği"), Value = Pct(a.Disk) };
        c.State = a.Disk >= 90 ? HopState.Bad : a.Disk >= 60 ? HopState.Warn : HopState.Ok;
        c.Weight = Math.Clamp((a.Disk - 50) / 50, 0, 1);
        var top = procs.OrderByDescending(p => p.DiskBytesPerSec).Where(p => p.DiskBytesPerSec > 512 * 1024).Take(3).ToList();
        c.Detail = c.State == HopState.Ok ? Tr("Disk rahat.") : Tr("Disk sürekli meşgul; programlar açılırken bekler.");
        if (top.Count > 0) c.Detail += " " + Tr("En çok okuyup yazanlar: ") + Names(top, p => Fmt.Bytes((long)p.DiskBytesPerSec) + "/s");
        var bg = top.FirstOrDefault(p => PerfService.IsWindowsBackground(p.Name));
        if (bg != null && c.State != HopState.Ok) c.Detail += " " + Trf("{0} arka planda çalışıyor; bitince düzelir.", bg.Title);
        if (c.State != HopState.Ok && Closable(top) is { } k && k.DiskBytesPerSec > 5 * 1024 * 1024)
        {
            c.FixLabel = Trf("“{0}” kapat", k.Title);
            c.FixAction = "kill:" + k.Name;
            c.FixTarget = k.Title;
        }
        return c;
    }

    private static SlowCheck Space()
    {
        var c = new SlowCheck { Key = "space", Icon = "\uEDA2", Title = Tr("Boş alan") };
        try
        {
            var sys = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var d = new DriveInfo(sys);
            double freePct = d.AvailableFreeSpace * 100.0 / d.TotalSize;
            long gb = d.AvailableFreeSpace / 1024 / 1024 / 1024;
            c.Value = Fmt.Bytes(d.AvailableFreeSpace);
            c.State = freePct < 5 || gb < 5 ? HopState.Bad : freePct < 10 || gb < 15 ? HopState.Warn : HopState.Ok;
            c.Weight = c.State == HopState.Bad ? 0.8 : c.State == HopState.Warn ? 0.3 : 0;
            c.Detail = c.State == HopState.Ok
                ? Trf("{0} sürücüsünün %{1:0}'i boş.", sys.TrimEnd('\\'), freePct)
                : Trf("{0} sürücüsünde yalnızca %{1:0} boş yer kaldı. Windows'un güncellemeler ve geçici dosyalar için alana ihtiyacı var; dolu disk her şeyi yavaşlatır.", sys.TrimEnd('\\'), freePct);
            if (c.State != HopState.Ok) { c.FixLabel = Tr("Gereksiz dosyaları temizle"); c.FixAction = "open:clean"; }
        }
        catch { c.State = HopState.Skipped; }
        return c;
    }

    private static SlowCheck Heat(PerfNow a)
    {
        var c = new SlowCheck { Key = "heat", Icon = "\uE9CA", Title = Tr("Sıcaklık") };
        bool throttled = a.Cpu >= 40 && a.CpuPerf < 60;
        c.Value = a.Temp is double t ? $"{t:0} °C" : Tr("bilinmiyor");
        if (a.Temp is double temp)
        {
            c.State = temp >= 95 ? HopState.Bad : temp >= 85 ? HopState.Warn : HopState.Ok;
            c.Detail = c.State == HopState.Ok ? Tr("Sıcaklık normal.") : Tr("İşlemci çok ısınıyor; Windows ısıyı düşürmek için hızını keser. Fan çıkışlarını kontrol et, dizüstüyü düz ve sert bir yüzeye koy.");
        }
        else c.Detail = Tr("Bu bilgisayar sıcaklığı Windows'a bildirmiyor.");
        if (throttled)
        {
            if (c.State == HopState.Ok) c.State = HopState.Warn;
            c.Detail += " " + Trf("İşlemci şu an tam hızının yalnızca %{0:0}'inde çalışıyor (ısınma ya da güç tasarrufu).", a.CpuPerf);
        }
        c.Weight = c.State == HopState.Bad ? 0.9 : c.State == HopState.Warn ? 0.4 : 0;
        if (c.State != HopState.Ok) { c.FixLabel = Tr("Sıcaklıkları göster"); c.FixAction = "open:sensors"; }
        return c;
    }

    private static SlowCheck Power()
    {
        var c = new SlowCheck { Key = "power", Icon = "\uE945", Title = Tr("Güç modu") };
        var mode = PowerService.WindowsMode() ?? PowerMode.Balanced;
        bool ac = true, saver = false;
        if (GetSystemPowerStatus(out var s)) { ac = s.AcLine != 0; saver = s.SaverOn != 0; }
        c.Value = PowerService.ModeName(mode) + (ac ? "" : " · " + Tr("pilde"));
        if (saver)
        {
            c.State = HopState.Warn; c.Weight = 0.5;
            c.Detail = Tr("Pil tasarrufu açık: Windows işlemciyi ve arka plan işlerini kısıyor. Prize takınca kendiliğinden kapanır.");
        }
        else if (mode == PowerMode.Quiet)
        {
            c.State = HopState.Warn; c.Weight = 0.5;
            c.Detail = Tr("“En iyi güç verimliliği / Sessiz” modu açık: pil ve sessizlik için işlemci hızı sınırlanıyor.");
            c.FixLabel = Tr("Dengeli moda al"); c.FixAction = "power";
        }
        else c.Detail = mode == PowerMode.Performance ? Tr("En yüksek performans modu açık.") : Tr("Dengeli mod: günlük kullanım için doğru seçim.");
        return c;
    }

    private static SlowCheck Startup()
    {
        var c = new SlowCheck { Key = "startup", Icon = "\uE7E8", Title = Tr("Başlangıç programları") };
        try
        {
            var on = StartupService.Load().Count(e => e.Enabled);
            c.Value = Trf("{0} program", on);
            c.State = on > 15 ? HopState.Bad : on > 8 ? HopState.Warn : HopState.Ok;
            c.Weight = c.State == HopState.Bad ? 0.35 : c.State == HopState.Warn ? 0.15 : 0;
            c.Detail = c.State == HopState.Ok ? Tr("Açılışta başlayan program sayısı makul.")
                : Trf("Windows açılırken {0} program kendiliğinden başlıyor; hem açılışı uzatır hem arka planda bellek tutar.", on);
            if (c.State != HopState.Ok) { c.FixLabel = Tr("Başlangıç programlarını düzenle"); c.FixAction = "open:startup"; }
        }
        catch { c.State = HopState.Skipped; }
        return c;
    }

    private static SlowCheck Uptime()
    {
        var c = new SlowCheck { Key = "uptime", Icon = "\uE777", Title = Tr("Yeniden başlatma") };
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        bool pending = false;
        try { pending = SecurityService.RebootPending(); } catch { }
        c.Value = Fmt.Duration(up);
        c.State = pending || up.TotalDays >= 7 ? HopState.Warn : HopState.Ok;
        c.Weight = c.State == HopState.Warn ? 0.2 : 0;
        c.Detail = pending ? Tr("Bir Windows güncellemesi yeniden başlatma bekliyor; bitene kadar arka planda iş yapabilir.")
            : up.TotalDays >= 7 ? Trf("Bilgisayar {0:0} gündür yeniden başlatılmadı. “Kapat” hızlı başlatma yüzünden sayılmaz; “Yeniden başlat” belleği ve sürücüleri tazeler.", up.TotalDays)
            : Tr("Yakın zamanda yeniden başlatılmış.");
        return c;
    }

    private static SlowCheck DiskType()
    {
        var c = new SlowCheck { Key = "disktype", Icon = "\uEDA2", Title = Tr("Sistem diski") };
        try
        {
            var letter = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C").Substring(0, 1);
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            uint? number = null;
            using (var q = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '{letter}'")))
                foreach (ManagementObject o in q.Get()) number = Convert.ToUInt32(o["DiskNumber"]);
            if (number == null) { c.State = HopState.Skipped; return c; }
            using var d = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT MediaType, BusType, FriendlyName FROM MSFT_PhysicalDisk WHERE DeviceId = '{number}'"));
            foreach (ManagementObject o in d.Get())
            {
                int media = Convert.ToInt32(o["MediaType"] ?? 0), bus = Convert.ToInt32(o["BusType"] ?? 0);
                string name = o["FriendlyName"]?.ToString() ?? "";
                c.Value = media == 3 ? "HDD" : bus == 17 ? "NVMe SSD" : media == 4 ? "SSD" : Tr("bilinmiyor");
                if (media == 3)
                {
                    c.State = HopState.Warn; c.Weight = 0.3;
                    c.Detail = Trf("Windows klasik (dönen) bir diskte kurulu: {0}. SSD'ye geçmek bu bilgisayarı en çok hızlandıracak tek değişikliktir.", name);
                }
                else c.Detail = Trf("Windows hızlı bir diskte kurulu: {0}.", name);
            }
        }
        catch { c.State = HopState.Skipped; }
        if (c.Detail.Length == 0) c.State = HopState.Skipped;
        return c;
    }

    /// <summary>Closes every process of a program (asks nothing; the page confirms first).</summary>
    public static int Kill(string name)
    {
        int fail = 0, done = 0;
        foreach (var p in Process.GetProcessesByName(name))
            using (p)
                try { p.Kill(true); done++; } catch { fail++; }
        if (done > 0) ActionLog.Add(ActionKind.ProcessKill, Trf("“{0}” kapatıldı", name), Tr("Neden Yavaş? sayfasından"));
        return fail;
    }

    /// <summary>Restarts Windows Explorer (taskbar and folders); fixes a sluggish or stuck desktop.</summary>
    public static void RestartExplorer()
    {
        foreach (var p in Process.GetProcessesByName("explorer"))
            using (p) try { p.Kill(); } catch { }
        Thread.Sleep(1500);
        // Windows usually restarts it by itself; start it if not
        if (Process.GetProcessesByName("explorer").Length == 0)
            try { Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true }); } catch { }
        ActionLog.Add(ActionKind.Other, Tr("Windows Gezgini yeniden başlatıldı"), Tr("Neden Yavaş? sayfasından"));
    }
}
