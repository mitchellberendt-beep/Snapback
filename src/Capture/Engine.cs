using System.IO;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.RegularExpressions;
namespace Snapback.Capture;

/// <summary>What one run of the engine should do.</summary>
public sealed class Job { public List<string> Tracks = []; public Quality Quality = new(); public Coder Coder = null!; public int HoldSecs = 60; public long LimitBytes = 2_000_000_000; }
/// <summary>A recording that is being written, so it can still be put together if Snapback or the PC stops halfway.</summary>
public sealed class Parts { public string At { get; set; } = ""; public string Folder { get; set; } = ""; public string Name { get; set; } = ""; public string Codec { get; set; } = ""; public List<string> Tracks { get; set; } = []; public string Picture => At + ".picture.part"; public string Sound => At + ".sound.part"; }

/// <summary>
/// One running stream from FFmpeg, kept in memory in pieces that can each start a clip, with a fixed limit. While recording it also goes to a file.
/// </summary>
sealed class Ring(double hold, long limit, bool video)
{
    double secs = hold; public double Keep { set { lock (_k) secs = value; } }
    sealed class Piece { public double Pts; public MemoryStream Data = null!; }
    readonly Stack<MemoryStream> _spare = new(); int _lent; MemoryStream Fresh() { if (!_spare.TryPop(out var m)) return new(1 << 20); m.SetLength(0); return m; }
    readonly LinkedList<Piece> _l = new(); readonly Lock _k = new(); byte[]? _pat, _pmt; int _pid = -1; long _wrap, _raw = -1; FileStream? _rec; bool _recWait; double _recFrom;
    public double Last { get; private set; } public long Held { get; private set; } public double Secs { get { lock (_k) return _l.First is { } f ? Last - f.Value.Pts : 0; } } public double RecSecs { get { lock (_k) return _rec is null || _recWait ? 0 : Last - _recFrom; } }
    public void Read(Stream f)
    {
        var b = new byte[188 * 1000]; int have = 0; while (true) { int k = f.Read(b, have, b.Length - have); if (k <= 0) return; have += k; int whole = have / 188 * 188; lock (_k) for (int i = 0; i < whole; i += 188) Packet(b.AsSpan(i, 188)); Buffer.BlockCopy(b, whole, b, 0, have - whole); have -= whole; }
    }
    void Packet(Span<byte> p)
    {
        int pid = (p[1] & 31) << 8 | p[2]; bool start = (p[1] & 64) != 0; if (pid == 0) _pat = p.ToArray(); else if (start && _pat is not null && pid == ((_pat[15] & 31) << 8 | _pat[16])) { _pmt = p.ToArray(); if (_pid < 0) { int q = 17 + ((p[15] & 15) << 8 | p[16]); _pid = (p[q + 1] & 31) << 8 | p[q + 2]; } }
        if (pid == _pid && start)
        {
            int o = 4; bool key = !video; if ((p[3] & 32) != 0) { key |= p[4] > 0 && (p[5] & 64) != 0; o = 5 + p[4]; } long pts = (long)(p[o + 9] >> 1 & 7) << 30 | (long)p[o + 10] << 22 | (long)(p[o + 11] >> 1) << 15 | (long)p[o + 12] << 7 | (long)p[o + 13] >> 1;
            if (_raw >= 0 && pts < _raw - (1L << 32)) _wrap += 1L << 33; _raw = pts; Last = (pts + _wrap) / 90000.0; if (!video && _l.Last is { } z && Last - z.Value.Pts < 0.5) key = false;
            if (key) { _l.AddLast(new Piece { Pts = Last, Data = Fresh() }); while (_l.Count > 1 && (Last - _l.First!.Next!.Value.Pts >= secs || Held > limit)) { Held -= _l.First.Value.Data.Length; if (_lent == 0 && _spare.Count < 4) _spare.Push(_l.First.Value.Data); _l.RemoveFirst(); } if (_rec is not null && _recWait && _pat is not null && _pmt is not null) { _recWait = false; _recFrom = Last; _rec.Write(_pat); _rec.Write(_pmt); } }
        }
        if (_l.Last is { } g) { g.Value.Data.Write(p); Held += 188; } if (_rec is not null && !_recWait) _rec.Write(p);
    }
    /// <summary>What is held from a moment on, ready to be written out, and when it starts.</summary>
    public (List<ArraySegment<byte>> parts, double from) Copy(double from) { lock (_k) { if (_pat is null || _pmt is null || _l.Count == 0) throw new InvalidOperationException("Nothing captured yet."); var l = _l.ToList(); int a = Math.Max(0, l.FindLastIndex(x => x.Pts <= from)); _lent++; return ([_pat, _pmt, .. l.Skip(a).Select(x => new ArraySegment<byte>(x.Data.GetBuffer(), 0, (int)x.Data.Length))], l[a].Pts); } }
    public void Done() { lock (_k) _lent--; }
    public void Record(string file) { lock (_k) { _rec = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 20); _recWait = true; } }
    public double End() { lock (_k) { _rec?.Dispose(); _rec = null; return _recFrom; } }
    public void Clear() { lock (_k) { _rec?.Dispose(); _rec = null; _l.Clear(); _spare.Clear(); Held = 0; } }
}

/// <summary>
/// One FFmpeg captures the window and encodes it on the graphics card, a second one encodes the sound. They run apart because FFmpeg holds
/// the picture back whenever sound in the same run arrives a little later. Both count from the first frame, so they fit together when saved.
/// </summary>
public sealed class Engine : IDisposable
{
    public static string Ff = "ffmpeg.exe";
    const double Lead = 1; readonly Job _s; readonly int _n; readonly Process _v; Process? _a; readonly Dictionary<string, (Source s, int track)> _src = []; readonly Lock _sl = new(); volatile bool _stop; public readonly List<string> Log = []; long _t0, _best = long.MaxValue; readonly ManualResetEventSlim _known = new(); readonly Ring _pic, _snd; Parts? _rec;
    public long T0 => _t0; public bool Ready => _t0 != 0 && _snd.Last > 0; public bool Running { get; private set; } = true; public string Problem { get; private set; } = ""; public string Size { get; private set; } = ""; public long Frames, Gaps; public double LongestGapMs; long _lastPts; public double AudioBehindMs; public readonly float[] Peaks = new float[32];
    public long Held => _pic.Held + _snd.Held; public double HeldSecs => _pic.Secs; public bool Recording => _rec is not null; public Parts? Unfinished => _rec; public List<string> Tracks => _s.Tracks; public double RecSecs => _pic.RecSecs; public int[] Pids => _a is null ? [_v.Id] : [_v.Id, _a.Id]; public List<(string key, Source s, int track)> Sources { get { lock (_sl) return [.. _src.Select(x => (x.Key, x.Value.s, x.Value.track))]; } }

    public Engine(Job s, Win.App w)
    {
        var q = s.Quality; string size = "width=-2:height=-2"; if (q.Height > 0 && q.Height != w.H) size = $"width={(int)Math.Round(w.W * (double)q.Height / w.H / 2) * 2}:height={q.Height}:scale_mode={(q.Height > w.H ? "bicubic" : "bilinear")}"; _s = s; _n = s.Tracks.Count + 1; _pic = new(s.HoldSecs, s.LimitBytes, true); _snd = new(s.HoldSecs + 5, 600_000_000, false);
        _v = Start($"{s.Coder.Init} -filter_complex gfxcapture=hwnd={w.Hwnd}:max_framerate=1000:{size}:resize_mode=scale_aspect,showinfo=checksum=0{s.Coder.Chain}[v] -map [v] -fps_mode:v cfr -r:v {q.Fps} {s.Coder.Args(q, q.Level, q.MaxMbps)} {Out}"); // 1000 takes every picture Windows shows and keeps the nearest. Asking for just 60 missed some whenever the screen followed the game's own speed
        new Thread(Says) { IsBackground = true }.Start(); new Thread(() => Go(() => _pic.Read(_v.StandardOutput.BaseStream))) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start(); new Thread(() => Go(Mixes)) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
    }
    static string Out => $"-output_ts_offset {Lead} -avoid_negative_ts disabled -f mpegts -mpegts_flags +pat_pmt_at_frames -muxdelay 0 -muxpreload 0 -flush_packets 1 pipe:1";
    static Process Start(string a) { var p = Process.Start(new ProcessStartInfo(Ff, "-hide_banner -nostats -loglevel info " + a) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!; try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { } return p; }
    void Go(Action a) { try { a(); } catch (IOException) { } catch (Exception e) { if (!_stop) Problem = e.Message; } }
    void Note(string l) { lock (Log) { Log.Add(l); if (Log.Count > 400) Log.RemoveAt(0); } }

    /// <summary>FFmpeg counts from the first frame without saying when that was. Each frame it reports can only arrive late, so the earliest arrival shows the true start.</summary>
    void Says()
    {
        var rx = new Regex(@"n:\s*(\d+) pts:\s*(-?\d+) "); int n = 0; while (_v.StandardError.ReadLine() is { } l)
        {
            long now = Win.Now; if (l.Contains("showinfo")) { if (rx.Match(l) is { Success: true } m) { Frames++; long ps = long.Parse(m.Groups[2].Value); if (_lastPts > 0 && ps - _lastPts > 300_000) { Gaps++; LongestGapMs = Math.Max(LongestGapMs, (ps - _lastPts) / 1e4); } _lastPts = ps; if (n < 120) { _best = Math.Min(_best, now - long.Parse(m.Groups[2].Value)); if (++n == 120) _known.Set(); } } continue; }
            if (Regex.Match(l, @"Video: (?:hevc|h264).*?(\d{3,5}x\d{3,5})") is { Success: true } z) Size = z.Groups[1].Value; Note(l);
        }
        Running = false; _known.Set(); if (!_stop && Problem == "") Problem = "The window closed or the capture stopped.";
    }

    /// <summary>Say which programs and devices belong to which track right now. New ones start, missing ones stop, and the tracks themselves never change length.</summary>
    public void SetSources(IEnumerable<(string key, int track, Func<(IAudioClient?, int, string)> open)> want)
    {
        if (_t0 == 0 || _stop) return; lock (_sl)
        {
            var w = want.DistinctBy(x => x.key).ToDictionary(x => x.key); foreach (var k in _src.Keys.Where(k => !w.ContainsKey(k)).ToList()) { _src[k].s.Stop(); _src.Remove(k); }
            foreach (var x in w.Values) if (_src.TryGetValue(x.key, out var o)) { if (o.track != x.track) _src[x.key] = (o.s, x.track); } else _src[x.key] = (new Source(x.key, _t0, x.open), x.track);
        }
    }
    void Mixes()
    {
        _known.Wait(3000); if (_stop) return; if (_best == long.MaxValue) { if (Problem == "") Problem = "No picture arrived from that window."; return; } _t0 = _best;
        _a = Start($"-f f32le -ar 48000 -ac {_n * 2} -probesize 32 -analyzeduration 0 -i pipe:0 -filter_complex \"[0:a]asplit={_n}" + string.Concat(Enumerable.Range(0, _n).Select(i => $"[a{i}]")) + ";" + string.Join(";", Enumerable.Range(0, _n).Select(i => $"[a{i}]pan=stereo|c0=c{i * 2}|c1=c{i * 2 + 1}[m{i}]")) + "\" " + string.Concat(Enumerable.Range(0, _n).Select(i => $"-map [m{i}] ")) + $"-c:a aac -b:a 320k {Out}");
        new Thread(() => Go(() => _snd.Read(_a.StandardOutput.BaseStream))) { IsBackground = true }.Start(); new Thread(() => { while (_a.StandardError.ReadLine() is { } l) Note(l); }) { IsBackground = true }.Start();
        var to = _a.StandardInput.BaseStream; long done = 0; const int N = 480; int ch = _n * 2; var mix = new float[N * ch]; var one = new float[N * 2]; var bytes = new byte[mix.Length * 4];
        while (!_stop)
        {
            long now = (long)((Int128)(Win.Now - _t0) * Source.Hz / 10_000_000) - Source.Hz / 5; if (now - done < N) { Thread.Sleep(4); continue; } AudioBehindMs = (now - done) / 48.0; Array.Clear(mix);
            lock (_sl) foreach (var (s, t) in _src.Values) { s.Take(done, N, one); int c = (t + 1) * 2; for (int i = 0; i < N; i++) { float a = one[i * 2], b = one[i * 2 + 1]; mix[i * ch + c] += a; mix[i * ch + c + 1] += b; mix[i * ch] += a; mix[i * ch + 1] += b; } }
            for (int i = 0; i < mix.Length; i++) { float v = Math.Clamp(mix[i], -1, 1); mix[i] = v; int t = i % ch / 2; Peaks[t] = Math.Max(Math.Abs(v), i < ch ? Peaks[t] * 0.9f : Peaks[t]); }
            Buffer.BlockCopy(mix, 0, bytes, 0, bytes.Length); to.Write(bytes); done += N;
        }
    }


    /// <summary>How much to keep. It can change while it runs.</summary>
    public int Hold { set { _pic.Keep = value; _snd.Keep = value + 5; } }
    /// <summary>Wait until everything up to this very moment has come through both encoders.</summary>
    async Task Catch() { double until = (Win.Now - _t0) / 1e7 + Lead; for (int i = 0; i < 40 && Running && (_pic.Last < until || _snd.Last < until); i++) await Task.Delay(50).ConfigureAwait(false); }
    static async Task Feed(Stream o, List<ArraySegment<byte>> l) { foreach (var p in l) await o.WriteAsync(p).ConfigureAwait(false); }
    static async Task Feed(Stream o, string f) { await using var i = File.OpenRead(f); await i.CopyToAsync(o, 1 << 20).ConfigureAwait(false); }
    /// <summary>Save the last so many seconds, up to this moment. Less is saved when less has been held.</summary>
    public async Task<string> SaveReplay(string folder, string name, int secs)
    {
        await Catch().ConfigureAwait(false); var (v, at) = _pic.Copy(_pic.Last - secs); try { var (a, _) = _snd.Copy(at); try { return await Wrap(folder, name, _s.Coder.Codec, _s.Tracks, at, o => Feed(o, v), o => Feed(o, a)).ConfigureAwait(false); } finally { _snd.Done(); } } finally { _pic.Done(); }
    }
    public void StartRecording(string folder, string name)
    {
        if (_rec is not null) return; Directory.CreateDirectory(folder); var p = new Parts { At = Path.Combine(folder, $"Recording in progress {DateTime.Now:yyyy-MM-dd HH.mm.ss}"), Folder = folder, Name = name, Codec = _s.Coder.Codec, Tracks = _s.Tracks }; _snd.Record(p.Sound); _pic.Record(p.Picture); _rec = p;
    }
    public async Task<string> StopRecording()
    {
        if (_rec is not { } p) throw new InvalidOperationException("Not recording."); await Catch().ConfigureAwait(false); double at = _pic.End(); _snd.End(); _rec = null; return await Finish(p, at).ConfigureAwait(false);
    }
    static async Task<string> Finish(Parts p, double at) { var r = await Wrap(p.Folder, p.Name, p.Codec, p.Tracks, at, o => Feed(o, p.Picture), o => Feed(o, p.Sound)).ConfigureAwait(false); File.Delete(p.Picture); File.Delete(p.Sound); return r; }
    /// <summary>Put a recording together that was cut off, for example by a power cut. Null when there is nothing left to save.</summary>
    public static async Task<string?> Recover(Parts p)
    {
        if (!File.Exists(p.Picture) || !File.Exists(p.Sound)) return null; if (new FileInfo(p.Picture).Length < 200_000) { File.Delete(p.Picture); File.Delete(p.Sound); return null; }
        double at; using (var f = File.OpenRead(p.Picture)) { var r = new Ring(1, 1 << 30, true); var b = new byte[188 * 4000]; int n = f.ReadAtLeast(b, b.Length, false); r.Read(new MemoryStream(b, 0, n / 188 * 188)); at = r.Copy(0).from; } return await Finish(p, at).ConfigureAwait(false);
    }
    /// <summary>Put picture and sound in an ordinary MP4. Nothing is encoded again. It only gets its real name once it is complete, so nobody opens half a clip.</summary>
    static async Task<string> Wrap(string folder, string name, string codec, List<string> tracks, double at, Func<Stream, Task> pic, Func<Stream, Task> snd)
    {
        Directory.CreateDirectory(folder); string id = "snapback-" + Guid.NewGuid().ToString("N"), part = Path.Combine(folder, name + "." + id[^6..] + ".part"); string[] n = ["Full Mix", .. tracks]; await using var pipe = new NamedPipeServerStream(id, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 0, 1 << 20);
        var i2 = new ProcessStartInfo(Ff) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true }; void A(params string[] x) { foreach (var y in x) i2.ArgumentList.Add(y); } static string T(double v) => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        A("-hide_banner", "-loglevel", "error", "-copyts", "-fflags", "+discardcorrupt", "-f", "mpegts", "-i", "pipe:0", "-fflags", "+discardcorrupt", "-f", "mpegts", "-i", @"\\.\pipe\" + id, "-map", "0:v", "-map", "1:a", "-c", "copy", "-bsf:a", $"noise=drop='lt(pts*tb\\,{T(at - 0.0213)})'", "-tag:v", codec == "hevc" ? "hvc1" : "avc1", "-output_ts_offset", T(-at), "-movflags", "+faststart"); for (int k = 0; k < n.Length; k++) A($"-metadata:s:a:{k}", "title=" + n[k], $"-metadata:s:a:{k}", "handler_name=" + n[k]); A("-f", "mp4", part);
        try
        {
            using var p = Process.Start(i2)!; var err = p.StandardError.ReadToEndAsync(); async Task One() { try { await pic(p.StandardInput.BaseStream).ConfigureAwait(false); } catch (IOException) { } try { p.StandardInput.Close(); } catch (IOException) { } } async Task Two() { try { await pipe.WaitForConnectionAsync(new CancellationTokenSource(10000).Token).ConfigureAwait(false); await snd(pipe).ConfigureAwait(false); } catch (IOException) { } catch (OperationCanceledException) { } pipe.Dispose(); }
            await Task.WhenAll(One(), Two()).ConfigureAwait(false); await p.WaitForExitAsync().ConfigureAwait(false); var e = (await err.ConfigureAwait(false)).Trim(); if (p.ExitCode != 0) throw new IOException("Couldn't save the clip. " + e.Split('\n')[^1]); if (e != "") Store.Log("clip: " + e);
            var file = Path.Combine(folder, name + ".mp4"); for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, $"{name} ({i}).mp4"); File.Move(part, file); return file;
        }
        catch { try { File.Delete(part); } catch { } throw; }
    }
    public void Dispose() { _stop = true; _known.Set(); lock (_sl) { foreach (var x in _src.Values) x.s.Stop(); _src.Clear(); } foreach (var p in new[] { _v, _a }) if (p is not null) { try { p.Kill(); p.WaitForExit(1000); } catch { } p.Dispose(); } _pic.Clear(); _snd.Clear(); }
}
