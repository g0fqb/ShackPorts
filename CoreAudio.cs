using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ShackPorts;

// ---- Windows Core Audio (MMDevice + WASAPI session) interfaces, declared in vtable order ----

enum EDataFlow { Render = 0, Capture = 1, All = 2 }

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
class MMDeviceEnumeratorCom { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(EDataFlow flow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int Item(int index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    [PreserveSig] int RegisterSessionNotification(IntPtr n);
    [PreserveSig] int UnregisterSessionNotification(IntPtr n);
    [PreserveSig] int RegisterDuckNotification(IntPtr id, IntPtr n);
    [PreserveSig] int UnregisterDuckNotification(IntPtr n);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

[ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2
{
    // IAudioSessionControl
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int SetDisplayName(IntPtr name, IntPtr ctx);
    [PreserveSig] int GetIconPath(IntPtr path);
    [PreserveSig] int SetIconPath(IntPtr path, IntPtr ctx);
    [PreserveSig] int GetGroupingParam(out Guid g);
    [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr ctx);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
    // IAudioSessionControl2
    [PreserveSig] int GetSessionIdentifier(IntPtr id);
    [PreserveSig] int GetSessionInstanceIdentifier(IntPtr id);
    [PreserveSig] int GetProcessId(out uint pid);
    [PreserveSig] int IsSystemSoundsSession();
    [PreserveSig] int SetDuckingPreference(int optOut);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
    [PreserveSig] int GetMeteringChannelCount(out int count);
    [PreserveSig] int GetChannelsPeakValues(int count, IntPtr values);
    [PreserveSig] int QueryHardwareSupport(out int mask);
}

public sealed class AudioSessionInfo
{
    public uint Pid;
    public string Program = "";
    public bool Active;
    public bool SystemSounds;
    internal IAudioMeterInformation? Meter;
    public float Peak() { try { return Meter != null && Meter.GetPeakValue(out var p) == 0 ? p : 0; } catch { return 0; } }
}

public sealed class AudioEndpointInfo
{
    public string Id = "";              // {0.0.0.00000000}.{guid}
    public string InstanceId => @"SWD\MMDEVAPI\" + Id.ToUpperInvariant();
    public bool IsCapture;
    public bool IsDefault, IsDefaultComms;
    public List<AudioSessionInfo> Sessions = new();
    internal IAudioMeterInformation? Meter;
    public float Peak() { try { return Meter != null && Meter.GetPeakValue(out var p) == 0 ? p : 0; } catch { return 0; } }
}

/// <summary>Read-only snapshot of active audio devices and the programs using them.</summary>
public sealed class AudioSnapshot : IDisposable
{
    const int DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;
    static readonly Guid IID_SessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    static readonly Guid IID_Meter = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");
    static readonly Dictionary<uint, string> ProgramNames = new();

    public List<AudioEndpointInfo> Endpoints { get; } = new();
    readonly List<object> comObjects = new();

    public static AudioSnapshot Take()
    {
        var snap = new AudioSnapshot();
        try { snap.Fill(); } catch { }
        return snap;
    }

    void Fill()
    {
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        comObjects.Add(en);
        string Default(EDataFlow f, int role) =>
            en.GetDefaultAudioEndpoint(f, role, out var d) == 0 && d.GetId(out var id) == 0 ? Keep(d, id) : "";
        var defaults = new HashSet<string> { Default(EDataFlow.Render, 0), Default(EDataFlow.Capture, 0) };
        var comms = new HashSet<string> { Default(EDataFlow.Render, 2), Default(EDataFlow.Capture, 2) };

        if (en.EnumAudioEndpoints(EDataFlow.All, DEVICE_STATE_ACTIVE, out var coll) != 0) return;
        comObjects.Add(coll);
        coll.GetCount(out int n);
        for (int i = 0; i < n; i++)
        {
            if (coll.Item(i, out var dev) != 0) continue;
            comObjects.Add(dev);
            if (dev.GetId(out var id) != 0) continue;
            var ep = new AudioEndpointInfo
            {
                Id = id,
                IsCapture = id.StartsWith("{0.0.1.", StringComparison.Ordinal),
                IsDefault = defaults.Contains(id),
                IsDefaultComms = comms.Contains(id)
            };
            var iidMeter = IID_Meter;
            if (dev.Activate(ref iidMeter, CLSCTX_ALL, IntPtr.Zero, out var m) == 0) { ep.Meter = (IAudioMeterInformation)m; comObjects.Add(m); }

            var iidMgr = IID_SessionManager2;
            if (dev.Activate(ref iidMgr, CLSCTX_ALL, IntPtr.Zero, out var mgrObj) == 0)
            {
                comObjects.Add(mgrObj);
                var mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out var sessions) == 0)
                {
                    comObjects.Add(sessions);
                    sessions.GetCount(out int sc);
                    for (int s = 0; s < sc; s++)
                    {
                        if (sessions.GetSession(s, out var so) != 0) continue;
                        comObjects.Add(so);
                        var ctl = (IAudioSessionControl2)so;
                        ctl.GetState(out int state);
                        if (state == 2) continue; // expired
                        ctl.GetProcessId(out uint pid);
                        if (pid == (uint)Environment.ProcessId) continue; // our own level-bar listener
                        bool sys = ctl.IsSystemSoundsSession() == 0;
                        ep.Sessions.Add(new AudioSessionInfo
                        {
                            Pid = pid, SystemSounds = sys, Active = state == 1,
                            Program = sys ? "Windows sounds" : ProgramName(pid),
                            Meter = so as IAudioMeterInformation
                        });
                    }
                }
            }
            Endpoints.Add(ep);
        }
    }

    string Keep(object o, string id) { comObjects.Add(o); return id; }

    public static string RigName(string cmd)
    {
        var m = System.Text.RegularExpressions.Regex.Match(cmd, @"(?:--rig-name[= ]|\s-r\s+)(?:""([^""]+)""|(\S+))");
        return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : "";
    }

    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr buf, int len, out int ret);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    /// <summary>A process's command line (ProcessCommandLineInformation, Windows 8.1+). "" if not allowed.</summary>
    public static string CommandLine(uint pid)
    {
        IntPtr h = OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
        if (h == IntPtr.Zero) return "";
        IntPtr buf = Marshal.AllocHGlobal(65536);
        try
        {
            if (NtQueryInformationProcess(h, 60, buf, 65536, out _) != 0) return "";
            int bytes = (ushort)Marshal.ReadInt16(buf);
            IntPtr text = Marshal.ReadIntPtr(buf, IntPtr.Size);   // UNICODE_STRING { Length, MaxLength, Buffer }
            return Marshal.PtrToStringUni(text, bytes / 2);
        }
        catch { return ""; }
        finally { Marshal.FreeHGlobal(buf); CloseHandle(h); }
    }

    static string ProgramName(uint pid)
    {
        if (ProgramNames.TryGetValue(pid, out var n)) return n;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            n = p.ProcessName;
            try
            {
                var desc = p.MainModule?.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(desc) && desc.Length < 40) n = $"{desc.Trim()} ({p.ProcessName})";
            }
            catch { /* other users' / elevated processes */ }
        }
        catch { n = $"process {pid} (ended)"; }
        // a second copy of JTDX / WSJT-X / JS8Call is started with --rig-name=X (or -r X): show which setup this copy is
        var rig = RigName(CommandLine(pid));
        if (rig != "") n += $"  \u2013 setup \u201C{rig}\u201D";
        ProgramNames[pid] = n;
        return n;
    }

    /// <summary>A short "who's using what" signature, to rebuild the list only when it changes.</summary>
    public string Signature() => string.Join("|", Endpoints.Select(e =>
        e.Id + (e.IsDefault ? "D" : "") + (e.IsDefaultComms ? "C" : "") + ":" + string.Join(",", e.Sessions.Select(s => $"{s.Pid}{(s.Active ? "a" : "i")}"))));

    public void Dispose()
    {
        foreach (var o in comObjects.AsEnumerable().Reverse())
            try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { }
        comObjects.Clear();
    }
}

// ---- Setting the default device: Windows' IPolicyConfig (used by the Sound panel itself; stable since Windows 7) ----

[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
class PolicyConfigClientCom { }

[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat(IntPtr id, IntPtr format);
    [PreserveSig] int GetDeviceFormat(IntPtr id, int defaultFormat, IntPtr format);
    [PreserveSig] int ResetDeviceFormat(IntPtr id);
    [PreserveSig] int SetDeviceFormat(IntPtr id, IntPtr endpointFormat, IntPtr mixFormat);
    [PreserveSig] int GetProcessingPeriod(IntPtr id, int defaultPeriod, IntPtr defPeriod, IntPtr minPeriod);
    [PreserveSig] int SetProcessingPeriod(IntPtr id, IntPtr period);
    [PreserveSig] int GetShareMode(IntPtr id, IntPtr mode);
    [PreserveSig] int SetShareMode(IntPtr id, IntPtr mode);
    [PreserveSig] int GetPropertyValue(IntPtr id, int fxStore, IntPtr key, IntPtr value);
    [PreserveSig] int SetPropertyValue(IntPtr id, int fxStore, IntPtr key, IntPtr value);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
}

public static class AudioDefaults
{
    /// <summary>Make a device the Windows default. forCalls=false: everyday sound (console + multimedia roles); true: calls (communications role).</summary>
    public static bool Set(string endpointId, bool forCalls, out string error)
    {
        error = "";
        object? pc = null;
        try
        {
            pc = new PolicyConfigClientCom();
            var cfg = (IPolicyConfig)pc;
            int[] roles = forCalls ? new[] { 2 } : new[] { 0, 1 };
            foreach (var role in roles)
            {
                int hr = cfg.SetDefaultEndpoint(endpointId, role);
                if (hr != 0) { error = $"Windows refused (0x{hr:X8})."; return false; }
            }
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
        finally { if (pc != null) Marshal.ReleaseComObject(pc); }
    }
}

// ---- Listening to a capture device (shared mode: other programs such as JTDX keep working) ----

[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint padding);
    [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long defPeriod, out long minPeriod);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr h);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

public sealed record LevelReading(bool Ok, double PeakDb, double RmsDb, bool AllZero, int Frames, string Error);

/// <summary>Keeps a capture device running (shared mode) so Windows' level meter works when no other program is
/// recording from it. The audio itself is thrown away. Call Drain() regularly.</summary>
public sealed class AudioListener : IDisposable
{
    object? devObj, acObj, ccObj;
    bool started;
    public bool Ok => started;

    public AudioListener(string endpointId)
    {
        object? enObj = null;
        IntPtr fmt = IntPtr.Zero;
        try
        {
            enObj = new MMDeviceEnumeratorCom();
            if (((IMMDeviceEnumerator)enObj).GetDevice(endpointId, out var dev) != 0) return;
            devObj = dev;
            var iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out acObj) != 0) return;
            var ac = (IAudioClient)acObj;
            if (ac.GetMixFormat(out fmt) != 0) return;
            if (ac.Initialize(0 /*shared*/, 0, 10_000_000 /*1 s*/, 0, fmt, IntPtr.Zero) != 0) return;
            var iidC = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
            if (ac.GetService(ref iidC, out ccObj) != 0) return;
            started = ac.Start() == 0;
        }
        catch { started = false; }
        finally
        {
            if (fmt != IntPtr.Zero) Marshal.FreeCoTaskMem(fmt);
            if (enObj != null) Marshal.ReleaseComObject(enObj);
            if (!started) Dispose();
        }
    }

    /// <summary>Discard what has been captured. If the device has gone, Ok becomes false.</summary>
    public void Drain()
    {
        if (!started) return;
        try
        {
            var cc = (IAudioCaptureClient)ccObj!;
            while (true)
            {
                int hr = cc.GetNextPacketSize(out uint pk);
                if (hr < 0) { Dispose(); return; }
                if (pk == 0) return;
                hr = cc.GetBuffer(out _, out uint frames, out _, out _, out _);
                if (hr < 0) { Dispose(); return; }
                if (hr != 0) return;
                cc.ReleaseBuffer(frames);
            }
        }
        catch { Dispose(); }
    }

    public void Dispose()
    {
        if (started) try { ((IAudioClient)acObj!).Stop(); } catch { }
        started = false;
        foreach (var o in new[] { ccObj, acObj, devObj })
            try { if (o != null) Marshal.ReleaseComObject(o); } catch { }
        ccObj = acObj = devObj = null;
    }
}

public static class AudioProbe
{
    static readonly Guid IID_AudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    static readonly Guid IID_CaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    /// <summary>Listen to a capture endpoint for a moment and measure it. Shared mode, so it never blocks other programs.</summary>
    public static LevelReading Measure(string endpointId, int millis = 1000)
    {
        object? enObj = null, devObj = null, acObj = null, ccObj = null;
        IntPtr fmt = IntPtr.Zero;
        try
        {
            enObj = new MMDeviceEnumeratorCom();
            var en = (IMMDeviceEnumerator)enObj;
            if (en.GetDevice(endpointId, out var dev) != 0) return new(false, 0, 0, false, 0, "device not found");
            devObj = dev;
            var iid = IID_AudioClient;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out acObj) != 0) return new(false, 0, 0, false, 0, "cannot open");
            var ac = (IAudioClient)acObj;
            ac.GetMixFormat(out fmt);
            short tag = Marshal.ReadInt16(fmt, 0);
            int channels = Marshal.ReadInt16(fmt, 2);
            int bits = Marshal.ReadInt16(fmt, 14);
            bool isFloat = tag == 3 || (tag == unchecked((short)0xFFFE) && new Guid(ReadBytes(fmt, 24, 16)) == new Guid("00000003-0000-0010-8000-00aa00389b71"));
            int hr = ac.Initialize(0 /*shared*/, 0, 2_000_000 /*200 ms*/, 0, fmt, IntPtr.Zero);
            if (hr != 0) return new(false, 0, 0, false, 0, $"initialise failed 0x{hr:X8}");
            var iidC = IID_CaptureClient;
            if (ac.GetService(ref iidC, out ccObj) != 0) return new(false, 0, 0, false, 0, "no capture service");
            var cc = (IAudioCaptureClient)ccObj;
            ac.Start();

            double peak = 0, sumSq = 0; long n = 0; bool anyNonZero = false;
            var until = DateTime.UtcNow.AddMilliseconds(millis);
            var skipUntil = DateTime.UtcNow.AddMilliseconds(150); // ignore the start-up transient
            while (DateTime.UtcNow < until)
            {
                Thread.Sleep(20);
                while (cc.GetNextPacketSize(out uint pk) == 0 && pk > 0)
                {
                    if (cc.GetBuffer(out var data, out uint frames, out uint flags, out _, out _) != 0) break;
                    if (DateTime.UtcNow >= skipUntil && (flags & 2) == 0 /* not SILENT */)
                    {
                        for (int f = 0; f < frames; f++)
                        {
                            double v = isFloat ? BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, f * channels * 4))
                                     : bits == 16 ? Marshal.ReadInt16(data, f * channels * 2) / 32768.0
                                     : Marshal.ReadInt32(data, f * channels * (bits / 8)) / 2147483648.0;
                            double a = Math.Abs(v);
                            if (a > 0) anyNonZero = true;
                            if (a > peak) peak = a;
                            sumSq += v * v; n++;
                        }
                    }
                    else if (DateTime.UtcNow >= skipUntil) n += frames;
                    cc.ReleaseBuffer(frames);
                }
            }
            ac.Stop();
            double rms = n > 0 ? Math.Sqrt(sumSq / n) : 0;
            static double Db(double x) => x > 0 ? 20 * Math.Log10(x) : -200;
            return new(true, Db(peak), Db(rms), !anyNonZero, (int)n, "");
        }
        catch (Exception ex) { return new(false, 0, 0, false, 0, ex.Message); }
        finally
        {
            if (fmt != IntPtr.Zero) Marshal.FreeCoTaskMem(fmt);
            foreach (var o in new[] { ccObj, acObj, devObj, enObj })
                try { if (o != null) Marshal.ReleaseComObject(o); } catch { }
        }
    }

    static byte[] ReadBytes(IntPtr p, int offset, int len)
    {
        var b = new byte[len];
        Marshal.Copy(p + offset, b, 0, len);
        return b;
    }
}
