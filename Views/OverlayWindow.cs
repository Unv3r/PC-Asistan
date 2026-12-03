using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>
/// Oyun oynarken köşede duran, tıklamaları arkasına geçiren küçük izleme penceresi.
/// Not: "özel tam ekran" (exclusive fullscreen) oyunlarda görünmez; "kenarlıksız pencere" modunda çalışır.
/// </summary>
public class OverlayWindow : Window
{
    private static OverlayWindow? _instance;
    private readonly TextBlock _text = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Foreground = Brushes.White, LineHeight = 18 };
    private readonly System.Threading.Timer _timer;
    private bool _sampling;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

    public static bool IsShown => _instance != null;

    public static void Toggle()
    {
        if (_instance != null) HideOverlay(); else ShowOverlay();
        AppSettings.Current.OverlayVisible = _instance != null;
        AppSettings.Current.Save();
    }

    public static void ShowOverlay()
    {
        if (_instance != null) return;
        _instance = new OverlayWindow();
        _instance.Show();
        FpsMonitor.Start();
    }

    public static void HideOverlay()
    {
        _instance?.Close();
        _instance = null;
        FpsMonitor.Stop();
    }

    public static void Reposition() => _instance?.Place();

    private OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x12, 0x18)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 12, 6),
            Child = _text
        };
        _text.Text = "PC Asistan…";
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            // WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80000 | 0x80 | 0x08000000);
        };
        Loaded += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        _timer = new System.Threading.Timer(_ => Sample(), null, 500, 1500);
        Closed += (_, _) => _timer.Dispose();
    }

    private void Place()
    {
        var wa = SystemParameters.WorkArea;
        const double m = 12;
        int c = AppSettings.Current.OverlayCorner;
        Left = c is 1 or 3 ? wa.Right - ActualWidth - m : wa.Left + m;
        Top = c is 2 or 3 ? wa.Bottom - ActualHeight - m : wa.Top + m;
    }

    private void Sample()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var s = SensorsService.Sample();
            GetWindowThreadProcessId(GetForegroundWindow(), out int pid);
            var fps = FpsMonitor.Running ? FpsMonitor.Fps(pid) : null;
            var g = s.Gpus.FirstOrDefault();
            double? cpuT = s.LenovoCpu ?? s.CpuTemp;
            var lines = new List<string>();
            if (fps is double f) lines.Add($"FPS  {f,5:0}");
            lines.Add($"CPU  {s.CpuLoad,4:0}%" + (cpuT is double ct ? $"  {ct,3:0}°" : ""));
            if (g != null) lines.Add($"GPU  {g.Load ?? 0,4:0}%" + (g.Temp is double gt ? $"  {gt,3:0}°" : "") + (g.Power is double pw ? $"  {pw,3:0}W" : ""));
            if (g?.VramUsed is long vu && g.VramTotal is long vt && vt > 0) lines.Add($"VRAM {vu * 100.0 / vt,4:0}%");
            lines.Add($"RAM  {s.RamPercent,4:0}%");
            var text = string.Join("\n", lines);
            Dispatcher.BeginInvoke(() => _text.Text = text);
        }
        catch { }
        finally { _sampling = false; }
    }
}
