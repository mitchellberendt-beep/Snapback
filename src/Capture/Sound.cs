using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Snapback.Capture;

/// <summary>
/// One program, microphone or device, kept against the shared clock. Every packet says when it was heard, so quiet gaps stay the right length and a
/// sound card that runs slightly fast or slow is nudged back one sample at a time.
/// </summary>
public sealed class Source : IDisposable
{
    public const int Hz = 48000; const int Cap = Hz * 8; readonly float[] _ring = new float[Cap * 2]; readonly Lock _l = new(); long _next = long.MinValue, _t0; double _err; readonly Thread _th; volatile bool _stop;
    public string Name { get; } public bool Live { get; private set; } public string Problem { get; private set; } = ""; public int Jumps { get; private set; } public int Nudges { get; private set; } public double ErrMs => _err / 48.0; public float Peak; public double LagMs;
    public Source(string name, long t0, Func<(IAudioClient? c, int pid, string why)> open) { Name = name; _t0 = t0; _th = new Thread(() => Run(open)) { IsBackground = true, Name = name, Priority = ThreadPriority.AboveNormal }; _th.SetApartmentState(ApartmentState.MTA); _th.Start(); }

    void Run(Func<(IAudioClient? c, int pid, string why)> open)
    {
        while (!_stop)
        {
            IAudioClient? c = null; object? svc = null; nint ev = 0; try
            {
                (c, int pid, string why) = open(); if (c is null) { Problem = why; for (int i = 0; i < 10 && !_stop; i++) Thread.Sleep(100); continue; }
                ev = CreateEvent(0, false, false, null); Ck(c.SetEventHandle(ev)); var iid = typeof(IAudioCaptureClient).GUID; Ck(c.GetService(ref iid, out svc)); var cap = (IAudioCaptureClient)svc; Ck(c.Start()); Live = true; Problem = ""; using var p = pid > 0 ? Process.GetProcessById(pid) : null; long look = Win.Now;
                while (!_stop)
                {
                    WaitForSingleObject(ev, 100); while (true) { Ck(cap.GetNextPacketSize(out uint n)); if (n == 0) break; int hr = cap.GetBuffer(out nint d, out n, out uint fl, out _, out ulong q); if (hr != 0) { Ck(hr); break; } LagMs = (Win.Now - (long)q) / 1e4; Put(d, (int)n, (fl & 2) != 0, (fl & 4) != 0 || q == 0 ? Win.Now - n * 10_000_000L / Hz : (long)q); Ck(cap.ReleaseBuffer(n)); }
                    if (p is not null && Win.Now - look > 10_000_000) { look = Win.Now; if (p.HasExited) break; }
                }
                c.Stop();
            }
            catch (Exception e) { Problem = e.Message; Thread.Sleep(500); }
            finally { Live = false; if (svc is not null) Marshal.ReleaseComObject(svc); if (c is not null) Marshal.ReleaseComObject(c); if (ev != 0) CloseHandle(ev); }
        }
    }
    static void Ck(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    unsafe void Put(nint d, int n, bool silent, long at)
    {
        lock (_l)
        {
            long want = (long)((Int128)(at - _t0) * Hz / 10_000_000); int skip = 0, dup = 0;
            if (_next == long.MinValue || Math.Abs(want - _next) > Hz / 25) { if (_next != long.MinValue) Jumps++; if (_next != long.MinValue && want > _next) Blank(_next, want); _next = want; _err = 0; }
            else { _err += (want - _next - _err) * 0.02; if (_err > 48 && n > 1) { dup = 1; _err -= 1; Nudges++; } else if (_err < -48 && n > 1) { skip = 1; _err += 1; Nudges++; } }
            var s = (float*)d; for (int i = skip; i < n; i++) Set(_next++, silent ? 0 : s[i * 2], silent ? 0 : s[i * 2 + 1]); if (dup == 1) { Set(_next++, silent ? 0 : s[n * 2 - 2], silent ? 0 : s[n * 2 - 1]); }
        }
    }
    void Set(long i, float a, float b) { if (i < 0) return; int k = (int)(i % Cap) * 2; _ring[k] = a; _ring[k + 1] = b; }
    void Blank(long a, long b) { if (b - a > Cap) a = b - Cap; for (; a < b; a++) Set(a, 0, 0); }
    /// <summary>Add what was heard from <paramref name="from"/> on. Anything that hasn't arrived is silence.</summary>
    public void Take(long from, int n, Span<float> to)
    {
        lock (_l) { float pk = 0; for (int i = 0; i < n; i++) { long at = from + i; if (at >= _next || at < _next - Cap + 1 || at < 0) { to[i * 2] = to[i * 2 + 1] = 0; continue; } int k = (int)(at % Cap) * 2; float a = _ring[k], b = _ring[k + 1]; _ring[k] = _ring[k + 1] = 0; to[i * 2] = a; to[i * 2 + 1] = b; pk = Math.Max(pk, Math.Max(Math.Abs(a), Math.Abs(b))); } Peak = Math.Max(pk, Peak * 0.9f); }
    }
    public void Stop() => _stop = true;
    public void Dispose() { _stop = true; _th.Join(1500); }
    [DllImport("kernel32")] static extern nint CreateEvent(nint a, bool m, bool i, string? n); [DllImport("kernel32")] static extern int WaitForSingleObject(nint h, int ms); [DllImport("kernel32")] static extern bool CloseHandle(nint h);
}

/// <summary>Opening a program's sound, or a microphone, through Windows' own audio interfaces.</summary>
public static class Audio
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)] public struct Fmt { public short Tag, Ch; public int Rate, Bytes; public short Align, Bits, Extra; }
    public static Fmt Float => new() { Tag = 3, Ch = 2, Rate = Source.Hz, Bytes = Source.Hz * 8, Align = 8, Bits = 32 };
    [StructLayout(LayoutKind.Sequential)] struct Params { public int Type, Pid, Mode; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct Blob { [FieldOffset(0)] public short Vt; [FieldOffset(8)] public int Size; [FieldOffset(16)] public nint Data; }

    public static unsafe (IAudioClient?, int, string) Program(int pid)
    { var p = new Params { Type = 1, Pid = pid, Mode = 0 }; var b = new Blob { Vt = 65, Size = sizeof(Params), Data = (nint)(&p) }; var done = new Done(); var iid = typeof(IAudioClient).GUID;
        ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, (nint)(&b), done, out var op); if (!done.Ready.WaitOne(3000)) return (null, 0, "Windows didn't answer"); op.GetActivateResult(out int hr, out var o); if (hr < 0) return (null, 0, $"Windows refused (0x{hr:X8})");
        var c = (IAudioClient)o; var f = Float; hr = c.Initialize(0, unchecked((int)0x80060000), 200_000, 0, ref f, 0); return hr < 0 ? (null, 0, $"Windows refused (0x{hr:X8})") : (c, pid, "");
    }
    public static (IAudioClient?, int, string) Mic(string id)
    {
        if (Finder.Only is not null && id == "") return (null, 0, "Not during checks"); var d = ById(id); if (d is null) return (null, 0, "No microphone"); var iid = typeof(IAudioClient).GUID; int hr = d.Activate(ref iid, 23, 0, out var o); if (hr < 0) return (null, 0, $"No access (0x{hr:X8})");
        var c = (IAudioClient)o; var f = Float; hr = c.Initialize(0, unchecked((int)0x88040000), 400_000, 0, ref f, 0); return hr < 0 ? (null, 0, $"No access (0x{hr:X8})") : (c, 0, "");
    }
    /// <summary>A microphone by the id Snapback keeps for it. Nothing means the one Windows uses.</summary>
    static IMMDevice? ById(string id) { var e = (IMMDeviceEnumerator)SoundDevices.New(); return (id == "" ? e.GetDefaultAudioEndpoint(1, 0, out var d) : e.GetDevice(id, out d)) >= 0 ? d : null; }
    static bool? _each; /// <summary>Whether this Windows can give one program its own sound. It is tried once, on Snapback itself.</summary>
    public static bool PerApp { get { if (_each is null) { if (Environment.GetEnvironmentVariable("SNAPBACK_NOAPPS") == "1") _each = false; else try { var (c, _, _) = Program(Environment.ProcessId); _each = c is not null; if (c is not null) Marshal.ReleaseComObject(c); } catch { _each = false; } } return _each.Value; } }
    public static IMMDevice? Device(int flow, string? name) { var e = (IMMDeviceEnumerator)SoundDevices.New(); if (name is null) return e.GetDefaultAudioEndpoint(flow, 0, out var d) >= 0 ? d : null; e.EnumAudioEndpoints(flow, 1, out var c); c.GetCount(out uint n); for (uint i = 0; i < n; i++) { c.Item(i, out var x); if (Name(x).Equals(name, StringComparison.OrdinalIgnoreCase)) return x; } return null; }
    /// <summary>Everything that goes to one output device, for games that can send voice chat to a device of its own.</summary>
    public static (IAudioClient?, int, string) Output(string? name)
    {
        if (Finder.Only is not null && name is null) name = "Dummy Output (VB-Audio Virtual Cable)";
        var d = Device(0, name); if (d is null) return (null, 0, "That device isn't connected"); var iid = typeof(IAudioClient).GUID; int hr = d.Activate(ref iid, 23, 0, out var o); if (hr < 0) return (null, 0, $"No access (0x{hr:X8})");
        var c = (IAudioClient)o; var f = Float; hr = c.Initialize(0, unchecked((int)0x88060000), 400_000, 0, ref f, 0); return hr < 0 ? (null, 0, $"No access (0x{hr:X8})") : (c, 0, "");
    }
    public static List<string> Names(int flow) { var l = new List<string>(); var e = (IMMDeviceEnumerator)SoundDevices.New(); if (e.EnumAudioEndpoints(flow, 1, out var c) < 0) return l; c.GetCount(out uint n); for (uint i = 0; i < n; i++) { c.Item(i, out var x); l.Add(Name(x)); } return l; }
    /// <summary>Microphones and other sound inputs by id.</summary>
    public static List<(string id, string name)> Inputs() => Snapback.Recorder.Devices();
    public static string Name(IMMDevice d) { var k = new PropKey { Id = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 }; if (d.OpenPropertyStore(0, out var s) < 0 || s.GetValue(ref k, out var v) < 0) return "?"; try { return Marshal.PtrToStringUni(v.A) ?? "?"; } finally { PropVariantClear(ref v); } }

    [ComVisible(true)] sealed class Done : IActivateAudioInterfaceCompletionHandler, IAgileObject { public readonly ManualResetEvent Ready = new(false); public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation o) { Ready.Set(); return 0; } }
    [DllImport("mmdevapi", ExactSpelling = true, PreserveSig = false)] static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid iid, nint p, IActivateAudioInterfaceCompletionHandler h, out IActivateAudioInterfaceAsyncOperation op);
    [DllImport("ole32")] static extern int PropVariantClear(ref Variant v);
}
[StructLayout(LayoutKind.Sequential, Pack = 4)] public struct PropKey { public Guid Id; public int Pid; }
[StructLayout(LayoutKind.Sequential)] public struct Variant { public short Type, R1, R2, R3; public nint A, B; }
[ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAgileObject;
[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IActivateAudioInterfaceCompletionHandler { [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation o); }
[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IActivateAudioInterfaceAsyncOperation { void GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
/// <summary>Windows hands out one shared list of sound devices. Each part of Snapback takes its own hold on it, so one letting go doesn't take it from another.</summary>
public static class SoundDevices { public static object New() { var o = Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!; nint p = Marshal.GetIUnknownForObject(o); try { return Marshal.GetUniqueObjectForIUnknown(p); } finally { Marshal.Release(p); } } }
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection l); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d); }
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IMMDeviceCollection { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IMMDevice d); }
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore s); }
[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IPropertyStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out PropKey k); [PreserveSig] int GetValue(ref PropKey k, out Variant v); }
[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioClient { [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, ref Audio.Fmt f, nint session); [PreserveSig] int GetBufferSize(out uint n); [PreserveSig] int GetStreamLatency(out long l); [PreserveSig] int GetCurrentPadding(out uint n); [PreserveSig] int IsFormatSupported(int mode, ref Audio.Fmt f, out nint near); [PreserveSig] int GetMixFormat(out nint f); [PreserveSig] int GetDevicePeriod(out long a, out long b); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset(); [PreserveSig] int SetEventHandle(nint h); [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioCaptureClient { [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong at, out ulong qpc); [PreserveSig] int ReleaseBuffer(uint frames); [PreserveSig] int GetNextPacketSize(out uint frames); }
[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioRenderClient { [PreserveSig] int GetBuffer(uint frames, out nint data); [PreserveSig] int ReleaseBuffer(uint frames, uint flags); }
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioSessionManager2 { [PreserveSig] int A(nint a, int b, out nint c); [PreserveSig] int B(nint a, int b, out nint c); [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e); }
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioSessionEnumerator { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, out IAudioSessionControl2 s); }
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioSessionControl2 { [PreserveSig] int GetState(out int s); [PreserveSig] int B(out nint a); [PreserveSig] int C(nint a, nint b); [PreserveSig] int D(out nint a); [PreserveSig] int E(nint a, nint b); [PreserveSig] int F(out Guid a); [PreserveSig] int G(ref Guid a, nint b); [PreserveSig] int H(nint a); [PreserveSig] int I(nint a); [PreserveSig] int J(out nint a); [PreserveSig] int K(out nint a); [PreserveSig] int GetProcessId(out int pid); [PreserveSig] int IsSystemSoundsSession(); }
[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float v); }
