using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace PCAsistan.Core;

public class NetProc : Observable
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    private double _down, _up; private long _totDown, _totUp; private int _conns; private string _remotes = "";
    public double Down { get => _down; set { Set(ref _down, value); Raise(nameof(DownText)); } }
    public double Up { get => _up; set { Set(ref _up, value); Raise(nameof(UpText)); } }
    public long TotalDown { get => _totDown; set { Set(ref _totDown, value); Raise(nameof(TotalDownText)); Raise(nameof(Total)); } }
    public long TotalUp { get => _totUp; set { Set(ref _totUp, value); Raise(nameof(TotalUpText)); Raise(nameof(Total)); } }
    public long Total => _totDown + _totUp;
    public int Connections { get => _conns; set => Set(ref _conns, value); }
    public string Remotes { get => _remotes; set => Set(ref _remotes, value); }
    public string DownText => _down < 1 ? "" : Fmt.Bytes((long)_down) + "/sn";
    public string UpText => _up < 1 ? "" : Fmt.Bytes((long)_up) + "/sn";
    public string TotalDownText => _totDown == 0 ? "" : Fmt.Bytes(_totDown);
    public string TotalUpText => _totUp == 0 ? "" : Fmt.Bytes(_totUp);
}

/// <summary>
/// Program başına ağ trafiği. Yönetici olarak çalışırken Windows çekirdek olay izlemesi (ETW) ile
/// her programın gönderdiği/aldığı baytları sayar; aksi halde yalnızca TCP bağlantılarını listeler.
/// </summary>
public static class NetworkMonitor
{
    private const string SessionName = "PCAsistan-Net";
    private static TraceEventSession? _session;
    private static readonly ConcurrentDictionary<int, long[]> _bytes = new(); // [down, up]
    public static DateTime Since { get; private set; }
    public static bool Running => _session != null;
    public static string? Error { get; private set; }

    public static bool Start()
    {
        if (_session != null) return true;
        if (!Sys.IsAdmin) { Error = Tr("Yönetici izni gerekiyor."); return false; }
        try
        {
            var s = new TraceEventSession(SessionName) { StopOnDispose = true };
            s.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);
            var k = s.Source.Kernel;
            k.TcpIpRecv += d => Add(d.ProcessID, d.size, 0);
            k.TcpIpSend += d => Add(d.ProcessID, 0, d.size);
            k.TcpIpRecvIPV6 += d => Add(d.ProcessID, d.size, 0);
            k.TcpIpSendIPV6 += d => Add(d.ProcessID, 0, d.size);
            k.UdpIpRecv += d => Add(d.ProcessID, d.size, 0);
            k.UdpIpSend += d => Add(d.ProcessID, 0, d.size);
            k.UdpIpRecvIPV6 += d => Add(d.ProcessID, d.size, 0);
            k.UdpIpSendIPV6 += d => Add(d.ProcessID, 0, d.size);
            _session = s;
            Since = DateTime.Now;
            var t = new Thread(() => { try { s.Source.Process(); } catch { } }) { IsBackground = true, Name = "ETW-Net" };
            t.Start();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
            Error = null;
            return true;
        }
        catch (Exception ex) { Error = ex.Message; _session = null; return false; }
    }

    public static void Stop()
    {
        try { _session?.Dispose(); } catch { }
        _session = null;
    }

    private static void Add(int pid, int down, int up)
    {
        if (pid <= 0) return;
        var a = _bytes.GetOrAdd(pid, _ => new long[2]);
        Interlocked.Add(ref a[0], down);
        Interlocked.Add(ref a[1], up);
    }

    public static Dictionary<int, (long down, long up)> Totals() =>
        _bytes.ToDictionary(kv => kv.Key, kv => (Interlocked.Read(ref kv.Value[0]), Interlocked.Read(ref kv.Value[1])));

    // ---- TCP bağlantı tablosu (yönetici gerektirmez) ----

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

    private const int AF_INET = 2, AF_INET6 = 23, TCP_TABLE_OWNER_PID_ALL = 5;

    /// <summary>PID → (kurulu bağlantı sayısı, uzak adresler)</summary>
    public static Dictionary<int, (int count, HashSet<string> remotes)> Connections()
    {
        var map = new Dictionary<int, (int, HashSet<string>)>();
        void Add(int pid, string remote)
        {
            if (!map.TryGetValue(pid, out var v)) v = (0, new HashSet<string>());
            v.Item2.Add(remote);
            map[pid] = (v.Item1 + 1, v.Item2);
        }
        foreach (var af in new[] { AF_INET, AF_INET6 })
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, TCP_TABLE_OWNER_PID_ALL, 0);
            if (size <= 0) continue;
            size += 4096;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, false, af, TCP_TABLE_OWNER_PID_ALL, 0) != 0) continue;
                int n = Marshal.ReadInt32(buf);
                int rowSize = af == AF_INET ? 24 : 56;
                for (int i = 0; i < n; i++)
                {
                    var row = buf + 4 + i * rowSize;
                    if (af == AF_INET)
                    {
                        int state = Marshal.ReadInt32(row);
                        if (state != 5) continue; // ESTABLISHED
                        var ip = new IPAddress((uint)Marshal.ReadInt32(row + 12));
                        if (IPAddress.IsLoopback(ip)) continue;
                        Add(Marshal.ReadInt32(row + 20), ip.ToString());
                    }
                    else
                    {
                        var addr = new byte[16];
                        Marshal.Copy(row + 24, addr, 0, 16);
                        int state = Marshal.ReadInt32(row + 48);
                        if (state != 5) continue;
                        var ip = new IPAddress(addr);
                        if (IPAddress.IsLoopback(ip)) continue;
                        Add(Marshal.ReadInt32(row + 52), ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString());
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return map;
    }

    private static readonly ConcurrentDictionary<int, (string name, string path)> _names = new();
    public static (string name, string path) ProcName(int pid)
    {
        if (pid == 4) return ("System", "");
        return _names.GetOrAdd(pid, p =>
        {
            try
            {
                using var pr = Process.GetProcessById(p);
                string path = "";
                try { path = pr.MainModule?.FileName ?? ""; } catch { }
                return (pr.ProcessName, path);
            }
            catch { return (Trf("(kapanmış işlem {0})", p), ""); }
        });
    }
}
