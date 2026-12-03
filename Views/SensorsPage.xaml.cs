using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class SensorsPage : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ObservableCollection<CoreLoad> _cores = new();
    private readonly List<(DateTime, double)> _temp = new(), _gpuTemp = new(), _load = new(), _gpuLoad = new();
    private bool _sampling;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(2);

    public SensorsPage()
    {
        InitializeComponent();
        Cores.ItemsSource = _cores;
        TempChart.LineColor = Color.FromRgb(0xFF, 0x8A, 0x4C);
        GpuChart.LineColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
        LoadChart.LineColor = Color.FromRgb(0x4F, 0x8C, 0xFF);
        GpuLoadChart.LineColor = Color.FromRgb(0xB0, 0x7C, 0xFF);
        foreach (var c in new[] { LoadChart, GpuLoadChart }) { c.MinY = 0; c.MaxY = 100; }
        TempChart.Points = _temp; GpuChart.Points = _gpuTemp; LoadChart.Points = _load; GpuLoadChart.Points = _gpuLoad;
        _timer.Tick += async (_, _) => await TickAsync();
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) { _timer.Start(); await TickAsync(); }
            else _timer.Stop();
        };
    }

    private async Task TickAsync()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var s = await Task.Run(SensorsService.Sample);
            var now = DateTime.Now;
            Apply(s, now);
        }
        catch { }
        finally { _sampling = false; }
    }

    private Brush TempBrush(double c) => (Brush)FindResource(c >= 85 ? "Bad" : c >= 70 ? "Warn" : "Good");

    private void Apply(SensorSample s, DateTime now)
    {
        CpuLoad.Text = Trf("%{0:0}", s.CpuLoad);
        CpuClock.Text = s.CpuMhz > 0 ? Trf("Ortalama saat hızı: {0:0.00} GHz", s.CpuMhz / 1000) : "";

        if (s.LenovoCpu is int lc)
        {
            CpuTempTitle.Text = Tr("İŞLEMCİ SICAKLIĞI");
            CpuTemp.Text = $"{lc} °C";
            CpuTemp.Foreground = TempBrush(lc);
            CpuTempNote.Text = Tr("Lenovo sensörü") + (s.Fan1 is int f1 ? $" · Fanlar {f1} / {s.Fan2 ?? 0} dev/dk" : "");
            Push(_temp, now, lc);
        }
        else if (s.CpuTemp is double ct)
        {
            CpuTemp.Text = $"{ct:0} °C";
            CpuTemp.Foreground = TempBrush(ct);
            Push(_temp, now, ct);
        }
        else
        {
            CpuTemp.Text = "–";
            CpuTempNote.Text = Tr("Bu bilgisayar ACPI sıcaklık sensörü bildirmiyor.");
        }

        var g = s.Gpus.FirstOrDefault();
        if (g != null)
        {
            GpuTemp.Text = g.Temp is double gt ? $"{gt:0} °C" : "–";
            if (g.Temp is double gt2) { GpuTemp.Foreground = TempBrush(gt2); Push(_gpuTemp, now, gt2); }
            Push(_gpuLoad, now, g.Load ?? 0);
            var parts = new List<string> { g.Name.Replace("NVIDIA ", "") };
            if (g.Load is double gl) parts.Add(Trf("Yük %{0:0}", gl));
            if (g.VramUsed is long vu && g.VramTotal is long vt) parts.Add($"Bellek {Fmt.Bytes(vu)} / {Fmt.Bytes(vt)}");
            if (g.Power is double pw) parts.Add($"{pw:0.#} W");
            if (g.Clock is double clk) parts.Add($"{clk:0} MHz");
            GpuNote.Text = string.Join(" · ", parts);
        }
        else
        {
            GpuTemp.Text = "–";
            GpuNote.Text = Tr("NVIDIA ekran kartı bulunamadı ya da şu an uykuda.");
        }

        Ram.Text = Trf("%{0:0}", s.RamPercent);
        var (total, avail) = SystemInfo.Memory();
        RamNote.Text = Trf("{0} kullanımda / {1}", Fmt.Bytes(total - avail), Fmt.Bytes(total));

        Push(_load, now, s.CpuLoad);

        // Ölçeği iki sıcaklık serisinde ortak tut
        var allT = _temp.Concat(_gpuTemp).Select(p => p.Item2).ToList();
        if (allT.Count > 0)
        {
            double lo = Math.Floor(Math.Min(allT.Min() - 5, 30) / 10) * 10, hi = Math.Ceiling(Math.Max(allT.Max() + 5, 70) / 10) * 10;
            TempChart.MinY = GpuChart.MinY = lo; TempChart.MaxY = GpuChart.MaxY = hi;
        }
        TempChart.Refresh(); GpuChart.Refresh(); LoadChart.Refresh(); GpuLoadChart.Refresh();

        // Çekirdekler
        if (_cores.Count != s.Cores.Count)
        {
            _cores.Clear();
            foreach (var c in s.Cores) _cores.Add(new CoreLoad { Index = c.index });
        }
        for (int i = 0; i < s.Cores.Count; i++) { _cores[i].Load = s.Cores[i].load; _cores[i].Mhz = s.Cores[i].mhz; }

        DiskTemps.Text = s.Disks.Count == 0
            ? Tr("Disk bilgisi okunamadı.")
            : string.Join("\n", s.Disks.Select(d =>
                $"{d.Name}:  " + (d.Temp is double t ? $"{t:0} °C" : Sys.IsAdmin ? Tr("sıcaklık bildirilmiyor") : Tr("sıcaklık için yönetici olarak başlat"))
                + (d.Wear is double w ? Trf("   ·   Yıpranma: %{0:0}", w) : "")));
    }

    private static void Push(List<(DateTime, double)> list, DateTime t, double v)
    {
        list.Add((t, v));
        list.RemoveAll(p => t - p.Item1 > Window);
    }
}
