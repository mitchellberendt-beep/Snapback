using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;

namespace Snapback;

/// <summary>Renders the timeline frame by frame through the compositor and writes raw pictures for FFmpeg to encode.</summary>
public static class GlRender
{
    /// <summary>One clip's frames, decoded in order a little ahead of time.</summary>
    sealed class Reader : IDisposable
    {
        public readonly int W, H; readonly Process _p; readonly BlockingCollection<byte[]> _q = new(6); readonly ConcurrentBag<byte[]> _spare = []; readonly CancellationTokenSource _stop = new(); readonly Task _t; public Gl.Tex? Y, C, Rgb; int _at = -1; byte[]? _last; readonly Task<string> _err;
        public Reader(Clip c, double fps)
        {
            W = Math.Max(2, c.W / 2 * 2); H = Math.Max(2, c.H / 2 * 2); double len = c.Length; int size = W * H * 3 / 2; var inv = Mpv.N(fps);
            string f = c.Freeze > 0 ? $"trim=end_frame=1,setpts=PTS-STARTPTS,fps={inv}" : Exporter.Paced(c, fps);
            _p = FF.Start(FF.Ffmpeg!, ["-v", "error", "-nostats", "-ss", Mpv.N(Math.Max(0, c.In - 0.0005)), "-t", Mpv.N(c.Freeze > 0 ? 0.5 : c.Out - c.In + 0.05), "-i", c.Path, "-map", "0:v:0", "-an", "-sn", "-vf", $"{f},tpad=stop_mode=clone:stop_duration={(c.Freeze > 0 ? "0" : "0.5")},scale={W}:{H}:flags=bicubic:in_color_matrix={MediaInfo.Probe(c.Path).GetAwaiter().GetResult().InMatrix}:out_color_matrix=bt709:out_range=tv,format=nv12", "-f", "rawvideo", "pipe:1"]);
            _err = _p.StandardError.ReadToEndAsync(); _t = Task.Factory.StartNew(() =>
            {
                try { var s = _p.StandardOutput.BaseStream; while (!_stop.IsCancellationRequested) { if (!_spare.TryTake(out var b)) b = new byte[size]; if (s.ReadAtLeast(b, size, false) < size) break; _q.Add(b, _stop.Token); } } catch (OperationCanceledException) { } catch (IOException) { } finally { _q.CompleteAdding(); }
            }, TaskCreationOptions.LongRunning);
        }
        /// <summary>Move on to a frame. Past the end, the last one is held.</summary>
        public unsafe void To(int n, Comp comp, CancellationToken ct)
        {
            bool moved = false; while (_at < n) { if (!_q.TryTake(out var b, Timeout.Infinite, ct)) break; if (_last is not null) _spare.Add(_last); _last = b; _at++; moved = true; }
            if (_last is null) throw new InvalidOperationException("A clip could not be read: " + (_err.IsCompleted ? _err.Result.Trim().Split('\n')[^1] : "no picture")); if (!moved) { _at = Math.Max(_at, n); return; }
            Y ??= new Gl.Tex(W, H, Gl.R8); C ??= new Gl.Tex(W / 2, H / 2, Gl.RG8); fixed (byte* p = _last) { Y.Upload(p); C.Upload(p + W * H); } if (Rgb is not null) comp.Give(Rgb); Rgb = comp.FromNv12(Y, C);
        }
        public void Free(Comp comp) { if (Rgb is not null) comp.Give(Rgb); Rgb = null; Y?.Dispose(); C?.Dispose(); Y = C = null; Dispose(); }
        public void Dispose() { _stop.Cancel(); try { if (!_p.HasExited) _p.Kill(true); } catch { } try { _t.Wait(2000); } catch { } FF.Done(_p); }
    }

    public static void Run(Project p, int W, int H, double fps, bool vertical, double total, Stream to, CancellationToken ct)
    {
        // Composing at the footage's own size keeps crops as sharp as they can be; the result is scaled once, at the end.
        var full = Exporter.Frame(p, 99999); int cw = full.w, ch = full.h; if (vertical) (cw, ch) = (W, H); else if (W > cw) (cw, ch) = (W, H);
        using var gl = new Gl.Context(0); Gl.Reset(); using var comp = new Comp(); using var yT = new Gl.Tex(W, H, Gl.R8); using var cT = new Gl.Tex(W / 2, H / 2, Gl.RG8); const int Slots = 3; using var back = new Gl.Reader(Slots);
        int n = Math.Max(1, (int)Math.Round(total * fps)), size = W * H * 3 / 2; var open = new Dictionary<int, Reader>(); var starts = Enumerable.Range(0, p.Clips.Count).Select(p.StartOf).ToArray(); var clips = p.Clips.ToArray();
        using var done = new BlockingCollection<byte[]>(4); var spare = new ConcurrentBag<byte[]>(); Exception? bad = null;
        var writer = Task.Factory.StartNew(() => { try { foreach (var b in done.GetConsumingEnumerable()) { to.Write(b, 0, size); spare.Add(b); } to.Flush(); } catch (Exception e) { bad = e; } }, TaskCreationOptions.LongRunning);
        void Out(int slot) { if (!spare.TryTake(out var b)) b = new byte[size]; back.Finish(slot, b); while (!done.TryAdd(b, 200, ct)) if (bad is not null) throw bad; if (bad is not null) throw bad; }
        try
        {
            for (int f = 0; f < n; f++)
            {
                ct.ThrowIfCancellationRequested(); double t = f / fps; var s = Scene.At(p, t + 1e-5, vertical, full);
                // Open files shortly before they are needed and let go of them straight after.
                for (int i = 0; i < clips.Length; i++) { if (clips[i].Gap) continue; bool live = t > starts[i] - 0.75 && t < starts[i] + clips[i].Length + 0.5 / fps; if (live && !open.ContainsKey(i) && open.Count < 6) open[i] = new Reader(clips[i], fps); else if (!live && t > starts[i] && open.Remove(i, out var old)) old.Free(comp); }
                Gl.Tex? Tex(Layer? l) { if (l is null) return null; if (!open.TryGetValue(l.Clip, out var r)) open[l.Clip] = r = new Reader(clips[l.Clip], fps); r.To((int)Math.Round((t - starts[l.Clip]) * fps), comp, ct); return r.Rgb; }
                var a = Tex(s.A); var b = Tex(s.B); var pic = comp.Draw(s, a, b, cw, ch, false, out _); comp.ToNv12(pic, yT, cT); comp.Give(pic); int slot = f % Slots; if (f >= Slots) Out(slot); back.Start(slot, yT, cT);
            }
            for (int f = Math.Max(0, n - Slots); f < n; f++) Out(f % Slots);
        }
        finally { foreach (var r in open.Values) r.Free(comp); done.CompleteAdding(); try { writer.Wait(ct.IsCancellationRequested ? 2000 : 60000); } catch { } }
        if (bad is not null) throw bad;
    }
}
