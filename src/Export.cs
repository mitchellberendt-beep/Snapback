using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Snapback;

public enum Kind { Original, P1440, P1080, Vertical, Mobile, Discord, Mp3, Soundboard, Gif, Lossless }

public sealed class ExportOptions
{
    public Kind Kind; public string Name = "clip"; public string Codec = "h264"; public double? Fps; public int Quality; /* 0 = preset default */ public double DiscordMB = 10; public int AudioK = 256;
    public (double a, double b)? Range;
    /// <summary>"youtube", "tiktok" or "both": one-click renders with their own file names and limits.</summary>
    public string? Preset; /// <summary>Put the result on the clipboard whatever the settings say.</summary>
    public bool CopyAfter; public double Estimate; /// <summary>Choices from the render window. Null for the one-click formats in menus.</summary>
    public RenderSet? Set; public string Folder = "";
    public static ExportOptions For(string preset, string name, (double a, double b)? range) => new() { Preset = preset, Name = name, Range = range, Kind = preset == "tiktok" ? Kind.Vertical : Kind.Original, AudioK = 320 };
}

public sealed class ExportJob : INotifyPropertyChanged
{
    public required Project P; public required ExportOptions O; public string Shown => Caps.Up(Title); public string Title { get; set; } = ""; public string Output { get; set; } = "";
    public CancellationTokenSource Cts = new();
    public string What { get; set; } = ""; public string Folder => Path.GetDirectoryName(Output) ?? ""; public DateTime Added = DateTime.Now; public TimeSpan Took;
    double _progress; string _status = "Waiting"; bool _done, _failed;
    public string Percent => _done ? "✓" : _failed ? "!" : $"{_progress * 100:0}%"; public bool Running => !_done && !_failed; public string Button => Running ? "Cancel" : "Clear";
    void State() { On(nameof(Percent)); On(nameof(Running)); On(nameof(Button)); }
    public double Progress { get => _progress; set { _progress = value; On(nameof(Progress)); On(nameof(Percent)); } }
    public string Status { get => _status; set { _status = value; On(nameof(Status)); } }
    public bool Done { get => _done; set { _done = value; On(nameof(Done)); State(); } }
    public bool Failed { get => _failed; set { _failed = value; On(nameof(Failed)); State(); } }
    public event PropertyChangedEventHandler? PropertyChanged; void On(string n) => PropertyChanged?.Invoke(this, new(n));
}

public static class Exporter
{
    public static readonly ObservableCollection<ExportJob> Jobs = [];
    public static event Action<ExportJob>? Finished; static bool _running; static bool? _nvenc;
    static string N(double v) => Mpv.N(v);
    /// <summary>A clip's frames at its speed. Normally whole frames repeat or drop out; with resampling on they are blended into each other.</summary>
    internal static string Paced(Clip c, double fps)
    {
        if (c.Speed == 1) return $"setpts=PTS-STARTPTS,fps={N(fps)}"; string pace = $"setpts=(PTS-STARTPTS)/{N(c.Speed)}"; if (Settings.Current.NoResample) return $"{pace},fps={N(fps)}";
        double per = c.Speed * c.Fps / fps; return per > 1.2 ? $"tmix=frames={Math.Clamp((int)Math.Round(per), 2, 8)},{pace},fps={N(fps)}" : $"{pace},framerate=fps={N(fps)}:interp_start=0:interp_end=255:scene=100";
    }

    public static string Label(Kind k) => k switch { Kind.Original => "Original quality", Kind.P1440 => "1440p", Kind.P1080 => "1080p", Kind.Vertical => "Vertical 1080×1920", Kind.Mobile => "Mobile 720p", Kind.Discord => "Discord", Kind.Mp3 => "MP3", Kind.Soundboard => "Soundboard MP3", Kind.Gif => "GIF", _ => "Lossless trim" };
    static string Suffix(Kind k) => k switch { Kind.Original => "", Kind.P1440 => "_1440p", Kind.P1080 => "_1080p", Kind.Vertical => "_vertical", Kind.Mobile => "_mobile", Kind.Discord => "_discord", Kind.Soundboard => "_soundboard", Kind.Lossless => "_trim", _ => "" };
    static string Sub(Kind k) => k switch { Kind.Mp3 or Kind.Soundboard => "Audio", Kind.Gif => "Images", _ => "Videos" };
    static string Ext(ExportOptions o, Project p) => o.Kind switch { Kind.Mp3 or Kind.Soundboard => "." + (o.Set?.Format ?? "mp3"), Kind.Gif => ".gif", Kind.Lossless => Path.GetExtension(p.Clips.First(c => !c.Gap).Path), Kind.Original or Kind.Vertical when o.Set is { } s => "." + s.Format, _ => ".mp4" };

    /// <summary>Next free versioned name. Earlier renders are never overwritten.</summary>
    public static string NextPath(ExportOptions o, Project p)
    {
        var dir = o.Folder.Length > 0 ? o.Folder : Path.Combine(Settings.Current.RenderRoot, Sub(o.Kind)); var name = Paths.SafeName(o.Name); if (name.Length == 0) name = "clip";
        for (int v = 1; ; v++)
        {
            var f = Path.Combine(dir, $"{name}{(o.Preset is { } ps ? "_" + ps : Suffix(o.Kind))}_v{v:00}{Ext(o, p)}");
            if (!File.Exists(f) && !Jobs.Any(j => !j.Failed && j.Output.Equals(f, StringComparison.OrdinalIgnoreCase))) return f;
        }
    }

    public static ExportJob Add(Project project, ExportOptions o)
    {
        if (FF.Ffmpeg is null) throw new InvalidOperationException("FFmpeg was not found on this PC, so exporting is not possible.");
        var root = Path.GetPathRoot(o.Folder.Length > 0 ? o.Folder : Settings.Current.RenderRoot)!;
        if (!Directory.Exists(root)) throw new InvalidOperationException($"The {root} drive isn't available, so there is nowhere to save the export. Connect it and try again.");
        var p = o.Range is { } r ? project.Slice(r.a, r.b) : project.ContentStart > 0 ? project.Slice(project.ContentStart, project.Length) : project.Copy(); p.Tidy(); p.FillEnd();
        if (p.Clips.Count == 0 && p.Audio.Count == 0) throw new InvalidOperationException("There is nothing on the timeline to export.");
        foreach (var f in p.Clips.Where(c => !c.Gap).Select(c => c.Path).Concat(p.Audio.Select(a => a.Path)).Distinct()) if (!File.Exists(f)) throw new InvalidOperationException("This file is missing: " + f);
        var job = new ExportJob { P = p, O = o, Output = NextPath(o, p) }; job.Title = Path.GetFileName(job.Output); job.What = Describe(p, o);
        { int at = 0; for (int i = 0; i < Jobs.Count; i++) if (Jobs[i].Running) at = i + 1; Jobs.Insert(at, job); } _ = Pump(); return job;
    }

    /// <summary>Highest frame rate of the clips. 60 when there is only sound.</summary>
    public static double SourceFps(Project p) => Nice(p.Clips.Where(c => !c.Gap).Select(c => c.Fps).DefaultIfEmpty(60).Max());
    public static int ShortSide(Project p) => p.Clips.Where(c => !c.Gap).Select(c => Math.Min(c.W, c.H)).DefaultIfEmpty(1080).Max();
    /// <summary>Picture size for a shape: "" keeps the clip's own, or "wide", "tall" or "square". Framed means the clip has to be fitted into it, the way the TikTok view does.</summary>
    public static (int w, int h, bool framed) Dims(Project p, string shape, int size)
    {
        var (w, h) = Frame(p, size > 0 ? size : 99999); double want = shape switch { "wide" => 16 / 9.0, "tall" => 9 / 16.0, "square" => 1, _ => 0 }; if (want == 0 || Math.Abs((double)w / h / want - 1) < 0.01) return (w, h, false);
        int s = Math.Min(w, h), l = (int)Math.Round(s * 16 / 9.0 / 2) * 2; return shape switch { "wide" => (l, s, true), "tall" => (s, l, true), _ => (s, s, true) };
    }
    /// <summary>Picture size and frame rate of a normal video render. Never more than the clip has.</summary>
    static (int w, int h, double fps) Shape(Project p, ExportOptions o)
    {
        double src = SourceFps(p), want = o.Set is { Fps: > 0 } s ? s.Fps : o.Fps ?? src; if (want < src && Math.Abs(src * 1.001 - Math.Round(src * 1.001)) < 0.01 && Math.Abs(src - Math.Round(src)) > 0.01 && want % 6 == 0) want = Math.Round(want / 1.001, 5); // 59.94 halves to 29.97
        int size = o.Set?.Size ?? 0; var (w, h) = o.Kind == Kind.Vertical ? size == 720 ? (720, 1280) : (1080, 1920) : Frame(p, o.Kind switch { Kind.P1440 => 1440, Kind.P1080 => 1080, Kind.Mobile => 720, _ => size > 0 ? size : 99999 }); if (o.Kind == Kind.Original && o.Set is { Shape.Length: > 0 } z) (w, h, _) = Dims(p, z.Shape, size); return (w, h, Math.Min(want, src));
    }
    public static string Describe(Project p, ExportOptions o, double? length = null)
    {
        var t = Ui.Time(length ?? p.Length); if (o.Set is { } st && o.Kind is Kind.Mp3 or Kind.Soundboard) return $"{(o.Kind == Kind.Mp3 ? "" : "Soundboard ")}{o.Set.Format.ToUpperInvariant()}{(o.Set.Format is "mp3" or "m4a" ? $"  ·  {o.Set.AudioK} kbps" : "")}  ·  {t} long"; var name = o.Preset switch { "youtube" => "YouTube", "tiktok" => "TikTok / Shorts", _ => Label(o.Kind) }; if (o.Kind is Kind.Mp3 or Kind.Soundboard or Kind.Gif or Kind.Discord or Kind.Lossless) return $"{name}  ·  {t} long";
        if (o.Set is not null && o.Preset is null) name = "Video"; var (w, h, fps) = Shape(p, o); var codec = o.Set?.Codec switch { "hevc" => "  ·  HEVC", "av1" => "  ·  AV1", _ => "" }; return $"{name}  ·  {w}×{h}  ·  {fps:0.##} fps{codec}  ·  {t} long";
    }

    static async Task Pump()
    {
        if (_running) return; _running = true;
        try
        {
            while (Jobs.FirstOrDefault(j => !j.Done && !j.Failed) is { } job) // the one that has waited longest
            { if (Jobs.IndexOf(job) > 0) Jobs.Move(Jobs.IndexOf(job), 0);
                try
                {
                    var clock = Stopwatch.StartNew(); job.Status = "Starting"; Directory.CreateDirectory(Path.GetDirectoryName(job.Output)!);
                    await Task.Run(() => RunJob(job)); job.Took = clock.Elapsed; job.Progress = 1; job.Done = true;
                    job.Status = $"Done  ·  {Size(new FileInfo(job.Output).Length)}  ·  took {(job.Took.TotalSeconds < 60 ? $"{Math.Max(1, job.Took.TotalSeconds):0} seconds" : job.Took.ToString(@"m\:ss"))}"; RenderHistory.Add(job); Finished?.Invoke(job);
                }
                catch (OperationCanceledException) { job.Failed = true; job.Status = "Cancelled"; TryDelete(job.Output); }
                catch (Exception e) { job.Failed = true; job.Status = "Failed: " + e.Message; RenderHistory.Add(job, "Didn't finish: " + e.Message); Log.Write("export: " + e); TryDelete(job.Output); }
            }
        }
        finally { _running = false; }
    }
    static void TryDelete(string f) { try { File.Delete(f); } catch { } }
    public static string Size(long b) => b >= 1 << 30 ? $"{b / 1073741824.0:0.00} GB" : b >= 1 << 20 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1024.0:0} KB";

    static async Task<bool> Nvenc()
    {
        if (_nvenc is { } n) return n;
        var r = await FF.Run(FF.Ffmpeg!, ["-v", "error", "-f", "lavfi", "-i", "color=s=640x360:d=0.1", "-c:v", "h264_nvenc", "-f", "null", "-"]);
        _nvenc = r.code == 0; return _nvenc.Value;
    }
    static readonly Dictionary<string, bool> _nv = [];
    /// <summary>Whether this graphics card can make this kind of video. Older ones cannot do AV1.</summary>
    internal static async Task<bool> Nvenc(string codec)
    {
        if (codec == "h264") return await Nvenc(); if (_nv.TryGetValue(codec, out var n)) return n; var r = await FF.Run(FF.Ffmpeg!, ["-v", "error", "-f", "lavfi", "-i", "color=s=640x360:d=0.1", "-c:v", codec + "_nvenc", "-f", "null", "-"]); return _nv[codec] = r.code == 0;
    }

    // ------------------------------------------------------------ filter graph
    /// <param name="W">0 for sound only</param>
    static (List<string> inputs, string graph) Build(Project p, int W, int H, double fps, bool audio, string videoTail = "")
    {
        var inp = new List<string>(); var g = new StringBuilder(); int idx = 0; var cat = new StringBuilder(); bool video = W > 0;
        for (int i = 0; i < p.Clips.Count; i++)
        {
            var c = p.Clips[i]; double len = c.Length;
            if (c.Gap)
            {
                if (video) { g.Append($"color=c=black:s={W}x{H}:r={N(fps)}:d={N(len)},setsar=1,format=yuv420p[v{i}];"); cat.Append($"[v{i}]"); }
                if (audio) { g.Append($"anullsrc=r=48000:cl=stereo,atrim=duration={N(len)}[a{i}];"); cat.Append($"[a{i}]"); }
                continue;
            }
            inp.AddRange(["-ss", N(Math.Max(0, c.In - 0.0005)), "-t", N(c.Freeze > 0 ? 0.5 : c.Out - c.In + 0.05), "-i", c.Path]); int k = idx++;
            if (video)
            {
                g.Append($"[{k}:v:0]");
                if (c.Freeze > 0) g.Append($"trim=end_frame=1,setpts=PTS-STARTPTS,fps={N(fps)},");
                else g.Append(Paced(c, fps) + ",");
                g.Append($"tpad=stop_mode=clone:stop_duration={N(c.Freeze > 0 ? len : 1)},trim=duration={N(len)},setpts=PTS-STARTPTS,");
                g.Append($"scale={W}:{H}:force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,pad={W}:{H}:(ow-iw)/2:(oh-ih)/2:black,setsar=1");
                g.Append($",format=yuv420p[v{i}];"); cat.Append($"[v{i}]");
            }
            if (!audio) continue;
            var tr = c.Freeze > 0 ? [] : p.TracksFor(c.Tracks);
            if (tr.Count == 0) g.Append($"anullsrc=r=48000:cl=stereo,atrim=duration={N(len)}[a{i}];");
            else
            {
                for (int q = 0; q < tr.Count; q++) g.Append($"[{k}:a:{tr[q].index}]volume={N(tr[q].volume)}[t{i}_{q}];");
                for (int q = 0; q < tr.Count; q++) g.Append($"[t{i}_{q}]");
                g.Append(tr.Count > 1 ? $"amix=inputs={tr.Count}:normalize=0," : "anull,");
                g.Append("asetpts=PTS-STARTPTS,"); double s = c.Speed; if (Settings.Current.PitchFollows) { if (s != 1) g.Append($"aresample=48000,asetrate={Math.Round(48000 * s)},"); s = 1; } while (s < 0.5) { g.Append("atempo=0.5,"); s /= 0.5; } if (Math.Abs(s - 1) > 1e-6) g.Append($"atempo={N(s)},");
                g.Append($"aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=duration={N(len)},volume={N(c.Volume)}{Fades(len, c.FadeIn, c.FadeOut)}[a{i}];");
            }
            cat.Append($"[a{i}]");
        }
        if (!video && audio && p.Clips.Count > 0)
        {   // Clips that overlap are crossfaded into one piece first; the pieces are then joined end to end.
            var parts = new List<string>(); for (int i = 0; i < p.Clips.Count; i++) { if (i > 0 && p.Clips[i].Over > 0) { g.Append($"{parts[^1]}[a{i}]acrossfade=d={N(p.Clips[i].Over)}:c1=qsin:c2=qsin[j{i}];"); parts[^1] = $"[j{i}]"; } else parts.Add($"[a{i}]"); }
            g.Append(parts.Count == 1 ? $"{parts[0]}anull[ac];" : $"{string.Concat(parts)}concat=n={parts.Count}:v=0:a=1[ac];");
        }
        else if (p.Clips.Count > 0) g.Append($"{cat}concat=n={p.Clips.Count}:v={(video ? 1 : 0)}:a={(audio ? 1 : 0)}{(video ? "[vc]" : "")}{(audio ? "[ac]" : "")};");
        if (audio)
        {
            var mix = new List<string>(); if (p.Clips.Count > 0) mix.Add("[ac]");
            var sounds = p.Audio.Concat(p.Whooshes()).ToList();
            for (int i = 0; i < sounds.Count; i++)
            {
                var a = sounds[i]; inp.AddRange(["-ss", N(a.In), "-t", N(a.Length), "-i", a.Path]); int k = idx++;
                g.Append($"[{k}:a:0]asetpts=PTS-STARTPTS,aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,volume={N(a.Volume)}{Fades(a.Length, a.FadeIn, a.FadeOut)},adelay={(long)(a.Start * 1000)}:all=1[m{i}];"); mix.Add($"[m{i}]");
            }
            g.Append(string.Concat(mix)); if (mix.Count > 1) g.Append($"amix=inputs={mix.Count}:normalize=0:duration={(p.Clips.Count > 0 ? "first" : "longest")},"); else g.Append("anull,");
            g.Append("alimiter=limit=0.97:level=false[aout]");
        }
        if (video) g.Append((audio ? ";" : "") + $"[vc]{(videoTail.Length > 0 ? videoTail : "null")}[vout]");
        return (inp, g.ToString().TrimEnd(';'));
    }
    static string Fades(double len, double fi, double fo) => (fi > 0 ? $",afade=t=in:d={N(fi)}:curve=tri" : "") + (fo > 0 ? $",afade=t=out:st={N(Math.Max(0, len - fo))}:d={N(fo)}:curve=tri" : "");

    // ------------------------------------------------------------ sizes
    public static (int w, int h) Frame(Project p, int maxH)
    {
        var c = p.Clips.Where(x => !x.Gap && x.W > 0).MaxBy(x => (long)x.W * x.H) ?? new Clip { W = 1920, H = 1080 }; int h = Math.Min(maxH, c.H); if (c.H > c.W) { int w0 = Math.Min(maxH, c.W); return (w0 / 2 * 2, (int)Math.Round((double)c.H * w0 / c.W / 2) * 2); }
        return ((int)Math.Round((double)c.W * h / c.H / 2) * 2, h / 2 * 2);
    }
    /// <summary>With only sound on the timeline a video is black, which is fine for anything but a GIF or an exact copy.</summary>
    public static bool Allowed(Project p, Kind k) => p.Clips.Count == 0 ? p.Audio.Count > 0 && k is not (Kind.Gif or Kind.Lossless) : k switch
    {
        Kind.P1440 => ShortSide(p) >= 1440, Kind.P1080 => ShortSide(p) >= 1080, Kind.Mobile => ShortSide(p) >= 720,
        Kind.Lossless => p.Audio.Count == 0 && p.Plain && p.Clips.Count(c => !c.Gap) == 1 && p.Clips.All(c => c.Gap || c.Freeze == 0), _ => true
    };

    static async Task RunJob(ExportJob j)
    {
        var p = j.P; var o = j.O; var ct = j.Cts.Token; double total = p.Length;
        double srcFps = SourceFps(p); double fps = Math.Min(o.Fps ?? srcFps, srcFps);
        switch (o.Kind)
        {
            case Kind.Lossless:
                {
                    var c = p.Clips.First(x => !x.Gap);
                    await Enc(j, ["-ss", N(c.In), "-t", N(c.Out - c.In), "-i", c.Path, "-map", "0:v:0", "-map", "0:a?", "-c", "copy", "-avoid_negative_ts", "make_zero"], total, 0, 1, ct); return;
                }
            case Kind.Mp3 or Kind.Soundboard when o.Set is { } au:
                {
                    var (i, g) = Build(p, 0, 0, 0, true); string[] enc = [.. au.Format switch { "wav" => new[] { "-c:a", "pcm_s16le", "-rf64", "auto" }, "flac" => ["-c:a", "flac"], "m4a" => ["-c:a", "aac", "-b:a", au.AudioK + "k", "-movflags", "+faststart"], _ => ["-c:a", "libmp3lame", "-b:a", au.AudioK + "k"] }, "-ar", au.Hz.ToString(), "-ac", au.Mono ? "1" : "2"];
                    if (!au.Loud) { await Enc(j, [.. i, "-filter_complex", g, "-map", "[aout]", .. enc], total, 0, 1, ct); return; }
                    var tmp = j.Output + ".tmp.wav"; try { await Enc(j, [.. i, "-filter_complex", g, "-map", "[aout]", "-c:a", "pcm_s24le"], total, 0, 0.6, ct, tmp); double gain = await LoudnessGain(tmp, ct); await Enc(j, ["-i", tmp, "-af", $"volume={N(gain)}dB,alimiter=limit=0.89:level=false:attack=2:release=60", .. enc], total, 0.6, 0.4, ct); } finally { TryDelete(tmp); }
                    return;
                }
            case Kind.Mp3: { var (i, g) = Build(p, 0, 0, 0, true); await Enc(j, [.. i, "-filter_complex", g, "-map", "[aout]", "-c:a", "libmp3lame", "-b:a", "320k"], total, 0, 1, ct); return; }
            case Kind.Soundboard:
                {
                    var (i, g) = Build(p, 0, 0, 0, true); var tmp = j.Output + ".tmp.wav";
                    try
                    {
                        await Enc(j, [.. i, "-filter_complex", g, "-map", "[aout]", "-c:a", "pcm_s24le"], total, 0, 0.6, ct, tmp);
                        double gain = await LoudnessGain(tmp, ct);
                        await Enc(j, ["-i", tmp, "-af", $"volume={N(gain)}dB,alimiter=limit=0.89:level=false:attack=2:release=60", "-c:a", "libmp3lame", "-b:a", "256k"], total, 0.6, 0.4, ct);
                    }
                    finally { TryDelete(tmp); }
                    return;
                }
            case Kind.Gif:
                {
                    int gs = o.Set?.Size is > 0 and var z ? z : 360; var (w, h) = p.Vertical ? (gs / 2 * 2, gs * 16 / 9 / 2 * 2) : Frame(p, gs); double gf = Math.Min(o.Set?.Fps is > 0 and var y ? y : o.Fps ?? 20, 25);
                    await Picture(j, p, w, h, gf, p.Vertical, false, ["-loop", "0"], total, ct, "split[p0][p1];[p0]palettegen=stats_mode=diff[pal];[p1][pal]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle"); return;
                }
            case Kind.Discord: await Discord(j, p, o, total, srcFps, ct); return;
        }
        bool vert = o.Kind == Kind.Vertical || o.Kind == Kind.Original && o.Set is { Shape.Length: > 0 } fr && Dims(p, fr.Shape, fr.Size).framed; (int W, int H, fps) = Shape(p, o);
        if (o.Kind == Kind.Mobile) fps = Math.Min(fps, o.Fps ?? 60);
        int q = o.Quality > 0 ? o.Quality : o.Kind switch { Kind.Original => 17, Kind.P1440 => 20, Kind.P1080 or Kind.Vertical => 20, _ => 28 };
        string max = o.Kind switch { Kind.Original => "120M", Kind.P1440 => "50M", Kind.P1080 or Kind.Vertical => "25M", _ => "5M" };
        if (o.Preset == "youtube") max = "80M"; // several times what YouTube asks for, so its own compression starts from a clean picture
        if (o.Preset == "tiktok") { q = 18; max = Math.Clamp((int)(280 * 8 / Math.Max(1, total)) - 1, 3, 30) + "M"; } if (o.Set is { } st) { await Choice(j, p, st, W, H, fps, vert, max, total, ct); return; } // stays under the phone app's upload limit of about 287 MB
        bool nv = await Nvenc();
        var venc = Video(o.Codec, nv, q, max);
        await Picture(j, p, W, H, fps, vert, true, [.. venc, .. Common(fps), "-c:a", "aac", "-b:a", (o.Kind == Kind.Mobile ? 128 : o.AudioK) + "k"], total, ct);
    }
    /// <summary>A render with everything set in the render window.</summary>
    static async Task Choice(ExportJob j, Project p, RenderSet s, int W, int H, double fps, bool vert, string max, double total, CancellationToken ct)
    {
        if (s.Rate == "size")
        {
            // Aim for the size, look at what came out, and go a little lower if it is over.
            double limit = s.MB * 1e6; var (vk, ak) = SizePlan(total, s); if (vk < 60) throw new InvalidOperationException($"{Ui.Time(total)} of video doesn't fit in {s.MB:0.##} MB. Allow a bigger file, or render a shorter part.");
            for (int attempt = 0; attempt < 5; attempt++) { var x = s.Copy(); x.Rate = "vbr"; x.AudioK = ak; x.Mbps = vk / 1000.0; x.Max = x.Mbps * 1.5; await Choice(j, p, x, W, H, fps, vert, max, total, ct); long got = new FileInfo(j.Output).Length; if (got <= limit) return; vk = Math.Max(40, (int)(vk * limit / got * 0.95)); j.Status = "Shrinking to fit"; }
            throw new InvalidOperationException($"This doesn't fit in {s.MB:0.##} MB at {W}×{H}. Pick a smaller size or frame rate, or allow a bigger file.");
        }
        bool nv = s.Encoder != "cpu" && !(s.Codec == "h264" && Math.Max(W, H) > 4096) && await Nvenc(s.Codec); int q = Math.Clamp(s.Quality, 8, 40); string M(double v) => (int)Math.Round(v * 1000) + "k"; double top = Math.Max(s.Max, s.Mbps); List<string> v;
        string[] rate = s.Rate == "cbr" ? ["-b:v", M(s.Mbps), "-minrate", M(s.Mbps), "-maxrate", M(s.Mbps), "-bufsize", M(s.Mbps)] : ["-b:v", M(s.Mbps), "-maxrate", M(top), "-bufsize", M(top * 2)];
        if (nv)
        {
            v = ["-c:v", s.Codec + "_nvenc", "-preset", s.Speed switch { "fast" => "p2", "best" => "p7", _ => "p5" }, "-tune", "hq"]; if (s.Speed == "best") v.AddRange(["-multipass", "fullres", "-rc-lookahead", "32"]);
            if (s.Rate == "quality") v.AddRange(["-rc", "vbr", "-cq", (s.Codec == "av1" ? q + 8 : q).ToString(), "-b:v", "0", "-maxrate", max, "-bufsize", int.Parse(max.TrimEnd((char)77)) * 2 + "M"]); else if (s.Rate == "cbr") v.AddRange(["-rc", "cbr", "-b:v", M(s.Mbps), "-maxrate", M(s.Mbps), "-bufsize", M(s.Mbps)]); else v.AddRange(["-rc", "vbr", .. rate]);
            v.AddRange(["-spatial-aq", "1", "-temporal-aq", "1"]);
        }
        else if (s.Codec == "av1") v = ["-c:v", "libsvtav1", "-preset", s.Speed switch { "fast" => "10", "best" => "5", _ => "8" }, .. s.Rate == "quality" ? new[] { "-crf", Math.Min(60, q + 10).ToString() } : ["-b:v", M(s.Mbps)]];
        else v = ["-c:v", s.Codec == "hevc" ? "libx265" : "libx264", "-preset", s.Speed switch { "fast" => "veryfast", "best" => "slow", _ => "medium" }, .. s.Rate == "quality" ? new[] { "-crf", q.ToString(), "-maxrate", max, "-bufsize", int.Parse(max.TrimEnd((char)77)) * 2 + "M" } : rate, .. s.Codec == "hevc" ? new[] { "-x265-params", "log-level=error" } : []];
        if (s.Codec == "hevc" && s.Format != "mkv") v.AddRange(["-tag:v", "hvc1"]); var c = Common(fps); if (s.Format == "mkv") c = c[..^2];
        await Picture(j, p, W, H, fps, vert, s.Sound, [.. v, .. c, .. s.Sound ? new[] { "-c:a", "aac", "-b:a", s.AudioK + "k", "-ar", s.Hz.ToString(), "-ac", s.Mono ? "1" : "2" } : []], total, ct);
    }
    /// <summary>Kilobits a second for picture and sound that should land just under a file size.</summary>
    public static (int vk, int ak) SizePlan(double seconds, RenderSet s) { double all = s.MB * 8000 * 0.96 / Math.Max(0.1, seconds); int ak = s.Sound ? Math.Min(s.AudioK, all > 2500 ? 320 : all > 1200 ? 192 : all > 500 ? 128 : 64) : 0; return ((int)Math.Clamp(all - ak, 0, 200000), ak); }
    static double Nice(double f) { foreach (var n in new[] { 24000 / 1001.0, 24, 25, 30000 / 1001.0, 30, 50, 60000 / 1001.0, 60, 120, 144, 240 }) if (Math.Abs(f - n) < 0.05) return Math.Round(n, 5); return Math.Round(f, 3); }
    static string[] Common(double fps) => ["-g", Math.Round(fps * 2).ToString(), "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv", "-movflags", "+faststart"];
    static string[] Video(string codec, bool nv, int q, string max)
    {
        string buf = (int.Parse(max.TrimEnd('M')) * 2) + "M";
        if (nv) return ["-c:v", codec switch { "hevc" => "hevc_nvenc", "av1" => "av1_nvenc", _ => "h264_nvenc" }, "-preset", "p5", "-tune", "hq", "-rc", "vbr", "-cq", (codec == "av1" ? q + 8 : q).ToString(), "-b:v", "0", "-maxrate", max, "-bufsize", buf, "-spatial-aq", "1", "-temporal-aq", "1", .. codec == "hevc" ? new[] { "-tag:v", "hvc1" } : []];
        return ["-c:v", codec == "hevc" ? "libx265" : "libx264", "-preset", "medium", "-crf", q.ToString(), "-maxrate", max, "-bufsize", buf, .. codec == "hevc" ? new[] { "-tag:v", "hvc1" } : []];
    }

    /// <summary>What a Discord export would look like at a given size, so the user can be warned first.</summary>
    public static (int h, double fps, int vk, int ak) DiscordPlan(double seconds, double mb, double srcFps, int srcH)
    {
        double kbits = mb * 1000 * 1000 * 8 / 1000 * 0.95 / Math.Max(0.1, seconds); int ak = kbits > 1500 ? 128 : kbits > 500 ? 96 : 64; int vk = (int)Math.Min(20000, Math.Max(60, kbits - ak));
        int h = vk > 9000 ? 1080 : vk > 1500 ? 720 : vk > 700 ? 540 : vk > 350 ? 432 : 360; double f = vk > 2200 ? srcFps : Math.Min(30, srcFps); return (Math.Min(h, srcH), f, vk, ak);
    }
    /// <summary>Time a short piece from the middle and scale it up.</summary>
    public static async Task<double> GuessDiscord(Project p, (double a, double b)? range, double len, (int h, double fps, int vk, int ak) plan, CancellationToken ct)
    {
        var s = range is { } r ? p.Slice(r.a, r.b) : p.Copy(); var c = s.Clips.Where(x => !x.Gap && x.Freeze == 0).MaxBy(x => x.Length) ?? throw new InvalidOperationException("nothing to measure"); double take = Math.Min(4, c.Out - c.In); bool nv = await Nvenc();
        async Task<double> Run(double sec) { var w = Stopwatch.StartNew(); var x = await FF.Run(FF.Ffmpeg!, ["-v", "error", "-ss", N(c.In + Math.Max(0, (c.Out - c.In - sec) / 2)), "-t", N(sec), "-i", c.Path, "-an", "-sn", "-vf", $"scale=-2:{plan.h},fps={N(plan.fps)}", .. nv ? new[] { "-c:v", "h264_nvenc", "-preset", "p7", "-tune", "hq", "-multipass", "fullres" } : new[] { "-c:v", "libx264", "-preset", "slow" }, "-b:v", plan.vk + "k", "-f", "null", "-"], ct); ct.ThrowIfCancellationRequested(); if (x.code != 0) throw new InvalidOperationException(x.stderr); return w.Elapsed.TotalSeconds; }
        double small = await Run(0.2), big = await Run(take), per = Math.Max(0.001, (big - small) / Math.Max(0.1, take - 0.2)); return small + per * len * (s.Plain ? 1 : 1.6);
    }
    static async Task Discord(ExportJob j, Project p, ExportOptions o, double total, double srcFps, CancellationToken ct)
    {
        var plan = DiscordPlan(total, o.DiscordMB, srcFps, ShortSide(p)); double limit = o.DiscordMB * 1000 * 1000; int vk = plan.vk; bool nv = await Nvenc();
        var (W, H) = p.Vertical ? (plan.h / 2 * 2, (int)Math.Round(plan.h * 16 / 9.0 / 2) * 2) : Frame(p, plan.h); double fps = Math.Min(o.Set?.Fps is > 0 and var df ? df : o.Fps ?? plan.fps, plan.fps);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            string[] v = nv ? ["-c:v", "h264_nvenc", "-preset", "p7", "-tune", "hq", "-rc", "vbr", "-multipass", "fullres", "-rc-lookahead", "32", "-spatial-aq", "1", "-temporal-aq", "1", "-b:v", vk + "k", "-maxrate", vk * 3 / 2 + "k", "-bufsize", vk * 2 + "k"]
                            : ["-c:v", "libx264", "-preset", "slow", "-b:v", vk + "k", "-maxrate", vk * 3 / 2 + "k", "-bufsize", vk * 2 + "k"];
            await Picture(j, p, W, H, fps, p.Vertical, true, [.. v, .. Common(fps), "-c:a", "aac", "-b:a", plan.ak + "k"], total, ct);
            long size = new FileInfo(j.Output).Length; if (size <= limit) return;
            vk = Math.Max(40, (int)(vk * limit / size * 0.94)); j.Status = "Shrinking to fit";
        }
        throw new InvalidOperationException($"This clip is too long to fit in {o.DiscordMB:0} MB. Trim it, or raise the size limit.");
    }

    /// <summary>How many dB to add so a sound lands at a comfortable, consistent loudness.</summary>
    static async Task<double> LoudnessGain(string f, CancellationToken ct)
    {
        var r = await FF.Run(FF.Ffmpeg!, ["-hide_banner", "-nostats", "-i", f, "-af", "ebur128=framelog=quiet,volumedetect", "-f", "null", "-"], ct);
        double Last(string rx) { var m = Regex.Matches(r.stderr, rx); return m.Count > 0 && double.TryParse(m[^1].Groups[1].Value, CultureInfo.InvariantCulture, out var v) ? v : double.NaN; }
        double lufs = Last(@"I:\s+(-?[\d.]+) LUFS"), peak = Last(@"max_volume:\s+(-?[\d.]+) dB"), mean = Last(@"mean_volume:\s+(-?[\d.]+) dB");
        if (double.IsNaN(peak) || peak < -80) return 0; if (double.IsNaN(lufs) || lufs <= -69) lufs = mean;
        return Math.Clamp(-14 - lufs, -20, 30);
    }

    /// <summary>Render video. A timeline with nothing but cuts goes straight through FFmpeg; anything with a look is drawn by the same compositor as the preview.</summary>
    static async Task Picture(ExportJob j, Project p, int W, int H, double fps, bool vertical, bool audio, List<string> enc, double total, CancellationToken ct, string tail = "")
    {
        if (p.Plain && !vertical) { var b = Build(p, W, H, fps, audio, tail); await Enc(j, [.. b.inputs, "-filter_complex", b.graph, "-map", "[vout]", .. audio ? new[] { "-map", "[aout]" } : [], .. enc], total, 0, 1, ct); return; }
        var s = audio ? Build(p, 0, 0, 0, true) : ([], ""); int k = s.inputs.Count(x => x == "-i"); string g = s.graph + (g_(s.graph)) + $"[{k}:v]{(tail.Length > 0 ? tail : "null")}[vout]";
        List<string> args = [.. s.inputs, "-f", "rawvideo", "-pix_fmt", "nv12", "-s", $"{W}x{H}", "-r", N(fps), "-color_range", "tv", "-colorspace", "bt709", "-thread_queue_size", "64", "-i", "pipe:0", "-filter_complex", g, "-map", "[vout]", .. audio ? new[] { "-map", "[aout]" } : [], .. enc];
        await Enc(j, args, total, 0, 1, ct, null, (o, t) => GlRender.Run(p, W, H, fps, vertical, total, o, t));
        static string g_(string x) => x.Length > 0 ? ";" : "";
    }

    static async Task Enc(ExportJob j, List<string> args, double total, double from, double span, CancellationToken ct, string? output = null, Action<Stream, CancellationToken>? feed = null)
    {
        ct.ThrowIfCancellationRequested(); output ??= j.Output;
        List<string> all = ["-y", "-hide_banner", "-v", "error", "-nostats", "-progress", "pipe:1", .. args, output];
        // Long timelines can exceed the Windows command length limit, so the filter goes in a file.
        int fi = all.IndexOf("-filter_complex"); string? script = null;
        if (fi >= 0 && all[fi + 1].Length > 8000) { script = Path.Combine(Paths.Dir("cache"), Guid.NewGuid().ToString("N") + ".txt"); await File.WriteAllTextAsync(script, all[fi + 1], ct); all[fi] = "-/filter_complex"; all[fi + 1] = script; }
        var p = FF.Start(FF.Ffmpeg!, all, keepIn: feed is not null); using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct); Task<Exception?>? fed = null;
        try
        {
            using var reg = ct.Register(() => { try { p.Kill(true); } catch { } }); var err = p.StandardError.ReadToEndAsync(); var sw = Stopwatch.StartNew();
            if (feed is not null) { var pipe = p.StandardInput.BaseStream; fed = Task.Factory.StartNew(() => { Exception? x = null; try { feed(pipe, stop.Token); } catch (Exception e) { x = e; if (e is not (IOException or OperationCanceledException)) try { p.Kill(true); } catch { } } try { pipe.Dispose(); } catch { } return x; }, TaskCreationOptions.LongRunning); }
            while (await p.StandardOutput.ReadLineAsync() is { } line)
                if (line.StartsWith("out_time_us=") && long.TryParse(line[12..], out var us) && total > 0)
                {
                    double f = Math.Clamp(us / 1e6 / total, 0, 1); j.Progress = from + span * f;
                    if (f > 0.03) { double left = sw.Elapsed.TotalSeconds * (1 - f) / f; j.Status = left > 2 ? $"Rendering  ·  about {TimeSpan.FromSeconds(left):m\\:ss} left" : "Rendering  ·  almost done"; }
                }
            var e = await err; await p.WaitForExitAsync(); stop.Cancel(); var fx = fed is null ? null : await fed; ct.ThrowIfCancellationRequested(); if (fx is not null and not (IOException or OperationCanceledException)) { Log.Write("render: " + fx); throw new InvalidOperationException(fx.Message); }
            if (p.ExitCode != 0) { Log.Write("ffmpeg args: " + string.Join(" ", all)); throw new InvalidOperationException(e.Trim().Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "FFmpeg stopped unexpectedly."); }
        }
        finally { stop.Cancel(); FF.Done(p); if (script is not null) TryDelete(script); }
    }
}
