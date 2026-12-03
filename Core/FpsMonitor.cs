using System.Collections.Concurrent;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace PCAsistan.Core;

/// <summary>
/// Oyunların saniyedeki kare sayısı (FPS): DirectX'in "Present" olaylarını ETW ile sayar (PresentMon'un yöntemi).
/// DirectX 9/10/11/12 oyunlarında çalışır; yönetici izni gerekir.
/// </summary>
public static class FpsMonitor
{
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static TraceEventSession? _session;
    private static readonly ConcurrentDictionary<int, int> _counts = new();
    private static Dictionary<int, double> _fps = new();
    private static DateTime _lastRoll = DateTime.UtcNow;
    private static readonly object Gate = new();

    public static bool Running => _session != null;

    public static bool Start()
    {
        if (_session != null) return true;
        if (!Sys.IsAdmin) return false;
        try
        {
            var s = new TraceEventSession("PCAsistan-FPS") { StopOnDispose = true };
            s.EnableProvider(Dxgi, TraceEventLevel.Informational);
            s.EnableProvider(D3D9, TraceEventLevel.Informational);
            s.Source.AllEvents += e =>
            {
                // DXGI Present_Start = 42, PresentMultiplaneOverlay_Start = 55; D3D9 Present_Start = 1
                int id = (int)e.ID;
                if ((e.ProviderGuid == Dxgi && (id == 42 || id == 55)) || (e.ProviderGuid == D3D9 && id == 1))
                    _counts.AddOrUpdate(e.ProcessID, 1, (_, c) => c + 1);
            };
            _session = s;
            new Thread(() => { try { s.Source.Process(); } catch { } }) { IsBackground = true, Name = "ETW-FPS" }.Start();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
            return true;
        }
        catch { _session = null; return false; }
    }

    public static void Stop()
    {
        try { _session?.Dispose(); } catch { }
        _session = null;
    }

    /// <summary>Verilen işlemin son ölçülen FPS'i (yoksa null).</summary>
    public static double? Fps(int pid)
    {
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            double secs = (now - _lastRoll).TotalSeconds;
            if (secs >= 0.9)
            {
                var snap = _counts.ToArray();
                _counts.Clear();
                _fps = snap.ToDictionary(kv => kv.Key, kv => kv.Value / secs);
                _lastRoll = now;
            }
            return _fps.TryGetValue(pid, out var f) && f >= 1 ? f : null;
        }
    }
}
