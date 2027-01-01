using System.IO;
using System.Runtime.InteropServices;

namespace Snapback;

/// <summary>Records one microphone to a WAV file, and keeps a waveform of it that grows while it records. Uses what Windows itself has for sound, so nothing extra is needed.</summary>
public sealed class Recorder
{
    public enum Trouble { None, NoMic, Missing, Blocked, Busy, Lost, Disk, Other }
    public enum At { Opening, Running, Ended }
    const int Hz = 48000, Frame = 4, Per = Hz / Snapback.Wave.Rate;

    readonly string _id; readonly Thread _t; volatile bool _stop, _drop; volatile At _at; long _frames; int _loud; readonly System.Diagnostics.Stopwatch _since = new(); double _head;
    public string File { get; } public At State => _at; public Trouble Problem { get; private set; } public Wave Wave { get; } = new() { Peaks = [new byte[Snapback.Wave.Rate * 60]], Mip = [new byte[Snapback.Wave.Rate * 60 / Snapback.Wave.Coarse + 1]] };
    /// <summary>Seconds recorded so far.</summary>
    public double Length => Interlocked.Read(ref _frames) / (double)Hz;
    /// <summary>The same, but smooth between the small blocks that Windows hands over.</summary>
    public double Now => _at == At.Running ? _head + _since.Elapsed.TotalSeconds : Length;
    /// <summary>Nothing louder than the faintest hiss came in.</summary>
    public bool Silent => Volatile.Read(ref _loud) < 60;
    /// <summary>For testing: act out a problem that can't be caused without changing the PC.</summary>
    internal static string Fake = "";

    public Recorder(string id, string file) { _id = id; File = file; _t = new Thread(Run) { IsBackground = true, Name = "Voice recording", Priority = ThreadPriority.AboveNormal }; _t.SetApartmentState(ApartmentState.MTA); _t.Start(); }

    /// <summary>Finish the file. A microphone that is still being opened is let go of without waiting for it.</summary>
    public void Stop() { if (_at == At.Opening) _drop = true; _stop = true; if (!_drop) _t.Join(4000); }

    sealed class Bad(Trouble t) : Exception { public Trouble T => t; }
    static void Ok(int hr, Trouble other = Trouble.Other)
    {
        if (hr >= 0) return; Log.Write($"microphone: 0x{hr:X8}");
        throw new Bad((uint)hr switch { 0x80070490 => Trouble.NoMic, 0x80070005 => Trouble.Blocked, 0x8889000A or 0x88890017 => Trouble.Busy, 0x88890004 or 0x88890026 or 0x88890010 => Trouble.Lost, _ => other });
    }
    void Run()
    {
        FileStream? f = null; IAudioClient? c = null; bool began = false; object? en = null, dev = null, got0 = null;
        try
        {
            if (Fake == "none") Ok(unchecked((int)0x80070490)); if (Fake == "blocked") Ok(unchecked((int)0x80070005)); if (Fake == "busy") Ok(unchecked((int)0x8889000A)); if (Denied()) throw new Bad(Trouble.Blocked);
            var e = (IMMDeviceEnumerator)new MMDeviceEnumerator(); en = e; IMMDevice d;
            if (_id.Length == 0) Ok(e.GetDefaultAudioEndpoint(1, 0, out d), Trouble.NoMic); else { if (e.GetDevice(_id, out d) < 0 || d.GetState(out int st) < 0 || st != 1) throw new Bad(Trouble.Missing); }
            dev = d; var iid = typeof(IAudioClient).GUID; Ok(d.Activate(ref iid, 23, 0, out var o)); c = (IAudioClient)o;
            var w = new WaveFormat { Tag = 1, Channels = 2, Rate = Hz, Bytes = Hz * Frame, Align = Frame, Bits = 16 };
            Ok(c.Initialize(0, unchecked((int)0x88000000), 10_000_000, 0, ref w, 0)); iid = typeof(IAudioCaptureClient).GUID; Ok(c.GetService(ref iid, out var s)); got0 = s; var cap = (IAudioCaptureClient)s;
            if (_drop) return; Directory.CreateDirectory(Path.GetDirectoryName(File)!); f = new FileStream(File, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 1 << 16); Header(f, 0); Ok(c.Start()); var buf = new byte[1 << 16]; long heard = Environment.TickCount64, saved = heard;
            while (true)
            {
                bool last = _stop; Ok(cap.GetNextPacketSize(out uint n), Trouble.Lost);
                while (n > 0)
                {
                    Ok(cap.GetBuffer(out var data, out uint got, out uint flags, out _, out _), Trouble.Lost); int bytes = (int)got * Frame; if (buf.Length < bytes) buf = new byte[bytes];
                    if ((flags & 2) != 0) Array.Clear(buf, 0, bytes); else Marshal.Copy(data, buf, 0, bytes); Ok(cap.ReleaseBuffer(got), Trouble.Lost); Take(buf.AsSpan(0, bytes)); f.Write(buf, 0, bytes); heard = Environment.TickCount64; _head = Length; _since.Restart();
                    if (!began) { began = true; _at = At.Running; } Ok(cap.GetNextPacketSize(out n), Trouble.Lost);
                }
                if (last) break; if (Fake == "lost" && Length > 1.5) Ok(unchecked((int)0x88890004)); long now = Environment.TickCount64; if (now - heard > 4000) throw new Bad(Trouble.Lost);
                if (now - saved > 1000) { saved = now; Header(f, _frames * Frame); f.Flush(); } // Whatever happens to the PC, everything up to here can be played.
                if (Length > 4 * 3600) break; Thread.Sleep(8);
            }
        }
        catch (Bad b) { Problem = b.T; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("recording: " + e.Message); Problem = Trouble.Disk; }
        catch (Exception e) { Log.Write("recording: " + e); Problem = Trouble.Other; }
        finally
        {
            try { c?.Stop(); } catch { } Free(got0, c, dev, en);
            try { if (f is not null) { Header(f, _frames * Frame); f.Dispose(); } } catch (Exception e) { Log.Write("recording: " + e.Message); if (Problem == Trouble.None) Problem = Trouble.Disk; }
            if (f is not null && (_drop || !began)) try { System.IO.File.Delete(File); } catch { }
            _at = At.Ended;
        }
    }
    /// <summary>Hand Windows its objects back on the thread that used them, instead of whenever memory is next cleaned up.</summary>
    static void Free(params object?[] l) { foreach (var o in l) if (o is not null && Marshal.IsComObject(o)) try { Marshal.ReleaseComObject(o); } catch { } }
    /// <summary>A voice belongs in the middle, so a microphone that only fills one side is heard on both.</summary>
    void Take(Span<byte> raw)
    {
        var s = MemoryMarshal.Cast<byte, short>(raw); long at = _frames; var p = Wave.Peaks[0]; var mip = Wave.Mip[0];
        for (int i = 0; i + 1 < s.Length; i += 2, at++)
        {
            int v = (s[i] + s[i + 1]) / 2; s[i] = s[i + 1] = (short)v; v = Math.Abs(v); if (v > _loud) _loud = v; int k = (int)(at / Per), m = k / Snapback.Wave.Coarse;
            if (k >= p.Length) { Array.Resize(ref p, p.Length * 2); Array.Resize(ref mip, p.Length / Snapback.Wave.Coarse + 1); Wave.Peaks[0] = p; Wave.Mip[0] = mip; }
            byte b = (byte)Math.Min(255, v * 255 / 32768); if (b > p[k]) p[k] = b; if (b > mip[m]) mip[m] = b;
        }
        Interlocked.Exchange(ref _frames, at);
    }
    static void Header(FileStream f, long data)
    {
        long at = Math.Max(44, f.Position); f.Position = 0; Span<byte> h = stackalloc byte[44]; void T(Span<byte> h, int i, string s) { for (int k = 0; k < 4; k++) h[i + k] = (byte)s[k]; } T(h, 0, "RIFF"); BitConverter.TryWriteBytes(h[4..], (uint)(36 + data)); T(h, 8, "WAVE"); T(h, 12, "fmt "); BitConverter.TryWriteBytes(h[16..], 16);
        BitConverter.TryWriteBytes(h[20..], (short)1); BitConverter.TryWriteBytes(h[22..], (short)2); BitConverter.TryWriteBytes(h[24..], Hz); BitConverter.TryWriteBytes(h[28..], Hz * Frame); BitConverter.TryWriteBytes(h[32..], (short)Frame); BitConverter.TryWriteBytes(h[34..], (short)16); T(h, 36, "data"); BitConverter.TryWriteBytes(h[40..], (uint)data); f.Write(h); f.Position = at;
    }

    /// <summary>Every microphone that is plugged in and switched on.</summary>
    public static List<(string id, string name)> Devices()
    {
        var l = new List<(string, string)>(); if (Fake == "none") return l;
        IMMDeviceEnumerator? e0 = null; IMMDeviceCollection? c0 = null;
        try { var e = e0 = (IMMDeviceEnumerator)new MMDeviceEnumerator(); if (e.EnumAudioEndpoints(1, 1, out var c) < 0) return l; c0 = c; c.GetCount(out uint n); for (uint i = 0; i < n; i++) if (c.Item(i, out var d) >= 0) { if (d.GetId(out var id) >= 0) l.Add((id, Name(d))); Free(d); } } catch (Exception e) { Log.Write("microphones: " + e.Message); } finally { Free(c0, e0); }
        return l;
    }
    public static string? Default() { IMMDeviceEnumerator? e = null; IMMDevice? d = null; try { e = (IMMDeviceEnumerator)new MMDeviceEnumerator(); return Fake != "none" && e.GetDefaultAudioEndpoint(1, 0, out d) >= 0 ? Name(d) : null; } catch { return null; } finally { Free(d, e); } }
    static string Name(IMMDevice d)
    {
        var k = new Key { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 }; if (d.OpenPropertyStore(0, out var s) < 0 || s.GetValue(ref k, out var v) < 0) return "Microphone";
        try { return v.Type == 31 && Marshal.PtrToStringUni(v.A) is { Length: > 0 } n ? n : "Microphone"; } finally { PropVariantClear(ref v); Free(s); }
    }
    /// <summary>The switches under Privacy, Microphone in Windows Settings. Only read, never changed.</summary>
    static bool Denied()
    {
        const string K = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone"; foreach (var root in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser }) foreach (var k in new[] { K, K + @"\NonPackaged" }) try { using var r = root.OpenSubKey(k); if (r?.GetValue("Value") as string == "Deny") return true; } catch { }
        return false;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)] struct WaveFormat { public short Tag, Channels; public int Rate, Bytes; public short Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Key { public Guid Id; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] struct Variant { public short Type, R1, R2, R3; public nint A, B; }
    [DllImport("ole32")] static extern int PropVariantClear(ref Variant v);
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator;
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection l); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMMDeviceCollection { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IMMDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); [PreserveSig] int GetState(out int s); }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IPropertyStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out Key k); [PreserveSig] int GetValue(ref Key k, out Variant v); }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioClient { [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, ref WaveFormat f, nint session); [PreserveSig] int GetBufferSize(out uint n); [PreserveSig] int GetStreamLatency(out long l); [PreserveSig] int GetCurrentPadding(out uint n); [PreserveSig] int IsFormatSupported(int mode, ref WaveFormat f, out nint near); [PreserveSig] int GetMixFormat(out nint f); [PreserveSig] int GetDevicePeriod(out long a, out long b); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset(); [PreserveSig] int SetEventHandle(nint h); [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioCaptureClient { [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong at, out ulong qpc); [PreserveSig] int ReleaseBuffer(uint frames); [PreserveSig] int GetNextPacketSize(out uint frames); }
}
