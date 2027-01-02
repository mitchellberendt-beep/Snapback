using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Snapback;

/// <summary>Thin wrapper around one libmpv player. All calls are asynchronous so the UI never waits on the disk.</summary>
public sealed unsafe class Mpv : IDisposable
{
    const string Dll = "libmpv-2.dll";
    [DllImport(Dll)] static extern IntPtr mpv_create();
    [DllImport(Dll)] static extern int mpv_initialize(IntPtr h);
    [DllImport(Dll)] static extern void mpv_terminate_destroy(IntPtr h);
    [DllImport(Dll)] static extern int mpv_set_option_string(IntPtr h, byte[] name, byte[] val);
    [DllImport(Dll)] static extern int mpv_command_async(IntPtr h, ulong id, IntPtr[] args);
    [DllImport(Dll)] static extern int mpv_set_property_async(IntPtr h, ulong id, byte[] name, int fmt, ref IntPtr data);
    [DllImport(Dll)] static extern IntPtr mpv_get_property_string(IntPtr h, byte[] name);
    [DllImport(Dll)] static extern int mpv_observe_property(IntPtr h, ulong id, byte[] name, int fmt);
    [DllImport(Dll)] static extern IntPtr mpv_wait_event(IntPtr h, double timeout);
    [DllImport(Dll)] static extern IntPtr mpv_error_string(int err);
    [DllImport(Dll)] static extern void mpv_wakeup(IntPtr h);
    [DllImport(Dll)] static extern void mpv_free(IntPtr p);
    [DllImport(Dll)] static extern int mpv_request_log_messages(IntPtr h, byte[] level);

    [StructLayout(LayoutKind.Sequential)] struct Ev { public int Id; public int Error; public ulong User; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct EvProp { public IntPtr Name; public int Format; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct EvEnd { public int Reason; public int Error; }
    [StructLayout(LayoutKind.Sequential)] struct EvLog { public IntPtr Prefix, Level, Text; public int Lvl; }

    readonly IntPtr _h; public IntPtr Handle => _h;
    readonly Thread _thread;
    readonly Dispatcher _ui;
    volatile bool _dead;

    // Last known state, updated from mpv's event thread and read by the UI every frame.
    double _time, _duration;
    public double Time => Volatile.Read(ref _time);
    public double Duration => Volatile.Read(ref _duration);
    public volatile bool Paused = true, Eof, Seeking, Loaded;
    public string? Path { get; set; }

    public event Action? FileLoaded, Restarted, EofReached;
    public event Action<string>? Failed;

    static byte[] U(string s) => Encoding.UTF8.GetBytes(s + "\0");
    public static string N(double d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    public Mpv(IntPtr wid, Action<Action<string, string>>? options = null, bool stage = false)
    {
        _ui = Dispatcher.CurrentDispatcher;
        _h = mpv_create();
        if (_h == IntPtr.Zero) throw new InvalidOperationException("The mpv playback engine could not start.");
        void O(string k, string v) { int r = mpv_set_option_string(_h, U(k), U(v)); if (r < 0) Log.Write($"mpv option {k}={v}: {Err(r)}"); }
        O("config", "no"); O("terminal", "no"); O("osc", "no"); O("input-default-bindings", "no"); O("input-vo-keyboard", "no");
        O("input-cursor", "no"); O("cursor-autohide", "no"); O("osd-level", "0"); O("ytdl", "no"); O("load-scripts", "no");
        O("idle", "yes"); O("keep-open", "yes"); O("pause", "yes"); O("hr-seek", "yes"); O("audio-display", "no"); O("sub", "no");
        O("volume-max", "250"); O("audio-client-name", "Snapback");
        // Clips live on a hard drive: read well ahead so playback never waits on it.
        O("cache", "yes"); O("demuxer-readahead-secs", "8"); O("demuxer-max-bytes", "400MiB"); O("demuxer-max-back-bytes", "200MiB");
        if (stage) { O("vo", "libmpv"); O("hwdec", "nvdec,auto-copy"); O("keepaspect", "no"); O("dither-depth", "no"); O("video-timing-offset", "0"); }
        else if (wid != IntPtr.Zero)
        {
            O("wid", wid.ToInt64().ToString()); O("force-window", "yes");
            O("vo", "gpu-next,gpu"); O("gpu-api", "d3d11"); O("hwdec", "auto-safe"); O("background-color", "#000000");
        }
        else { O("vid", "no"); O("vo", "null"); O("force-window", "no"); }
        options?.Invoke(O);
        int rc = mpv_initialize(_h);
        if (rc < 0) throw new InvalidOperationException("The mpv playback engine could not start: " + Err(rc));
        mpv_request_log_messages(_h, U("error"));
        mpv_observe_property(_h, 1, U("time-pos"), 5);
        mpv_observe_property(_h, 2, U("duration"), 5);
        mpv_observe_property(_h, 3, U("pause"), 3);
        mpv_observe_property(_h, 4, U("eof-reached"), 3);
        _thread = new Thread(Loop) { IsBackground = true, Name = "mpv events" };
        _thread.Start();
    }

    static string Err(int e) => Marshal.PtrToStringUTF8(mpv_error_string(e)) ?? e.ToString();

    void Loop()
    {
        while (!_dead)
        {
            var e = *(Ev*)mpv_wait_event(_h, 1);
            if (_dead) return;
            switch (e.Id)
            {
                case 1: return;
                case 2: var lg = *(EvLog*)e.Data; Log.Write("mpv " + Marshal.PtrToStringUTF8(lg.Prefix) + ": " + Marshal.PtrToStringUTF8(lg.Text)?.Trim()); break;
                case 5: if (e.Error < 0) Log.Write($"mpv command #{e.User}: {Err(e.Error)}"); break;
                case 4: if (e.Error < 0) Log.Write($"mpv property: {Err(e.Error)}"); break;
                case 7:
                    var end = *(EvEnd*)e.Data;
                    if (end.Reason == 4) { var m = Err(end.Error); Post(() => Failed?.Invoke(m)); }
                    break;
                case 8: Loaded = true; Post(() => FileLoaded?.Invoke()); break;
                case 20: Seeking = true; break;
                case 21: Seeking = false; Post(() => Restarted?.Invoke()); break;
                case 22:
                    var p = *(EvProp*)e.Data;
                    if (p.Format == 0) break;
                    if (e.User == 1) Volatile.Write(ref _time, *(double*)p.Data);
                    else if (e.User == 2) Volatile.Write(ref _duration, *(double*)p.Data);
                    else if (e.User == 3) Paused = *(int*)p.Data != 0;
                    else if (e.User == 4) { Eof = *(int*)p.Data != 0; if (Eof) Post(() => EofReached?.Invoke()); }
                    break;
            }
        }
    }
    void Post(Action a) { if (!_dead) _ui.BeginInvoke(DispatcherPriority.Send, () => { if (!_dead) a(); }); }

    public void Command(params string[] args)
    {
        if (_dead) return;
        var ptrs = new IntPtr[args.Length + 1];
        for (int i = 0; i < args.Length; i++) ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
        mpv_command_async(_h, 0, ptrs);
        for (int i = 0; i < args.Length; i++) Marshal.FreeCoTaskMem(ptrs[i]);
    }
    public void Set(string name, string value)
    {
        if (_dead) return;
        var p = Marshal.StringToCoTaskMemUTF8(value);
        mpv_set_property_async(_h, 0, U(name), 1, ref p);
        Marshal.FreeCoTaskMem(p);
    }
    public void Set(string name, double v) => Set(name, N(v));
    public string? Get(string name)
    {
        if (_dead) return null;
        var p = mpv_get_property_string(_h, U(name));
        if (p == IntPtr.Zero) return null;
        var s = Marshal.PtrToStringUTF8(p); mpv_free(p); return s;
    }

    public void Load(string path, double start = 0, bool play = false)
    {
        Path = path; Loaded = false; Seeking = true; Eof = false; Volatile.Write(ref _time, start); Volatile.Write(ref _duration, 0);
        Set("start", start > 0 ? N(start) : "none");
        Pause(!play);
        Command("loadfile", path, "replace");
    }
    /// <summary>Nothing is open any more, so no time is shown either.</summary>
    public void Clear() { Volatile.Write(ref _time, 0); Volatile.Write(ref _duration, 0); }
    public void Unload() { Path = null; Loaded = false; Command("stop"); }
    public void Pause(bool p) { Paused = p; Set("pause", p ? "yes" : "no"); }
    /// <summary>How often a place was asked for, to tell that apart from the video simply running on.</summary>
    public int Seeks { get; private set; }
    public void Seek(double t, bool exact = true)
    {
        Seeking = true; Eof = false; Seeks++; Volatile.Write(ref _time, t);
        Command("seek", N(Math.Max(0, t)), exact ? "absolute+exact" : "absolute+keyframes");
    }
    /// <summary>mpv's volume control is cubic, so convert from a plain gain (1 = unchanged).</summary>
    public void SetGain(double gain) => Set("volume", 100 * Math.Cbrt(Math.Clamp(gain, 0, 15)));

    /// <summary>Choose which of the clip's audio tracks are heard, and how loud each is.</summary>
    public void SetTracks(IReadOnlyList<(int index, double volume)> on)
    {
        if (on.Count == 0) { Set("lavfi-complex", ""); Set("aid", "no"); return; }
        if (on.Count == 1 && Math.Abs(on[0].volume - 1) < 0.005) { Set("lavfi-complex", ""); Set("aid", (on[0].index + 1).ToString()); return; }
        var sb = new StringBuilder();
        for (int i = 0; i < on.Count; i++) sb.Append($"[aid{on[i].index + 1}]volume={N(on[i].volume)}[m{i}];");
        for (int i = 0; i < on.Count; i++) sb.Append($"[m{i}]");
        sb.Append(on.Count == 1 ? "anull[ao]" : $"amix=inputs={on.Count}:normalize=0[ao]");
        Set("lavfi-complex", sb.ToString());
    }
    /// <summary>Apply an FFmpeg video filter graph to the picture (used for the vertical preview).</summary>
    public void SetVideoFilter(string? graph) =>
        Command("vf", "set", graph is null ? "" : $"lavfi=graph=%{Encoding.UTF8.GetByteCount(graph)}%{graph}");

    public void Dispose()
    {
        if (_dead) return;
        _dead = true; mpv_wakeup(_h);
        if (Thread.CurrentThread != _thread) _thread.Join(2000);
        mpv_terminate_destroy(_h);
    }
}
