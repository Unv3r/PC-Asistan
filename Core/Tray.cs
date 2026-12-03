using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace PCAsistan.Core;

/// <summary>Sistem tepsisi simgesi: canlı durum ipucu, disk doluluk uyarısı, hızlı menü.</summary>
public sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<string, DateTime> _warned = new();
    private DateTime _lastDiskCheck = DateTime.MinValue;
    private readonly Action _show;
    private readonly Action _quickClean;
    private readonly Action _exit;
    public static Action? OverlayToggle;
    public static Func<bool>? OverlayVisible;

    public Tray(Action show, Action quickClean, Action exit)
    {
        _show = show; _quickClean = quickClean; _exit = exit;
        _icon = new Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "PC Asistan",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };
        _icon.ContextMenuStrip.Items.Add("PC Asistan'ı aç", null, (_, _) => _show());
        _icon.ContextMenuStrip.Items.Add("Hızlı temizlik (güvenli öğeler)", null, (_, _) => _quickClean());

        var power = new Forms.ToolStripMenuItem("Güç modu");
        foreach (var m in new[] { PowerMode.Quiet, PowerMode.Balanced, PowerMode.Performance })
        {
            var item = new Forms.ToolStripMenuItem(PowerService.ModeName(m)) { Tag = m };
            item.Click += (_, _) =>
            {
                var err = PowerService.SetMode(m);
                Notify("Güç modu: " + PowerService.ModeName(m), err ?? "Değiştirildi.");
            };
            power.DropDownItems.Add(item);
        }
        power.DropDownOpening += (_, _) =>
        {
            var cur = PowerService.CurrentMode();
            foreach (Forms.ToolStripMenuItem i in power.DropDownItems) i.Checked = (PowerMode)i.Tag! == cur;
        };
        _icon.ContextMenuStrip.Items.Add(power);

        var overlay = new Forms.ToolStripMenuItem("Mini izleme penceresi");
        overlay.Click += (_, _) => OverlayToggle?.Invoke();
        _icon.ContextMenuStrip.Opening += (_, _) => overlay.Checked = OverlayVisible?.Invoke() == true;
        _icon.ContextMenuStrip.Items.Add(overlay);
        var focus = new Forms.ToolStripMenuItem("Odak modu");
        focus.Click += (_, _) =>
        {
            if (FocusService.Active) FocusService.StopFocus();
            else { var w = FocusService.StartFocus(AppSettings.Current.FocusMinutes); if (w != null) Notify("Odak modu", w); }
        };
        _icon.ContextMenuStrip.Opening += (_, _) =>
        {
            focus.Text = FocusService.Active ? $"Odak modunu bitir ({(int)FocusService.Remaining.TotalMinutes} dk kaldı)" : $"Odak modu başlat ({AppSettings.Current.FocusMinutes} dk)";
            focus.Enabled = FocusService.Active || AppSettings.Current.FocusApps.Count + AppSettings.Current.FocusSites.Count > 0;
        };
        _icon.ContextMenuStrip.Items.Add(focus);
        _icon.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        _icon.ContextMenuStrip.Items.Add("Çıkış", null, (_, _) => _exit());
        _icon.DoubleClick += (_, _) => _show();
        _icon.BalloonTipClicked += (_, _) => _show();

        SystemInfo.CpuPercent();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
            if (res != null) return new Drawing.Icon(res.Stream, Forms.SystemInformation.SmallIconSize);
        }
        catch { }
        return Drawing.SystemIcons.Application;
    }

    private void Tick()
    {
        double cpu = SystemInfo.CpuPercent();
        var (total, avail) = SystemInfo.Memory();
        double ram = total == 0 ? 0 : (total - avail) * 100.0 / total;
        var c = SystemInfo.Volumes().FirstOrDefault(v => v.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase));
        var text = $"PC Asistan\nİşlemci %{cpu:0} · RAM %{ram:0}" + (c != null ? $"\nC: %{c.Percent:0} dolu ({Fmt.Bytes(c.Free)} boş)" : "");
        if (FocusService.Active) text += $"\nOdak modu: {(int)FocusService.Remaining.TotalMinutes} dk kaldı";
        _icon.Text = text.Length > 127 ? text[..127] : text;

        if ((DateTime.Now - _lastDiskCheck).TotalMinutes >= 10)
        {
            _lastDiskCheck = DateTime.Now;
            CheckDisks();
        }
        if ((DateTime.Now - _lastTempCheck).TotalSeconds >= 30)
        {
            _lastTempCheck = DateTime.Now;
            CheckTemps();
        }
        if ((DateTime.Now - _lastBgCheck).TotalMinutes >= 15)
        {
            _lastBgCheck = DateTime.Now;
            CheckBackgroundScan();
        }
        if ((DateTime.Now - _lastMinute).TotalSeconds >= 60)
        {
            _lastMinute = DateTime.Now;
            if (PowerService.TravelChargeActive && PowerService.CheckTravelCharge())
                Notify("Pil koruma modu yeniden açıldı", "Yolculuk şarjı bitti; pil yeniden sınırlı şarj edilecek.");
        }
        if ((DateTime.Now - _lastSurge).TotalMinutes >= 5)
        {
            _lastSurge = DateTime.Now;
            if (DiskWatchService.Running && DiskWatchService.CheckSurge() is var (title, msg))
            {
                Notify(title, msg, Forms.ToolTipIcon.Warning);
                if (AppSettings.Current.NtfyDisk) NotifyService.Fire(title, msg, 4, "chart_with_upwards_trend");
            }
        }
        if ((DateTime.Now - _lastBackupCheck).TotalMinutes >= 10)
        {
            _lastBackupCheck = DateTime.Now;
            var bs = AppSettings.Current;
            if (bs.BackupEnabled && (bs.LastBackup is not DateTime lb || (DateTime.Now - lb).TotalHours >= 24)) RunBackup(quiet: true);
        }
    }

    private void CheckDisks()
    {
        var s = AppSettings.Current;
        if (!s.DiskWarnEnabled) return;
        foreach (var v in SystemInfo.Volumes().Where(v => v.Percent >= s.DiskWarnPercent))
        {
            if (_warned.TryGetValue(v.Name, out var t) && (DateTime.Now - t).TotalHours < 6) continue;
            _warned[v.Name] = DateTime.Now;
            Notify($"{v.Title} %{v.Percent:0} dolu",
                   $"Sadece {Fmt.Bytes(v.Free)} boş alan kaldı. Temizlik için tıkla.", Forms.ToolTipIcon.Warning);
            if (s.NtfyDisk) NotifyService.Fire($"{v.Name.TrimEnd('\\')} sürücüsü %{v.Percent:0} dolu",
                                               $"Sadece {Fmt.Bytes(v.Free)} boş alan kaldı.", 4, "floppy_disk");
        }
    }

    private DateTime _lastMinute = DateTime.MinValue, _lastSurge = DateTime.Now, _lastBackupCheck = DateTime.Now.AddMinutes(-8);

    // ---- Yedekleme ----
    /// <summary>Yedeklemeyi arka planda düşük öncelikle çalıştırır. quiet: yalnızca sorun olursa bildir.</summary>
    public void RunBackup(bool quiet)
    {
        if (BackupService.Running) return;
        Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.Lowest;
            var r = BackupService.Run(null, CancellationToken.None);
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                bool first = AppSettings.Current.LastBackup is DateTime t && (DateTime.Now - t).TotalMinutes < 5 && r.Copied > 0 && r.Updated == 0 && r.Removed == 0 && quiet;
                if (r.Error != null) Notify("Yedekleme yapılamadı", r.Error, Forms.ToolTipIcon.Warning);
                else if (!quiet || first) Notify("Yedekleme tamamlandı", $"{r.Copied + r.Updated:N0} dosya kopyalandı ({Fmt.Bytes(r.Bytes)})." + (r.Errors > 0 ? $" {r.Errors} dosya kullanımda olduğu için atlandı." : ""));
                if (!quiet) NotifyService.Fire("Yedekleme " + (r.Error == null ? "tamamlandı" : "yapılamadı"), r.Error ?? $"{r.Copied + r.Updated:N0} dosya kopyalandı ({Fmt.Bytes(r.Bytes)}).", 3, "floppy_disk");
            });
        }, TaskCreationOptions.LongRunning);
    }

    // ---- Aşırı ısınma uyarısı ----
    private DateTime _lastTempCheck = DateTime.MinValue, _lastTempWarn = DateTime.MinValue;
    private int _hotCount;
    private bool _tempBusy;

    private async void CheckTemps()
    {
        if (_tempBusy) return;
        _tempBusy = true;
        try
        {
            var smp = await Task.Run(SensorsService.Sample);
            double? cpu = smp.LenovoCpu ?? smp.CpuTemp;
            double? gpu = smp.Gpus.FirstOrDefault()?.Temp;
            // ACPI bölgesi çekirdekten düşük okur; Lenovo sensörü gerçek çekirdek sıcaklığıdır
            double cpuLimit = smp.LenovoCpu != null ? 97 : 90;
            bool hot = cpu >= cpuLimit || gpu >= 88;
            _hotCount = hot ? _hotCount + 1 : 0;
            if (_hotCount >= 3 && (DateTime.Now - _lastTempWarn).TotalMinutes >= 30)
            {
                _lastTempWarn = DateTime.Now;
                var what = string.Join(", ", new[] { cpu >= cpuLimit ? $"işlemci {cpu:0} °C" : null, gpu >= 88 ? $"ekran kartı {gpu:0} °C" : null }.Where(x => x != null));
                Notify("Bilgisayar çok ısındı", $"{what}. Havalandırma deliklerinin açık olduğundan emin ol.", Forms.ToolTipIcon.Warning);
                if (AppSettings.Current.NtfyTemp) NotifyService.Fire("Bilgisayar çok ısındı", what, 4, "fire");
            }
        }
        catch { }
        finally { _tempBusy = false; }
    }

    // ---- Haftalık arka plan taraması (klasör büyümesi için) ----
    private bool _bgScan;
    private DateTime _lastBgCheck = DateTime.MinValue;

    private async void CheckBackgroundScan()
    {
        if (_bgScan || ScreenTimeService.IdleSeconds() < 600) return;
        var due = SystemInfo.Volumes().Select(v => v.Name)
            .FirstOrDefault(r => SnapshotService.LastScan(r) is not DateTime t || (DateTime.Now - t).TotalDays >= 7);
        if (due == null) return;
        _bgScan = true;
        try
        {
            await Task.Factory.StartNew(() =>
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                var r = new DiskScanner().Scan(due, CancellationToken.None);
                SnapshotService.Save(r);
            }, TaskCreationOptions.LongRunning);
        }
        catch { }
        finally { _bgScan = false; GC.Collect(); }
    }

    public void Notify(string title, string text, Forms.ToolTipIcon icon = Forms.ToolTipIcon.Info) =>
        _icon.ShowBalloonTip(8000, title, text, icon);

    public void Dispose()
    {
        _timer.Stop();
        _icon.Visible = false;
        _icon.Dispose();
    }
}

public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "PCAsistan";
    public const string TaskName = "PCAsistan Haftalik Temizlik";

    public static string Exe => Environment.ProcessPath ?? "";

    public static bool IsEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(Name) != null;
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (enabled) k.SetValue(Name, $"\"{Exe}\" --tray");
        else k.DeleteValue(Name, false);
    }

    /// <summary>Windows Görev Zamanlayıcı'da haftalık temizlik görevi oluşturur veya siler.</summary>
    public static string? SetAutoClean(bool enabled, DayOfWeek day, int hour)
    {
        string args;
        if (enabled)
        {
            string d = day switch
            {
                DayOfWeek.Monday => "MON", DayOfWeek.Tuesday => "TUE", DayOfWeek.Wednesday => "WED",
                DayOfWeek.Thursday => "THU", DayOfWeek.Friday => "FRI", DayOfWeek.Saturday => "SAT", _ => "SUN"
            };
            args = $"/Create /F /SC WEEKLY /D {d} /ST {hour:00}:00 /TN \"{TaskName}\" /TR \"\\\"{Exe}\\\" --auto-clean\"";
        }
        else args = $"/Delete /F /TN \"{TaskName}\"";

        try
        {
            var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true
            })!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            if (p.ExitCode != 0 && enabled) return err.Trim();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    public static bool AutoCleanTaskExists()
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{TaskName}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    /// <summary>Sessiz temizlik: yalnızca "güvenli" işaretli öğeler, onay istemeden.</summary>
    public static long RunSafeClean()
    {
        var items = CleanupService.Analyze().Where(i => i.Safe && i.Available && !i.IsRecycleBin && i.Size > 0).ToList();
        long freed = items.Sum(CleanupService.Clean);
        var s = AppSettings.Current;
        s.LastAutoClean = DateTime.Now; s.LastAutoCleanFreed = freed; s.Save();
        ActionLog.Add(ActionKind.Cleanup, $"Otomatik temizlik: {Fmt.Bytes(freed)} boşaltıldı", string.Join(", ", items.Select(i => i.Name)));
        return freed;
    }
}
