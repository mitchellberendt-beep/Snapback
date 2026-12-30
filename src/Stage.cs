using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Snapback;

/// <summary>The live preview surface. Its own thread takes frames from the players and draws them with the current look, so a slider shows its effect on the very next refresh.</summary>
public sealed unsafe class Stage : IDisposable
{
    const string Dll = "libmpv-2.dll";
    [StructLayout(LayoutKind.Sequential)] struct Par { public int Type; public void* Data; }
    [StructLayout(LayoutKind.Sequential)] struct GlInit { public IntPtr Get, Ctx; }
    [StructLayout(LayoutKind.Sequential)] struct Fbo { public int Id, W, H, Fmt; }
    [DllImport(Dll)] static extern int mpv_render_context_create(IntPtr* res, IntPtr mpv, Par* p);
    [DllImport(Dll)] static extern void mpv_render_context_set_update_callback(IntPtr ctx, IntPtr cb, IntPtr data);
    [DllImport(Dll)] static extern ulong mpv_render_context_update(IntPtr ctx);
    [DllImport(Dll)] static extern int mpv_render_context_render(IntPtr ctx, Par* p);
    [DllImport(Dll)] static extern void mpv_render_context_free(IntPtr ctx);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    delegate IntPtr GetProc(IntPtr c, IntPtr name); delegate void Upd(IntPtr c);

    sealed class Src { public IntPtr Ctx; public Upd Cb = null!; public volatile bool Hit; public Gl.Tex? T; public int W = 16, H = 16; public bool Has; public long Frames; }
    readonly Src[] _s = [new(), new()]; readonly GetProc _get; readonly IntPtr _wnd; readonly Thread _t; readonly AutoResetEvent _go = new(false); readonly ConcurrentQueue<Action> _jobs = new(); volatile bool _dead; Scene? _scene; int _ver, _drawn = -1; Comp _comp = null!;
    public (int w, int h) Window; public double LastMs; public long Draws; public string? Shoot; public string? Error;

    public Stage(IntPtr wnd)
    {
        _wnd = wnd; _get = (_, n) => Gl.Proc(Marshal.PtrToStringUTF8(n)!); var up = new ManualResetEventSlim(); Exception? bad = null;
        _t = new Thread(() =>
        {
            Gl.Context? c = null; try { c = new Gl.Context(wnd); Gl.Reset(); _comp = new Comp(); } catch (Exception e) { bad = e; }
            up.Set(); if (bad is not null) return; try { _comp.Warm(); } catch (Exception e) { Error = e.Message; Log.Write("preview: " + e); }
            while (!_dead) { _go.WaitOne(400); if (_dead) break; try { Turn(c!); } catch (Exception e) { if (Error != e.Message) Log.Write("preview: " + e); Error = e.Message; } }
            while (_jobs.TryDequeue(out var j)) j(); foreach (var s in _s) if (s.Ctx != 0) mpv_render_context_free(s.Ctx); c!.Dispose();
        }) { IsBackground = true, Name = "preview" }; _t.Start(); up.Wait(); if (bad is not null) throw bad;
    }
    /// <summary>Run something on the preview thread and wait for it.</summary>
    void Do(Action a) { var ev = new ManualResetEventSlim(); Exception? x = null; _jobs.Enqueue(() => { try { a(); } catch (Exception e) { x = e; } ev.Set(); }); _go.Set(); if (!ev.Wait(8000)) throw new TimeoutException("The preview stopped responding."); if (x is not null) throw x; }

    public void Attach(int i, Mpv m) => Do(() =>
    {
        var s = _s[i]; s.Cb = _ => { s.Hit = true; _go.Set(); }; var gi = new GlInit { Get = Marshal.GetFunctionPointerForDelegate(_get) }; IntPtr r; fixed (byte* api = "opengl\0"u8) { Par* p = stackalloc Par[] { new() { Type = 1, Data = api }, new() { Type = 2, Data = &gi }, default }; int rc = mpv_render_context_create(&r, m.Handle, p); if (rc < 0) throw new InvalidOperationException("The preview could not connect to the player (" + rc + ")."); }
        s.Ctx = r; mpv_render_context_set_update_callback(r, Marshal.GetFunctionPointerForDelegate(s.Cb), 0); Gl.Reset();
    });
    /// <summary>The size of the video about to be loaded on a player.</summary>
    public void Size(int i, int w, int h) { _s[i].W = Math.Max(2, w); _s[i].H = Math.Max(2, h); }
    public long Frames(int i) => Interlocked.Read(ref _s[i].Frames);
    public void Show(Scene s) { Volatile.Write(ref _scene, s); Interlocked.Increment(ref _ver); _go.Set(); }

    void Turn(Gl.Context c)
    {
        while (_jobs.TryDequeue(out var j)) j(); bool fresh = false;
        foreach (var s in _s)
        {
            if (s.Ctx == 0 || !s.Hit) continue; s.Hit = false; if ((mpv_render_context_update(s.Ctx) & 1) == 0) continue;
            if (s.T is null || s.T.W != s.W || s.T.H != s.H) { s.T?.Dispose(); s.T = new Gl.Tex(s.W, s.H); }
            var f = new Fbo { Id = (int)s.T.Fb, W = s.T.W, H = s.T.H, Fmt = Gl.RGB10 }; int no = 0; Par* p = stackalloc Par[] { new() { Type = 3, Data = &f }, new() { Type = 4, Data = &no }, new() { Type = 12, Data = &no }, default }; mpv_render_context_render(s.Ctx, p); Gl.Reset(); s.Has = true; Interlocked.Increment(ref s.Frames); fresh = true;
        }
        int v = Volatile.Read(ref _ver); var sc = Volatile.Read(ref _scene); if (sc is null || !fresh && v == _drawn) return; _drawn = v;
        GetClientRect(_wnd, out var r); int w = r.r, h = r.b; Window = (w, h); if (w < 8 || h < 8) return; var sw = Stopwatch.StartNew();
        // Work no larger than the window needs; every effect is measured relative to the picture, so it looks the same.
        var (ow, oh) = sc.Out; double k = Math.Min(1, Math.Max((double)w / ow, (double)h / oh) * Math.Max(1, sc.Look.z)); if (k > 0.75) k = 1; int cw = Math.Max(2, (int)(ow * k)), ch = Math.Max(2, (int)(oh * k)); var a = Tex(sc.DeckA); var b = Tex(sc.DeckB);
        var t = _comp.Draw(sc, a, b, cw, ch, sc.Edit is not null && !sc.EditClip, out var pre); var left = sc.EditClip ? null : pre; if (sc.Edit is null) { if (sc.Before is { } bf) left = _comp.Draw(bf, a, b, cw, ch, false, out _); } else if (!sc.Raw) { if (sc.EditClip) { if (a is not null) left = _comp.Dressed(sc, a, true, cw); } else if (pre is not null) left = _comp.Dressed(sc, pre, false, cw); }
        _comp.Present(sc, t, left ?? (sc.EditClip ? a : null), w, h); _comp.Give(t); if (left is not null) _comp.Give(left); LastMs = sw.Elapsed.TotalMilliseconds; Draws++; if (Shoot is { } sf) { Shoot = null; System.IO.File.WriteAllBytes(sf, Gl.ReadWindow(w, h)); } Gl.SwapBuffers(c.Dc);
    }
    Gl.Tex? Tex(int i) => i >= 0 && _s[i].Has ? _s[i].T : null;
    /// <summary>The finished picture at full size, exactly as a render would have it. Top row first, four bytes per pixel.</summary>
    public (byte[] rgba, int w, int h)? Grab(Scene s, int max = 0) { (byte[], int, int)? o = null; Do(() => { var (w, h) = s.Out; if (max > 0 && Math.Max(w, h) > max) { double k = (double)max / Math.Max(w, h); (w, h) = (Math.Max(2, (int)(w * k)), Math.Max(2, (int)(h * k))); } var t = _comp.Draw(s, Tex(s.DeckA), Tex(s.DeckB), w, h, false, out _); o = (t.Read(), w, h); _comp.Give(t); }); return o; }
    public void Dispose() { _dead = true; _go.Set(); _t.Join(3000); }
}
