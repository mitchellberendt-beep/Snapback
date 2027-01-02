using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Snapback;

public static class Log
{
    static readonly object L = new();
    public static void Write(string s)
    {
        try { lock (L) { var f = Paths.In("snapback.log"); if (File.Exists(f) && new FileInfo(f).Length > 2_000_000) File.Delete(f); File.AppendAllText(f, $"{DateTime.Now:s}  {s}\n"); } } catch { }
    }
}

public static class Paths
{
    /// <summary>Settings, history and caches sit next to the app, in "Snapback\data".</summary>
    public static readonly string Data = Init();
    static string Init()
    {
        var over = Environment.GetEnvironmentVariable("SNAPBACK_DATA");
        var d = over ?? System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "data"));
        try { Directory.CreateDirectory(d); } catch { d = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Snapback"); Directory.CreateDirectory(d); }
        return d;
    }
    public static string In(string f) => System.IO.Path.Combine(Data, f);
    public static string Dir(string f) { var p = In(f); Directory.CreateDirectory(p); return p; }
    static readonly HashSet<string> V = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".mov", ".avi", ".webm", ".flv", ".m4v", ".ts", ".wmv", ".mpg", ".mpeg", ".m2ts" };
    static readonly HashSet<string> A = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma" };
    public static bool IsVideo(string p) => V.Contains(System.IO.Path.GetExtension(p));
    public static bool IsAudio(string p) => A.Contains(System.IO.Path.GetExtension(p));
    public static IEnumerable<string> VideoExtensions => V; public static string Kinds(bool audio, bool video) => string.Join(";", (audio ? A : []).Concat(video ? V : []).Select(x => "*" + x));
    /// <summary>A path that does not exist yet: "name.ext", "name (2).ext", ...</summary>
    public static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var d = System.IO.Path.GetDirectoryName(path)!; var n = System.IO.Path.GetFileNameWithoutExtension(path); var e = System.IO.Path.GetExtension(path);
        for (int i = 2; ; i++) { var p = System.IO.Path.Combine(d, $"{n} ({i}){e}"); if (!File.Exists(p)) return p; }
    }
    public static string SafeName(string s) { foreach (var c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s.Trim().TrimEnd('.'); }
    public static string Key(string path)
    {
        var fi = new FileInfo(path);
        // Keyed on size and creation time, not the name, so caches survive renames and moves.
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{fi.Length}|{fi.CreationTimeUtc.Ticks}|{fi.LastWriteTimeUtc.Ticks}")))[..20];
    }
}

public static class FF
{
    public static readonly string? Ffmpeg = Find("ffmpeg.exe"), Ffprobe = Find("ffprobe.exe");
    static readonly ConcurrentDictionary<int, Process> Running = new();

    static string? Find(string exe)
    {
        var local = Path.Combine(AppContext.BaseDirectory, exe);
        if (File.Exists(local)) return local;
        // Chocolatey puts a small launcher on PATH; go to the real program so it can be cancelled cleanly.
        try
        {
            var lib = @"C:\ProgramData\chocolatey\lib";
            foreach (var d in Directory.Exists(lib) ? Directory.GetDirectories(lib, "ffmpeg*") : [])
                if (Directory.EnumerateFiles(d, exe, SearchOption.AllDirectories).FirstOrDefault() is { } f) return f;
        }
        catch { }
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Where(p => p.Length > 0).Select(p => { try { return Path.Combine(p.Trim('"'), exe); } catch { return ""; } }).FirstOrDefault(File.Exists);
    }

    public static Process Start(string exe, IEnumerable<string> args, ProcessPriorityClass prio = ProcessPriorityClass.BelowNormal, bool keepIn = false)
    {
        var si = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in args) si.ArgumentList.Add(a);
        var p = Process.Start(si)!;
        try { p.PriorityClass = prio; } catch { }
        if (!keepIn) p.StandardInput.Close();
        Running[p.Id] = p;
        return p;
    }
    public static void Done(Process p) { Running.TryRemove(p.Id, out _); p.Dispose(); }
    public static void KillAll() { foreach (var p in Running.Values) try { p.Kill(true); } catch { } }

    public static async Task<(int code, byte[] stdout, string stderr)> Run(string exe, IEnumerable<string> args, CancellationToken ct = default, ProcessPriorityClass prio = ProcessPriorityClass.BelowNormal)
    {
        var p = Start(exe, args, prio);
        try
        {
            using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
            var ms = new MemoryStream(); var err = p.StandardError.ReadToEndAsync();
            await p.StandardOutput.BaseStream.CopyToAsync(ms).ConfigureAwait(false);
            var e = await err.ConfigureAwait(false); await p.WaitForExitAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return (p.ExitCode, ms.ToArray(), e);
        }
        finally { Done(p); }
    }
}

public sealed record MediaInfo(string Path, double Duration, int Width, int Height, double Fps, int AudioTracks, long BitRate, string VideoCodec, string Matrix = "")
{
    public bool HasVideo => Width > 0;
    /// <summary>How to read the colours. Files that do not say are treated the way video players treat them.</summary>
    public string InMatrix => Matrix switch { "bt709" => "bt709", "smpte170m" or "bt470bg" => "bt601", "bt2020nc" => "bt2020", "smpte240m" => "smpte240m", "fcc" => "fcc", _ => Width >= 1280 || Height > 576 ? "bt709" : "bt601" };
    static readonly ConcurrentDictionary<string, MediaInfo> Cache = new(StringComparer.OrdinalIgnoreCase);
    public static MediaInfo? Cached(string path) => Cache.GetValueOrDefault(path);
    public static void Forget(string path) => Cache.TryRemove(path, out _); public static void Moved(string from, string to) { if (Cache.TryRemove(from, out var m)) Cache[to] = m with { Path = to }; }

    public static async Task<MediaInfo> Probe(string path)
    {
        if (Cache.TryGetValue(path, out var c)) return c;
        if (FF.Ffprobe is null) throw new InvalidOperationException("FFmpeg was not found on this PC.");
        var r = await FF.Run(FF.Ffprobe, ["-v", "error", "-show_entries", "format=duration,bit_rate:stream=codec_type,codec_name,width,height,color_space,avg_frame_rate,r_frame_rate,duration:stream_disposition=attached_pic", "-of", "json", path], prio: ProcessPriorityClass.Normal).ConfigureAwait(false);
        if (r.code != 0) throw new InvalidOperationException("This file could not be read: " + r.stderr.Trim());
        using var doc = JsonDocument.Parse(r.stdout);
        var root = doc.RootElement; int w = 0, h = 0, a = 0; double fps = 60, dur = 0; string vc = "", mx = "";
        if (root.TryGetProperty("format", out var f) && f.TryGetProperty("duration", out var d)) dur = D(d.GetString());
        long br = f.TryGetProperty("bit_rate", out var b) && long.TryParse(b.GetString(), out var bl) ? bl : 0;
        foreach (var s in root.GetProperty("streams").EnumerateArray())
        {
            var t = s.GetProperty("codec_type").GetString();
            if (t == "audio") a++;
            else if (t == "video" && w == 0 && !(s.TryGetProperty("disposition", out var dp) && dp.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1))
            {
                w = s.GetProperty("width").GetInt32(); h = s.GetProperty("height").GetInt32(); vc = s.GetProperty("codec_name").GetString() ?? ""; if (s.TryGetProperty("color_space", out var cs)) mx = cs.GetString() ?? "";
                fps = Rate(s.GetProperty("avg_frame_rate").GetString()); if (fps < 1 || fps > 400) fps = Rate(s.GetProperty("r_frame_rate").GetString()); if (fps < 1 || fps > 400) fps = 60;
            }
        }
        return Cache[path] = new MediaInfo(path, dur, w, h, fps, a, br, vc, mx);
    }
    static double D(string? s) => double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
    static double Rate(string? s) { var p = (s ?? "").Split('/'); return p.Length == 2 && D(p[1]) > 0 ? D(p[0]) / D(p[1]) : D(s); }
}

/// <summary>Small preview pictures. Newest request first, one at a time, so the hard drive stays free for playback.</summary>
public static class Thumbs
{
    sealed record Job(string Path, double T, string File, TaskCompletionSource<BitmapSource?> Tcs);
    static readonly ConcurrentDictionary<string, BitmapSource> Mem = new();
    static readonly Dictionary<string, Job> Pending = new();
    static readonly List<Job> Stack = new();
    static readonly SemaphoreSlim Signal = new(0);
    static Thumbs() { for (int i = 0; i < 2; i++) _ = Task.Run(Worker); }

    static string? KeyFor(string path, double t) { try { return Paths.Key(path) + "_" + (long)Math.Round(t * 1000); } catch { return null; } }
    public static BitmapSource? TryGet(string cacheKey, double t) => Mem.GetValueOrDefault(cacheKey + "_" + (long)Math.Round(t * 1000));

    public static Task<BitmapSource?> Get(string path, double t)
    {
        var k = KeyFor(path, t); if (k is null || FF.Ffmpeg is null) return Task.FromResult<BitmapSource?>(null);
        if (Mem.TryGetValue(k, out var b)) return Task.FromResult<BitmapSource?>(b);
        lock (Stack)
        {
            if (Pending.TryGetValue(k, out var j)) { Stack.Remove(j); Stack.Add(j); return j.Tcs.Task; }
            j = new Job(path, t, k, new(TaskCreationOptions.RunContinuationsAsynchronously)); Pending[k] = j; Stack.Add(j);
            if (Stack.Count > 400) { var old = Stack[0]; Stack.RemoveAt(0); Pending.Remove(old.File); old.Tcs.TrySetResult(null); }
            Signal.Release(); return j.Tcs.Task;
        }
    }
    static async Task Worker()
    {
        var dir = Paths.Dir(@"cache\thumbs");
        while (true)
        {
            await Signal.WaitAsync(); Job j;
            lock (Stack) { if (Stack.Count == 0) continue; j = Stack[^1]; Stack.RemoveAt(Stack.Count - 1); }
            BitmapSource? bmp = null;
            try
            {
                var file = Path.Combine(dir, j.File + ".jpg");
                byte[]? data = File.Exists(file) ? await File.ReadAllBytesAsync(file) : null;
                if (data is null)
                {
                    using var cts = new CancellationTokenSource(15000);
                    var r = await FF.Run(FF.Ffmpeg!, ["-v", "error", "-threads", "4", "-ss", Mpv.N(Math.Max(0, j.T)), "-i", j.Path, "-an", "-sn", "-frames:v", "1", "-vf", "scale=-2:108:flags=fast_bilinear", "-q:v", "4", "-f", "mjpeg", "-"], cts.Token, ProcessPriorityClass.Idle);
                    if (r.stdout.Length > 200) { data = r.stdout; await File.WriteAllBytesAsync(file, data); }
                }
                if (data is not null)
                {
                    var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = new MemoryStream(data); bi.EndInit(); bi.Freeze();
                    bmp = bi; if (Mem.Count > 4000) Mem.Clear(); Mem[j.File] = bmp;
                }
            }
            catch (Exception ex) { Log.Write("thumb: " + ex.Message); }
            lock (Stack) Pending.Remove(j.File);
            j.Tcs.TrySetResult(bmp);
        }
    }
}

/// <summary>Loudness peaks for drawing waveforms: 200 per second for every audio track of a file.</summary>
public sealed class Wave
{
    public const int Rate = 200, Coarse = 16;
    public byte[][] Peaks = [], Mip = [];
    static readonly ConcurrentDictionary<string, Task<Wave?>> Cache = new();
    static readonly SemaphoreSlim Gate = new(1);

    public static Task<Wave?> Get(string path, int tracks)
    {
        string k; try { k = Paths.Key(path); } catch { return Task.FromResult<Wave?>(null); }
        return Cache.GetOrAdd(k, _ => Task.Run(() => Load(path, k, tracks)));
    }
    /// <summary>Loudest peak (0..1) between two times.</summary>
    public double Max(int track, double t0, double t1)
    {
        if (track >= Peaks.Length) return 0;
        int a = (int)(t0 * Rate), b = Math.Max(a + 1, (int)(t1 * Rate)); var src = Peaks[track];
        if (b - a > Coarse * 4) { a /= Coarse; b /= Coarse; src = Mip[track]; }
        a = Math.Clamp(a, 0, src.Length); b = Math.Clamp(b, 0, src.Length); int m = 0;
        for (int i = a; i < b; i++) if (src[i] > m) m = src[i];
        return m / 255.0;
    }
    static async Task<Wave?> Load(string path, string key, int n)
    {
        if (n == 0 || FF.Ffmpeg is null) return null;
        var file = Path.Combine(Paths.Dir(@"cache\waves"), key + ".pk");
        try
        {
            if (File.Exists(file))
            {
                using var br = new BinaryReader(File.OpenRead(file)); int c = br.ReadInt32(), len = br.ReadInt32();
                var pk = new byte[c][]; for (int i = 0; i < c; i++) pk[i] = br.ReadBytes(len); if (c == n) return Make(pk);
            }
        }
        catch { }
        await Gate.WaitAsync();
        try
        {
            const int sr = 8000, per = sr / Rate; var sb = new StringBuilder();
            for (int i = 0; i < n; i++) sb.Append($"[0:a:{i}]aresample={sr},aformat=channel_layouts=mono:sample_fmts=s16[a{i}];");
            if (n > 1) { for (int i = 0; i < n; i++) sb.Append($"[a{i}]"); sb.Append($"amerge=inputs={n}[o]"); } else sb.Append("[a0]anull[o]");
            var p = FF.Start(FF.Ffmpeg, ["-v", "error", "-i", path, "-filter_complex", sb.ToString(), "-map", "[o]", "-f", "s16le", "-"], ProcessPriorityClass.Idle);
            var lists = Enumerable.Range(0, n).Select(_ => new List<byte>(20000)).ToArray();
            try
            {
                var err = p.StandardError.ReadToEndAsync(); var s = p.StandardOutput.BaseStream; int block = per * n * 2; var buf = new byte[block];
                while (true)
                {
                    int got = await s.ReadAtLeastAsync(buf, block, false); if (got < n * 2) break; int frames = got / (n * 2);
                    for (int c = 0; c < n; c++) { int m = 0; for (int f = 0; f < frames; f++) { int v = Math.Abs((int)BitConverter.ToInt16(buf, (f * n + c) * 2)); if (v > m) m = v; } lists[c].Add((byte)Math.Min(255, m >> 7)); }
                    if (got < block) break;
                }
                var e = await err; await p.WaitForExitAsync(); if (p.ExitCode != 0) { Log.Write("wave: " + e); if (lists[0].Count == 0) { Cache.TryRemove(key, out _); return null; } }
            }
            finally { FF.Done(p); }
            var peaks = lists.Select(l => l.ToArray()).ToArray();
            try { using var bw = new BinaryWriter(File.Create(file)); bw.Write(n); bw.Write(peaks[0].Length); foreach (var a in peaks) bw.Write(a); } catch { }
            return Make(peaks);
        }
        finally { Gate.Release(); }
    }
    static Wave Make(byte[][] p) => new() { Peaks = p, Mip = p.Select(a => { var m = new byte[(a.Length + Coarse - 1) / Coarse]; for (int i = 0; i < a.Length; i++) if (a[i] > m[i / Coarse]) m[i / Coarse] = a[i]; return m; }).ToArray() };
}
