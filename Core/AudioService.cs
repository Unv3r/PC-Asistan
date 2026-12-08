using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PCAsistan.Core;

/// <summary>A speaker, headphone or microphone as Windows' sound settings see it.</summary>
public class AudioDevice
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Adapter { get; init; } = "";
    public bool Capture { get; init; }
    /// <summary>1 active, 2 disabled, 4 not present, 8 unplugged.</summary>
    public int State { get; init; }
    public bool Default { get; set; }
    public bool DefaultComm { get; set; }
    public float? Volume { get; set; }
    public bool? Muted { get; set; }

    public bool Active => State == 1;
    public string StateText => State switch { 1 => Tr("Hazır"), 2 => Tr("Devre dışı"), 8 => Tr("Takılı değil"), _ => Tr("Yok") };
    public string FullName => Adapter.Length > 0 && !Name.Contains(Adapter, StringComparison.OrdinalIgnoreCase) ? $"{Name} ({Adapter})" : Name;
}

/// <summary>An app using the microphone or camera, or that asked for it.</summary>
public record CapabilityUse(string App, bool InUse, DateTime? LastUsed, bool Denied);

/// <summary>Sound, microphone and camera: devices, the defaults, volume and mute, privacy switches, the Windows audio service.</summary>
public static class AudioService
{
    // ---------------- Core Audio COM ----------------
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumeratorCo { }
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] private class PolicyConfigCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid fmtid; public int pid; public PropertyKey(Guid g, int p) { fmtid = g; pid = p; } }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant pv);

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long def, out long min);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
    }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(); [PreserveSig] int GetDeviceFormat(); [PreserveSig] int ResetDeviceFormat(); [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod(); [PreserveSig] int SetProcessingPeriod(); [PreserveSig] int GetShareMode(); [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue(); [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool visible);
    }

    private static readonly PropertyKey FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly PropertyKey AdapterName = new(new Guid("026e516e-b814-414b-83cd-856d6fef4822"), 2);
    private const int Render = 0, CaptureFlow = 1, Console_ = 0, Communications = 2, ClsCtxAll = 23;

    private static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();

    private static string Prop(IPropertyStore s, PropertyKey k)
    {
        if (s.GetValue(ref k, out var v) != 0) return "";
        try { return v.vt == 31 && v.p != IntPtr.Zero ? Marshal.PtrToStringUni(v.p) ?? "" : ""; }
        finally { PropVariantClear(ref v); }
    }

    private static string? DefaultId(IMMDeviceEnumerator e, int flow, int role)
    {
        if (e.GetDefaultAudioEndpoint(flow, role, out var d) != 0 || d == null) return null;
        try { d.GetId(out var id); return id; } finally { Marshal.ReleaseComObject(d); }
    }

    private static T? Activate<T>(IMMDevice d) where T : class
    {
        var iid = typeof(T).GUID;
        return d.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var o) == 0 ? o as T : null;
    }

    /// <summary>Speakers and microphones (not the ones that were removed long ago).</summary>
    public static List<AudioDevice> Devices()
    {
        var list = new List<AudioDevice>();
        var e = Enumerator();
        try
        {
            foreach (var flow in new[] { Render, CaptureFlow })
            {
                string? def = DefaultId(e, flow, Console_), comm = DefaultId(e, flow, Communications);
                if (e.EnumAudioEndpoints(flow, 1 | 2 | 8, out var col) != 0) continue;
                col.GetCount(out var n);
                for (uint i = 0; i < n; i++)
                {
                    if (col.Item(i, out var d) != 0) continue;
                    try
                    {
                        d.GetId(out var id);
                        d.GetState(out var st);
                        string name = "", adapter = "";
                        if (d.OpenPropertyStore(0, out var ps) == 0)
                        {
                            name = Prop(ps, FriendlyName); adapter = Prop(ps, AdapterName);
                            Marshal.ReleaseComObject(ps);
                        }
                        var a = new AudioDevice { Id = id, Name = name.Length > 0 ? name : Tr("Bilinmeyen aygıt"), Adapter = adapter, Capture = flow == CaptureFlow, State = st, Default = id == def, DefaultComm = id == comm };
                        if (st == 1 && Activate<IAudioEndpointVolume>(d) is IAudioEndpointVolume v)
                        {
                            if (v.GetMasterVolumeLevelScalar(out var lvl) == 0) a.Volume = lvl;
                            if (v.GetMute(out var m) == 0) a.Muted = m;
                            Marshal.ReleaseComObject(v);
                        }
                        list.Add(a);
                    }
                    finally { Marshal.ReleaseComObject(d); }
                }
                Marshal.ReleaseComObject(col);
            }
        }
        finally { Marshal.ReleaseComObject(e); }
        return list;
    }

    private static bool WithVolume(string id, Func<IAudioEndpointVolume, int> act)
    {
        var e = Enumerator();
        try
        {
            if (e.GetDevice(id, out var d) != 0) return false;
            try
            {
                if (Activate<IAudioEndpointVolume>(d) is not IAudioEndpointVolume v) return false;
                try { return act(v) == 0; } finally { Marshal.ReleaseComObject(v); }
            }
            finally { Marshal.ReleaseComObject(d); }
        }
        finally { Marshal.ReleaseComObject(e); }
    }

    public static bool SetMute(string id, bool mute) { var g = Guid.Empty; return WithVolume(id, v => v.SetMute(mute, ref g)); }
    public static bool SetVolume(string id, float level) { var g = Guid.Empty; return WithVolume(id, v => v.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), ref g)); }

    /// <summary>Makes a device the default for everything (sound, calls). Uses the same interface as the Sound control panel.</summary>
    public static bool SetDefault(AudioDevice d)
    {
        try
        {
            var pc = (IPolicyConfig)new PolicyConfigCo();
            try
            {
                bool ok = true;
                for (int role = 0; role < 3; role++) ok &= pc.SetDefaultEndpoint(d.Id, role) == 0;
                if (ok) ActionLog.Add(ActionKind.Other, Trf("Varsayılan ses aygıtı: {0}", d.FullName));
                return ok;
            }
            finally { Marshal.ReleaseComObject(pc); }
        }
        catch { return false; }
    }

    /// <summary>Turns a disabled sound device back on.</summary>
    public static bool Enable(AudioDevice d)
    {
        try
        {
            var pc = (IPolicyConfig)new PolicyConfigCo();
            try
            {
                bool ok = pc.SetEndpointVisibility(d.Id, true) == 0;
                if (ok) ActionLog.Add(ActionKind.Other, Trf("Ses aygıtı etkinleştirildi: {0}", d.FullName));
                return ok;
            }
            finally { Marshal.ReleaseComObject(pc); }
        }
        catch { return false; }
    }

    /// <summary>
    /// Opens a microphone for listening (nothing is recorded or saved) so its level can be read. Dispose to stop.
    /// Throws UnauthorizedAccessException when Windows' privacy settings block the microphone.
    /// </summary>
    public sealed class MicMeter : IDisposable
    {
        private IMMDeviceEnumerator? _e;
        private IMMDevice? _d;
        private IAudioClient? _client;
        private IAudioMeterInformation? _meter;

        public MicMeter(string id)
        {
            _e = Enumerator();
            if (_e.GetDevice(id, out _d) != 0 || _d == null) throw new InvalidOperationException(Tr("Mikrofon bulunamadı."));
            _meter = Activate<IAudioMeterInformation>(_d) ?? throw new InvalidOperationException(Tr("Mikrofon açılamadı."));
            _client = Activate<IAudioClient>(_d) ?? throw new InvalidOperationException(Tr("Mikrofon açılamadı."));
            int hr = _client.GetMixFormat(out var fmt);
            if (hr != 0) Throw(hr);
            try { hr = _client.Initialize(0, 0, 2_000_000, 0, fmt, IntPtr.Zero); }
            finally { Marshal.FreeCoTaskMem(fmt); }
            if (hr != 0) Throw(hr);
            hr = _client.Start();
            if (hr != 0) Throw(hr);
        }

        private void Throw(int hr)
        {
            Dispose();
            if (hr == unchecked((int)0x80070005)) throw new UnauthorizedAccessException(Tr("Windows gizlilik ayarları mikrofona erişimi engelliyor."));
            if (hr == unchecked((int)0x8889000A)) throw new InvalidOperationException(Tr("Mikrofonu başka bir program tek başına kullanıyor (özel mod)."));
            throw new InvalidOperationException(Trf("Mikrofon açılamadı (0x{0:X8}).", hr));
        }

        /// <summary>0..1</summary>
        public float Peak => _meter != null && _meter.GetPeakValue(out var p) == 0 ? p : 0;

        public void Dispose()
        {
            try { _client?.Stop(); } catch { }
            foreach (var o in new object?[] { _client, _meter, _d, _e })
                if (o != null) try { Marshal.ReleaseComObject(o); } catch { }
            _client = null; _meter = null; _d = null; _e = null;
        }
    }

    /// <summary>Plays a short two-tone chime on the default speaker.</summary>
    public static void TestSound()
    {
        const int rate = 44100;
        var samples = new List<short>();
        foreach (var (freq, ms) in new[] { (660.0, 220), (880.0, 320) })
        {
            int n = rate * ms / 1000;
            for (int i = 0; i < n; i++)
            {
                double env = Math.Min(1, Math.Min(i, n - i) / (rate * 0.02));
                samples.Add((short)(Math.Sin(2 * Math.PI * freq * i / rate) * 9000 * env));
            }
        }
        var ms2 = new MemoryStream();
        var w = new BinaryWriter(ms2);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + samples.Count * 2); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(samples.Count * 2);
        foreach (var s in samples) w.Write(s);
        ms2.Position = 0;
        using var player = new System.Media.SoundPlayer(ms2);
        player.PlaySync();
    }

    // ---------------- privacy ----------------
    private const string Consent = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    private static string? Value(RegistryKey root, string sub)
    {
        try { using var k = root.OpenSubKey(Consent + sub); return k?.GetValue("Value") as string; } catch { return null; }
    }

    /// <summary>(whole device blocked by an admin, this user's switch off, desktop apps off)</summary>
    public static (bool device, bool user, bool desktop) Blocked(string cap) =>
        (Value(Registry.LocalMachine, cap) == "Deny", Value(Registry.CurrentUser, cap) == "Deny", Value(Registry.CurrentUser, cap + @"\NonPackaged") == "Deny");

    /// <summary>Turns this user's switches back on (microphone or webcam).</summary>
    public static string Allow(string cap)
    {
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Consent + cap)) k.SetValue("Value", "Allow");
            using (var k = Registry.CurrentUser.CreateSubKey(Consent + cap + @"\NonPackaged")) k.SetValue("Value", "Allow");
            ActionLog.Add(ActionKind.Tweak, cap == "webcam" ? Tr("Uygulamaların kameraya erişimi açıldı") : Tr("Uygulamaların mikrofona erişimi açıldı"));
            return Tr("✓ İzin verildi. Açık olan programı (Zoom, Teams, Discord…) kapatıp yeniden aç.");
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    public static string AllowDevice(string cap)
    {
        try
        {
            using var k = Registry.LocalMachine.CreateSubKey(Consent + cap);
            k.SetValue("Value", "Allow");
            ActionLog.Add(ActionKind.Tweak, cap == "webcam" ? Tr("Bu cihazda kamera erişimi açıldı") : Tr("Bu cihazda mikrofon erişimi açıldı"));
            return Tr("✓ Bu cihazda erişim açıldı.");
        }
        catch (Exception ex) { return "✗ " + ex.Message; }
    }

    /// <summary>Apps that used (or are using) the microphone or camera, newest first.</summary>
    public static List<CapabilityUse> Uses(string cap)
    {
        var list = new List<CapabilityUse>();
        void Read(RegistryKey parent, bool desktop)
        {
            foreach (var name in parent.GetSubKeyNames())
            {
                if (name == "NonPackaged") continue;
                try
                {
                    using var k = parent.OpenSubKey(name);
                    if (k == null) continue;
                    long start = k.GetValue("LastUsedTimeStart") is long s ? s : 0, stop = k.GetValue("LastUsedTimeStop") is long t ? t : 0;
                    bool denied = k.GetValue("Value") as string == "Deny";
                    if (start == 0 && !denied) continue;
                    string app = desktop ? Path.GetFileNameWithoutExtension(name.Replace('#', '\\')) : name.Split('_')[0];
                    if (!desktop && app.Contains('.')) app = app[(app.LastIndexOf('.') + 1)..];
                    DateTime? last = start > 0 ? DateTime.FromFileTime(Math.Max(start, stop)) : null;
                    list.Add(new CapabilityUse(app, start > 0 && stop == 0, last, denied));
                }
                catch { }
            }
        }
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Consent + cap);
            if (root != null) Read(root, false);
            using var np = Registry.CurrentUser.OpenSubKey(Consent + cap + @"\NonPackaged");
            if (np != null) Read(np, true);
        }
        catch { }
        return list.OrderByDescending(u => u.InUse).ThenByDescending(u => u.LastUsed).ToList();
    }

    // ---------------- checks ----------------
    public static List<PnpDevice> Cameras() => Diags.Devices("PNPClass='Camera' OR PNPClass='Image'").Where(d => d.Present).ToList();

    public static List<Diag> CheckSound()
    {
        var list = new List<Diag>
        {
            Diags.Service("Audiosrv", Tr("Windows Ses hizmeti"), Tr("Hiçbir programdan ses çıkmaz.")),
            Diags.Service("AudioEndpointBuilder", Tr("Ses aygıtı hizmeti"), Tr("Ses aygıtları görünmez."))
        };
        var devs = Devices();
        var outs = devs.Where(d => !d.Capture).ToList();
        var spk = outs.FirstOrDefault(d => d.Default && d.Active);
        if (spk == null)
            list.Add(outs.FirstOrDefault(d => d.Active) is AudioDevice any
                ? new Diag(Tr("Varsayılan hoparlör"), HopState.Bad, Tr("Varsayılan ses çıkışı seçili değil."), new DiagFix(Trf("“{0}” yap", Short(any.Name)), () => SetDefault(any) ? Tr("✓ Varsayılan yapıldı.") : Tr("✗ Yapılamadı.")))
                : new Diag(Tr("Hoparlör ya da kulaklık"), HopState.Bad, outs.Any(d => d.State == 2) ? Tr("Tüm ses çıkışları devre dışı bırakılmış.") : Tr("Hiçbir ses çıkışı bulunamadı: kulaklık ya da hoparlör takılı mı? Ses kartı sürücüsü aşağıda kontrol ediliyor.")));
        else
        {
            list.Add(new Diag(Tr("Varsayılan hoparlör"), HopState.Ok, spk.FullName));
            if (spk.Muted == true)
                list.Add(new Diag(Tr("Ses kapalı"), HopState.Bad, Trf("“{0}” sessize alınmış.", spk.Name), new DiagFix(Tr("Sesi aç"), () => SetMute(spk.Id, false) ? Tr("✓ Ses açıldı.") : Tr("✗ Açılamadı."))));
            else if (spk.Volume is float v && v < 0.05f)
                list.Add(new Diag(Tr("Ses seviyesi"), HopState.Bad, Trf("Ses seviyesi %{0:0}: duyulmayacak kadar kısık.", v * 100), new DiagFix(Tr("%50 yap"), () => SetVolume(spk.Id, 0.5f) ? Tr("✓ Ses %50 yapıldı.") : Tr("✗ Değiştirilemedi."))));
            else if (spk.Volume is float v2)
                list.Add(new Diag(Tr("Ses seviyesi"), HopState.Ok, Trf("%{0:0}", v2 * 100)));
            var alt = outs.FirstOrDefault(d => d.Active && !d.Default && !Regex(d.Name + " " + d.Adapter, "hdmi|displayport|display audio|nvidia high definition|amd high definition"));
            if (alt != null && Regex(spk.Name + " " + spk.Adapter, "hdmi|displayport|nvidia high definition|amd high definition|intel.*display"))
            {
                list.Add(new Diag(Tr("Ses ekrana gidiyor"), HopState.Warn, Trf("Ses monitöre ya da TV'ye (HDMI/DisplayPort) gönderiliyor. Hoparlörü olmayan bir ekransa ses duyulmaz. Diğer çıkış: {0}", alt.FullName),
                    new DiagFix(Tr("Diğerine geç"), () => SetDefault(alt) ? Trf("✓ Ses artık “{0}” üzerinden.", alt.Name) : Tr("✗ Değiştirilemedi."))));
            }
        }
        // a disabled output only matters when there is no working one (Windows ships some disabled on purpose)
        if (!outs.Any(d => d.Active))
            foreach (var d in outs.Where(d => d.State == 2))
                list.Add(new Diag(Trf("Devre dışı çıkış: {0}", d.FullName), HopState.Warn, Tr("Bu ses çıkışı Windows'ta kapatılmış."), new DiagFix(Tr("Etkinleştir"), () => Enable(d) ? Tr("✓ Etkinleştirildi.") : Tr("✗ Etkinleştirilemedi."))));
        AddDrivers(list, Diags.Devices("PNPClass='MEDIA' OR PNPClass='AudioEndpoint'"), Tr("Ses kartı"));
        return list;
    }

    public static List<Diag> CheckMic()
    {
        var list = new List<Diag>();
        var (dev, user, desktop) = Blocked("microphone");
        if (dev) list.Add(new Diag(Tr("Mikrofon erişimi (bu cihaz)"), HopState.Bad, Tr("Bu cihazda mikrofon erişimi tamamen kapalı."), new DiagFix(Tr("Aç"), () => AllowDevice("microphone"), Admin: true)));
        if (user) list.Add(new Diag(Tr("Mikrofon erişimi"), HopState.Bad, Tr("Uygulamaların mikrofona erişimi kapalı: hiçbir program seni duyamaz."), new DiagFix(Tr("İzin ver"), () => Allow("microphone"))));
        else if (desktop) list.Add(new Diag(Tr("Masaüstü uygulamaları"), HopState.Bad, Tr("Masaüstü uygulamalarının (Zoom, Discord, Chrome…) mikrofona erişimi kapalı."), new DiagFix(Tr("İzin ver"), () => Allow("microphone"))));
        else if (!dev) list.Add(new Diag(Tr("Mikrofon izni"), HopState.Ok, Tr("Uygulamalar mikrofonu kullanabilir.")));

        var mics = Devices().Where(d => d.Capture).ToList();
        var mic = mics.FirstOrDefault(d => d.Default && d.Active);
        if (mic == null)
            list.Add(mics.FirstOrDefault(d => d.Active) is AudioDevice any
                ? new Diag(Tr("Varsayılan mikrofon"), HopState.Bad, Tr("Varsayılan mikrofon seçili değil."), new DiagFix(Trf("“{0}” yap", Short(any.Name)), () => SetDefault(any) ? Tr("✓ Varsayılan yapıldı.") : Tr("✗ Yapılamadı.")))
                : new Diag(Tr("Mikrofon"), HopState.Bad, mics.Any(d => d.State == 2) ? Tr("Tüm mikrofonlar devre dışı bırakılmış.") : Tr("Hiçbir mikrofon bulunamadı. Kulaklığın mikrofonu ayrı bir girişe takılıyorsa (pembe) oraya takılı olduğundan emin ol.")));
        else
        {
            list.Add(new Diag(Tr("Varsayılan mikrofon"), HopState.Ok, mic.FullName));
            if (mic.Muted == true)
                list.Add(new Diag(Tr("Mikrofon kapalı"), HopState.Bad, Trf("“{0}” Windows'ta sessize alınmış.", mic.Name), new DiagFix(Tr("Aç"), () => SetMute(mic.Id, false) ? Tr("✓ Mikrofon açıldı.") : Tr("✗ Açılamadı."))));
            else if (mic.Volume is float v && v < 0.1f)
                list.Add(new Diag(Tr("Mikrofon seviyesi"), HopState.Bad, Trf("Mikrofon seviyesi %{0:0}: karşı taraf seni duyamaz.", v * 100), new DiagFix(Tr("%80 yap"), () => SetVolume(mic.Id, 0.8f) ? Tr("✓ Seviye %80 yapıldı.") : Tr("✗ Değiştirilemedi."))));
            else if (mic.Volume is float v2)
                list.Add(new Diag(Tr("Mikrofon seviyesi"), v2 < 0.35f ? HopState.Warn : HopState.Ok, Trf("%{0:0}", v2 * 100) + (v2 < 0.35f ? Tr(" · sesin cılız gelebilir") : ""),
                    v2 < 0.35f ? new DiagFix(Tr("%80 yap"), () => SetVolume(mic.Id, 0.8f) ? Tr("✓ Seviye %80 yapıldı.") : Tr("✗ Değiştirilemedi.")) : null));
            if (!mic.DefaultComm && mics.FirstOrDefault(d => d.DefaultComm) is AudioDevice comm)
                list.Add(new Diag(Tr("Görüşme mikrofonu farklı"), HopState.Warn, Trf("Görüntülü görüşme programları “{0}” mikrofonunu kullanıyor olabilir.", comm.FullName),
                    new DiagFix(Tr("Aynısı yap"), () => SetDefault(mic) ? Tr("✓ Artık her şey aynı mikrofonu kullanıyor.") : Tr("✗ Değiştirilemedi."))));
        }
        if (!mics.Any(d => d.Active))
            foreach (var d in mics.Where(d => d.State == 2))
                list.Add(new Diag(Trf("Devre dışı mikrofon: {0}", d.FullName), HopState.Warn, Tr("Bu mikrofon Windows'ta kapatılmış."), new DiagFix(Tr("Etkinleştir"), () => Enable(d) ? Tr("✓ Etkinleştirildi.") : Tr("✗ Etkinleştirilemedi."))));
        var busy = Uses("microphone").Where(u => u.InUse).Select(u => u.App).Distinct().ToList();
        if (busy.Count > 0) list.Add(new Diag(Tr("Şu an mikrofonu kullanan"), HopState.Ok, string.Join(", ", busy)));
        return list;
    }

    public static List<Diag> CheckCamera()
    {
        var list = new List<Diag>();
        var (dev, user, desktop) = Blocked("webcam");
        if (dev) list.Add(new Diag(Tr("Kamera erişimi (bu cihaz)"), HopState.Bad, Tr("Bu cihazda kamera erişimi tamamen kapalı."), new DiagFix(Tr("Aç"), () => AllowDevice("webcam"), Admin: true)));
        if (user) list.Add(new Diag(Tr("Kamera erişimi"), HopState.Bad, Tr("Uygulamaların kameraya erişimi kapalı."), new DiagFix(Tr("İzin ver"), () => Allow("webcam"))));
        else if (desktop) list.Add(new Diag(Tr("Masaüstü uygulamaları"), HopState.Bad, Tr("Masaüstü uygulamalarının (Zoom, Discord, Chrome…) kameraya erişimi kapalı."), new DiagFix(Tr("İzin ver"), () => Allow("webcam"))));
        else if (!dev) list.Add(new Diag(Tr("Kamera izni"), HopState.Ok, Tr("Uygulamalar kamerayı kullanabilir.")));

        var cams = Cameras();
        if (cams.Count == 0)
            list.Add(new Diag(Tr("Kamera"), HopState.Bad, Tr("Kamera bulunamadı. Dizüstü bilgisayarlarda kameranın üstünde kayar bir kapak ya da klavyede kamera tuşu (F tuşlarından biri) olabilir; harici kamerayı başka bir USB girişine tak.")));
        foreach (var c in cams)
        {
            if (c.Disabled) list.Add(new Diag(c.Name, HopState.Bad, Tr("Kamera devre dışı bırakılmış."), new DiagFix(Tr("Etkinleştir"), () => Diags.EnableDevice(c), Admin: true)));
            else if (c.Problem) list.Add(new Diag(c.Name, HopState.Bad, c.CodeText, new DiagFix(Tr("Yeniden başlat"), () => Diags.RestartDevice(c), Admin: true)));
            else list.Add(new Diag(c.Name, HopState.Ok, Tr("Çalışıyor."), new DiagFix(Tr("Yeniden başlat"), () => Diags.RestartDevice(c), Admin: true)));
        }
        var busy = Uses("webcam").Where(u => u.InUse).Select(u => u.App).Distinct().ToList();
        if (busy.Count > 0) list.Add(new Diag(Tr("Kamerayı şu an kullanan"), HopState.Warn, Trf("{0}. Kamerayı aynı anda genelde tek program kullanabilir: diğer programda “kamera kullanımda” hatası alıyorsan bunu kapat.", string.Join(", ", busy))));
        return list;
    }

    private static void AddDrivers(List<Diag> list, List<PnpDevice> devs, string what)
    {
        foreach (var d in devs.Where(d => d.Present && (d.Problem || d.Disabled)))
            list.Add(d.Disabled
                ? new Diag(d.Name, HopState.Warn, Tr("Devre dışı bırakılmış."), new DiagFix(Tr("Etkinleştir"), () => Diags.EnableDevice(d), Admin: true))
                : new Diag(d.Name, HopState.Bad, d.CodeText, new DiagFix(Tr("Sürücüyü yeniden yükle"), () => Diags.ReinstallDevice(d), Admin: true,
                    Confirm: Trf("“{0}” kaldırılıp yeniden yüklensin mi? Birkaç saniye ses kesilir.", d.Name))));
        if (!devs.Any(d => d.Present && (d.Problem || d.Disabled)) && devs.Any(d => d.Class == "MEDIA"))
            list.Add(new Diag(Trf("{0} sürücüsü", what), HopState.Ok, string.Join(", ", devs.Where(d => d.Class == "MEDIA" && d.Present).Select(d => d.Name).Distinct().Take(3))));
    }

    private static bool Regex(string s, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(s, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static string Short(string s) => s.Length > 28 ? s[..27] + "…" : s;
}
