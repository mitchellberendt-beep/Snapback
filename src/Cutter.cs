using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Snapback;

/// <summary>A cut this file can't take exactly without loss. The person chooses what to do instead.</summary>
public sealed class CutProblem(string why) : Exception(why);

/// <summary>
/// Cuts pieces out of a clip and joins what is kept, without making the video or any sound track again. Only the few frames between a cut and the
/// next place the video can start from are encoded, with the same kind of encoder at very high quality. Everything else is copied as it is.
/// </summary>
public static class Cutter
{
    /// <summary>Exact is the normal way. Nearest moves each cut to where no frame has to be made again. Remake encodes all of the picture.</summary>
    public enum Way { Exact, Nearest, Remake }
    /// <summary>A stretch of the source that is kept, in seconds.</summary>
    public readonly record struct Piece(double In, double Out);
    sealed record Pk(long Pts, long Dts, bool Key, long Dur);
    sealed record Stream(int Index, string Type, string Codec, string Tag, long TbN, long TbD, string Pix, string Profile, double Fps, string Title, Dictionary<string, string> Colour) { public double Tb => (double)TbN / TbD; }
    /// <summary>Part of the result: copied packets between two places in the file, or frames made again.</summary>
    sealed record Seg(bool Copy, long From, long To, long FromDts, long ToDts, double At);
    public sealed record Done(double Length, int Made, int Copied, List<double> Joins, List<Piece> Kept);

    static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    const double Base = 10; // room for timestamps before the first picture

    /// <summary>Write the kept pieces to a new file. The source is only read. Throws CutProblem when an exact cut can't be made cleanly.</summary>
    public static async Task<Done> Write(string src, List<Piece> keep, string to, Way way, Action<double>? progress = null, CancellationToken ct = default, bool dry = false)
    {
        if (FF.Ffmpeg is null || FF.Ffprobe is null) throw new InvalidOperationException("FFmpeg was not found on this PC."); var (streams, dur) = await Streams(src, ct); var v = streams.First(s => s.Type == "video"); var sound = streams.Where(s => s.Type == "audio").ToList(); bool known = v.Codec is "h264" or "hevc", mixed = keep.Zip(keep.Skip(1)).Any(x => x.Second.In < x.First.In); if (mixed && !known && way == Way.Nearest) throw new NotSupportedException("Pieces of this kind of video can only be put in another order by remaking the picture.");
        if (way != Way.Nearest && !known) { if (way == Way.Exact) throw new CutProblem($"This clip's video is {v.Codec.ToUpperInvariant()}, which can't be joined exactly without loss."); if (Path.GetExtension(src).ToLowerInvariant() is not (".mp4" or ".mkv" or ".mov" or ".m4v" or ".ts")) throw new InvalidOperationException("This kind of file can't hold a remade picture. Use the nearest clean cut instead."); }
        if (way == Way.Exact && v.Pix is not ("yuv420p" or "yuvj420p" or "yuv420p10le" or "nv12" or "yuv444p")) throw new CutProblem("This clip's picture format can't be joined exactly without loss.");
        var (pv, pa) = await Packets(src, v, sound, keep, dur, ct); double frame = 1 / Math.Max(1, v.Fps); var order = pv; var shown = pv.OrderBy(p => p.Pts).ToList(); if (shown.Count == 0) throw new InvalidOperationException("This clip's frames could not be read."); double delay = Math.Max(0, pv.Max(p => p.Pts - p.Dts) * v.Tb);

        // ---- which frames are kept, and how
        long end = (long)Math.Round((shown[^1].Pts + Math.Max(shown[^1].Dur, (long)Math.Round(frame / v.Tb))) * 1.0); var segs = new List<Seg>(); var joins = new List<double>(); var kept = new List<Piece>(); double at = 0; var piecesAt = new List<double>();
        foreach (var p in keep)
        {
            bool last = p.Out >= dur - frame * 1.5; long a = p.In <= frame / 2 ? shown[0].Pts : First(shown, (p.In - frame / 2) / v.Tb), b = last ? end : First(shown, (p.Out - frame / 2) / v.Tb, end);
            if (way == Way.Nearest) { a = p.In <= frame / 2 ? a : Keys(order).Select(i => order[i].Pts).Append(shown[0].Pts).Where(x => x < b).OrderBy(x => Math.Abs(x - a)).First(); b = last ? b : mixed && keep.Any(x => x != p && Math.Abs(x.In - p.Out) < frame / 2) ? Keys(order).Select(i => order[i].Pts).Where(x => x > a).Append(end).OrderBy(x => Math.Abs(x - b)).First() : Safe(order, end).Select(s => s.pts).Where(x => x > a).Append(end).OrderBy(x => Math.Abs(x - b)).First(); }
            if (b <= a) continue; double len = (b - a) * v.Tb; piecesAt.Add(at); kept.Add(new(a * v.Tb, b * v.Tb)); void Add(Seg s) { if (segs.Count > 0) joins.Add(s.At); segs.Add(s); }
            if (way == Way.Remake) { Add(new(false, a, b, 0, 0, at)); at += len; continue; }
            int ki = Keys(order).Where(i => order[i].Pts >= a).DefaultIfEmpty(-1).First(); if (ki < 0 || order[ki].Pts >= b) { if (way == Way.Exact && len > 5) throw new CutProblem("This clip has very few places where the video can start, so an exact cut would mean remaking a long stretch of it."); Add(new(false, a, b, 0, 0, at)); at += len; continue; }
            var k = order[ki]; var stop = last ? (pts: end, dts: long.MaxValue) : Safe(order, end).Where(s => s.pts <= b && s.dts > k.Dts).DefaultIfEmpty((pts: -1, dts: 0)).MaxBy(s => s.pts); if (stop.pts < 0) { Add(new(false, a, b, 0, 0, at)); at += len; continue; }
            if (k.Pts > a) Add(new(false, a, k.Pts, 0, 0, at)); Add(new(true, k.Pts, stop.pts, k.Dts, stop.dts, at + (k.Pts - a) * v.Tb)); if (stop.pts < b) Add(new(false, stop.pts, b, 0, 0, at + (stop.pts - a) * v.Tb)); at += len;
        }
        if (segs.Count == 0) throw new InvalidOperationException("There is nothing left to keep."); double total = at;
        if (way == Way.Nearest)
        {   // Moved cuts must not repeat a part of the clip, lose a piece, or leave out a part between two pieces that touch.
            var was = keep.OrderBy(p => p.In).ToList(); var now = kept.OrderBy(p => p.In).ToList(); bool bad = mixed && was.Count != now.Count; for (int i = 1; i < now.Count; i++) { double gap = now[i].In - now[i - 1].Out; if (gap < -frame / 2 || mixed && !bad && was[i].In - was[i - 1].Out < frame / 2 && gap > frame / 2) bad = true; }
            if (bad) throw new NotSupportedException("This clip has too few places where the video can start to move the cuts there.");
        } bool plain = !mixed && segs.All(s => s.Copy); if (dry) return new(total, 0, 0, joins, kept);

        // ---- sound: whole packets, laid end to end, so nothing is made again and a track is never more than half a packet from its place
        var args = new List<string> { "-hide_banner", "-v", "error", "-nostdin", "-y", "-copyts" }; if (!plain) { args.Remove("-nostdin"); args.AddRange(["-f", "mpegts", "-i", "pipe:0"]); } args.AddRange(["-i", src]); int f = plain ? 0 : 1; args.AddRange(["-map", plain ? $"0:{v.Index}" : "0:v:0"]); foreach (var s in sound) args.AddRange(["-map", $"{f}:{s.Index}"]);
        args.AddRange(["-c", "copy", "-map_metadata", f.ToString(), "-map_metadata:s:v:0", $"{f}:s:{v.Index}", "-map_chapters", "-1"]);
        // In another order, the sound is first gathered piece by piece into a file of its own. The list plays the clip once for each piece, each time far later.
        string? hold = mixed && sound.Count > 0 ? Path.Combine(Path.GetTempPath(), "snapback-sound-" + Guid.NewGuid().ToString("N")) : null; var gather = new List<string>(); double turn = Math.Ceiling(dur) + 60;
        for (int i = 0; i < sound.Count; i++)
        {
            var s = sound[i]; var l = pa[s.Index]; if (l.Count == 0) continue; double a0 = double.NaN; var drop = new List<string>(); var move = new List<string>();
            for (int j = 0; j < kept.Count; j++)
            {
                double want = double.IsNaN(a0) ? piecesAt[j] : a0, shift = piecesAt[j] - kept[j].In, stopAt = piecesAt[j] + kept[j].Out - kept[j].In; bool first = kept[j].In <= frame / 2, lastp = kept[j].Out >= dur - frame * 1.5; double T(Pk p) => p.Pts * s.Tb + shift;
                var go = first && double.IsNaN(a0) ? l[0] : l.Where(p => T(p) < stopAt).DefaultIfEmpty(l[^1]).MinBy(p => Math.Abs(T(p) - want))!; double by = double.IsNaN(a0) ? shift : want - go.Pts * s.Tb; if (double.IsNaN(a0) && !first && go.Pts * s.Tb + by < 0) by = -go.Pts * s.Tb;
                long upto = lastp ? long.MaxValue : l.Where(p => p.Pts > go.Pts && p.Pts * s.Tb + by >= stopAt - p.Dur * s.Tb / 2).Select(p => p.Pts).DefaultIfEmpty(long.MaxValue).Min(); if (upto == long.MaxValue && !lastp) upto = (long)Math.Round((stopAt - by) / s.Tb);
                if (hold is not null) { if (upto == long.MaxValue) upto = l[^1].Pts + Math.Max(1, l[^1].Dur); long on = (long)Math.Round((j * turn - Whole(kept[j].In)) / s.Tb); drop.Add($"gte(pts,{go.Pts + on})*lt(pts,{upto + on})"); long to2 = (long)Math.Round((by + Base) / s.Tb) - on; move.Add(j == kept.Count - 1 ? to2.ToString() : $"if(lt(PTS,{upto + on}),{to2},"); var t2 = l.Last(p => p.Pts < upto); a0 = (t2.Pts + t2.Dur) * s.Tb + by; continue; }
                drop.Add(upto == long.MaxValue ? $"gte(pts,{go.Pts})" : $"gte(pts,{go.Pts})*lt(pts,{upto})"); long ticks = (long)Math.Round((by + Base) / s.Tb); move.Add(upto == long.MaxValue ? ticks.ToString() : $"if(lt(PTS,{upto}),{ticks},"); var tail = upto == long.MaxValue ? l[^1] : l.Last(p => p.Pts < upto); a0 = (tail.Pts + tail.Dur) * s.Tb + by;
            }
            var (bsf, how) = ($"-bsf:a:{i}", $"noise=drop={Q($"not({string.Join("+", drop)})")},setts=ts={Q("PTS+" + Nest(move))}"); args.AddRange([$"-map_metadata:s:a:{i}", $"{f}:s:{s.Index}"]); if (hold is null) args.AddRange([bsf, how]); else gather.AddRange([bsf, how]); if (s.Title.Length > 0) args.AddRange([$"-metadata:s:a:{i}", "title=" + s.Title]);
        }
        if (plain)
        {
            var move = segs.Select((s, i) => { long t = (long)Math.Round((s.At + Base) / v.Tb) - s.From; return i == segs.Count - 1 ? t.ToString() : $"if(lt(DTS,{s.ToDts}),{t},"; }).ToList();
            args.AddRange(["-bsf:v", $"noise=drop={Q("not(" + string.Join("+", segs.Select(s => s.ToDts == long.MaxValue ? $"gte(dts,{s.FromDts})" : $"gte(dts,{s.FromDts})*lt(dts,{s.ToDts})")) + ")")},setts=pts={Q("PTS+" + Nest(move))}:dts={Q("DTS+" + Nest(move))}"]); if (v.Tag.Length == 4 && v.Tag.All(char.IsLetterOrDigit) && IsMp4(src)) args.AddRange(["-tag:v", v.Tag]);
        }
        else if (IsMp4(src)) args.AddRange(["-tag:v", Made(v, way) == "hevc" ? "hev1" : "avc1"]); // hev1: the joined parts carry their own settings inside the video
        if (IsMp4(src)) args.AddRange(["-video_track_timescale", (v.TbD / Math.Max(1, v.TbN)).ToString(), "-write_tmcd", "0"]); args.AddRange(["-output_ts_offset", N(-Base), "-max_muxing_queue_size", "9999", "-progress", "pipe:1", "-f", Format(src), to]);

        if (hold is not null)
        {
            int k = args.IndexOf("-map"); args.InsertRange(k, ["-i", hold + ".nut"]); for (int i = 0; i < sound.Count; i++) args[args.LastIndexOf($"{f}:{sound[i].Index}")] = $"{f + 1}:{i}";
            await File.WriteAllTextAsync(hold + ".txt", "ffconcat version 1.0\n" + string.Concat(kept.Select(k => $"file '{src.Replace('\\', '/').Replace("'", "'\\''")}'\nduration {N(turn)}\ninpoint {N(Whole(k.In))}\noutpoint {N(k.Out + 5)}\n")), ct);
        }
        static double Whole(double t) => Math.Max(0, Math.Floor(t) - 1); void Clean() { if (hold is not null) foreach (var x in new[] { ".txt", ".nut" }) try { File.Delete(hold + x); } catch { } }

        // ---- the work itself
        try { if (hold is not null) { var r = await FF.Run(FF.Ffmpeg, ["-hide_banner", "-v", "error", "-nostdin", "-y", "-copyts", "-f", "concat", "-safe", "0", "-i", hold + ".txt", .. sound.SelectMany(s => new[] { "-map", $"0:{s.Index}" }), "-c", "copy", .. gather, "-f", "nut", hold + ".nut"], ct); if (r.code != 0) { Log.Write("trim sound: " + r.stderr); throw new InvalidOperationException("The sound couldn't be put in the new order: " + Last(r.stderr)); } } } catch { Clean(); throw; }
        var p2 = FF.Start(FF.Ffmpeg, args, ProcessPriorityClass.BelowNormal, true); try
        {
            using var reg = ct.Register(() => { try { p2.Kill(true); } catch { } }); var err = p2.StandardError.ReadToEndAsync(); var told = Task.Run(async () => { while (await p2.StandardOutput.ReadLineAsync() is { } l) if (l.StartsWith("out_time_us=") && long.TryParse(l[12..], out var us)) progress?.Invoke(Math.Clamp(us / 1e6 / total, 0, 1)); });
            string bad = ""; if (!plain) { foreach (var s in segs) { bad = await Feed(src, v, s, delay, p2.StandardInput.BaseStream, way, ct); if (bad.Length > 0) break; } try { p2.StandardInput.Close(); } catch (IOException) { } }
            var said = await err; await told; await p2.WaitForExitAsync(ct); ct.ThrowIfCancellationRequested(); if (bad.Length > 0 || p2.ExitCode != 0) { Log.Write("trim: " + bad + " " + said); throw new InvalidOperationException("The trimmed clip couldn't be written: " + Last(bad.Length > 0 ? bad : said)); }
        }
        finally { FF.Done(p2); Clean(); }
        int copied = segs.Count(s => s.Copy), made = (int)segs.Where(s => !s.Copy).Sum(s => Math.Round((s.To - s.From) * v.Tb / frame)); var done = new Done(total, made, copied, joins, kept); await Check(src, to, v, sound, segs, done, frame, way, ct); return done;
    }

    /// <summary>The kind of video any remade frames are in: the same as the clip's, or the nearest that plays everywhere.</summary>
    static string Made(Stream v, Way way) => way != Way.Remake || v.Codec is "h264" or "hevc" ? v.Codec : v.Pix.Contains("10") ? "hevc" : "h264";
    static string Q(string e) => "'" + e + "'"; static string Nest(List<string> l) { var z = l[^1]; if (z.StartsWith("if(")) z = z[(z.IndexOf("),") + 2)..].TrimEnd(','); return "(" + string.Concat(l.SkipLast(1)) + z + new string(')', l.Count); } static string Last(string s) => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "unknown error";
    static bool IsMp4(string p) => Path.GetExtension(p).ToLowerInvariant() is ".mp4" or ".mov" or ".m4v";
    static string Format(string p) => Path.GetExtension(p).ToLowerInvariant() switch { ".mp4" or ".m4v" => "mp4", ".mov" => "mov", ".mkv" => "matroska", ".webm" => "webm", ".ts" or ".m2ts" => "mpegts", ".flv" => "flv", ".avi" => "avi", ".wmv" => "asf", _ => "mpegts" };
    static long First(List<Pk> shown, double t, long none = -1) { foreach (var p in shown) if (p.Pts >= t) return p.Pts; return none >= 0 ? none : shown[^1].Pts; }
    /// <summary>Places the video can start from: nothing after them in the file is shown before them.</summary>
    static IEnumerable<int> Keys(List<Pk> l) { var low = new long[l.Count + 1]; low[^1] = long.MaxValue; for (int i = l.Count - 1; i >= 0; i--) low[i] = Math.Min(low[i + 1], l[i].Pts); for (int i = 0; i < l.Count; i++) if (l[i].Key && low[i] >= l[i].Pts) yield return i; }
    /// <summary>Places the video can stop at: everything shown before them is already in the file before them.</summary>
    static IEnumerable<(long pts, long dts)> Safe(List<Pk> l, long end)
    {
        var low = new long[l.Count + 1]; low[^1] = end; for (int i = l.Count - 1; i >= 0; i--) low[i] = Math.Min(low[i + 1], l[i].Pts); long high = long.MinValue; for (int i = 0; i < l.Count; i++) { if (i > 0 && high < low[i]) yield return (low[i], l[i].Dts); high = Math.Max(high, l[i].Pts); }
    }

    /// <summary>Send one part of the picture to the file being written.</summary>
    static async Task<string> Feed(string src, Stream v, Seg s, double delay, System.IO.Stream to, Way way, CancellationToken ct)
    {
        double from = s.From * v.Tb, until = s.To * v.Tb; var a = new List<string> { "-hide_banner", "-v", "error", "-nostdin", "-copyts", "-ss", N(Math.Max(0, s.Copy ? from + 0.001 : from - 0.3 / v.Fps)), "-to", N(until + (s.Copy ? delay + 1 : 0.5)), "-i", src, "-map", $"0:{v.Index}" }; double shift = s.At + Base - from;
        if (s.Copy) a.AddRange(["-c", "copy", "-bsf:v", $"noise=drop={Q(s.ToDts == long.MaxValue ? $"lt(dts,{s.FromDts})" : $"lt(dts,{s.FromDts})+gte(dts,{s.ToDts})")},{v.Codec}_mp4toannexb"]);
        else
        {
            bool h = Made(v, way) != "hevc", ten = v.Pix.Contains("10"); a.AddRange(["-vf", $"select='gte(pts,{s.From})*lt(pts,{s.To})'", "-fps_mode", "passthrough", "-enc_time_base", "demux"]);
            if (way == Way.Remake && v.Pix is ("yuv420p" or "yuvj420p" or "nv12" or "yuv420p10le") && !(h && ten) && await Exporter.Nvenc(h ? "h264" : "hevc")) a.AddRange(["-c:v", h ? "h264_nvenc" : "hevc_nvenc", "-preset", "p6", "-tune", "hq", "-rc", "constqp", "-qp", "15", "-bf", "0", "-g", "120", "-pix_fmt", ten ? "p010le" : "yuv420p"]);
            else { a.AddRange(["-c:v", h ? "libx264" : "libx265", "-preset", way == Way.Remake ? "faster" : "medium", "-crf", way == Way.Remake ? "14" : "11", "-pix_fmt", v.Pix == "nv12" ? "yuv420p" : v.Pix]);
            if (h) a.AddRange(["-bf", "0", "-g", "250"]); else a.AddRange(["-x265-params", "log-level=error:bframes=0:keyint=250:open-gop=0:repeat-headers=1"]); if (h && v.Profile.ToLowerInvariant() is "baseline" or "constrained baseline" or "main" && h) a.AddRange(["-profile:v", v.Profile.Equals("main", StringComparison.OrdinalIgnoreCase) ? "main" : "baseline"]); }
            foreach (var (k, x) in v.Colour) a.AddRange([k, x]); a.AddRange(["-bsf:v", $"setts=dts=PTS-round({N(delay)}/TB)"]);
        }
        a.AddRange(["-output_ts_offset", N(shift), "-avoid_negative_ts", "disabled", "-muxdelay", "0", "-muxpreload", "0", "-f", "mpegts", "pipe:1"]); var p = FF.Start(FF.Ffmpeg!, a); try
        {
            using var reg = ct.Register(() => { try { p.Kill(true); } catch { } }); var err = p.StandardError.ReadToEndAsync(); try { await p.StandardOutput.BaseStream.CopyToAsync(to, 1 << 20, ct); } catch (IOException) { try { p.Kill(true); } catch { } return ""; } var e = await err; await p.WaitForExitAsync(ct); return p.ExitCode != 0 ? e.Length > 0 ? e : "ffmpeg stopped" : "";
        }
        finally { FF.Done(p); }
    }

    /// <summary>Look at what was written before anything relies on it: length, tracks, every join, and that copied frames are the same as before.</summary>
    static async Task Check(string src, string to, Stream v, List<Stream> sound, List<Seg> segs, Done d, double frame, Way way, CancellationToken ct)
    {
        void Bad(string why) { Log.Write("trim check: " + why); if (way == Way.Exact) throw new CutProblem("A clean join couldn't be made in this clip."); throw new InvalidOperationException("The trimmed clip didn't pass its check, so nothing was changed."); }
        var (st, dur) = await Streams(to, ct, Format(src)); if (st.Count(s => s.Type == "audio") != sound.Count) Bad("tracks"); if (!st.Where(s => s.Type == "audio").Select(s => s.Title).SequenceEqual(sound.Select(s => s.Title))) Bad("track names"); if (st.First(s => s.Type == "video").Codec != Made(v, way)) Bad("codec"); if (Math.Abs(dur - d.Length) > 0.12) Bad($"length {dur} wanted {d.Length}"); var made = st.First(s => s.Type == "video");
        var spots = d.Joins.Count > 0 ? d.Joins : [0]; using var few = new SemaphoreSlim(3); await Task.WhenAll(spots.Select(async j =>
        {
            await few.WaitAsync(ct); try
            {
                double a = Math.Max(0, j - 0.5), b = Math.Min(d.Length, j + 0.5); var r = await FF.Run(FF.Ffmpeg!, ["-hide_banner", "-v", "error", "-f", Demux(src), "-ss", N(a), "-t", N(b - a), "-i", to, "-map", "0", "-c:a", "pcm_s16le", "-fps_mode", "passthrough", "-f", "null", "-"], ct); if (r.code != 0 || r.stderr.Trim().Length > 0) Bad($"join at {N(j)}: {r.stderr.Trim()}");
            }
            finally { few.Release(); }
        }));
        foreach (var s in segs.Where(s => s.Copy).Take(6)) { int n = (int)Math.Min(6, Math.Round((s.To - s.From) * v.Tb / frame)); if (n < 1) continue; var x = await Task.WhenAll(Prints(src, null, s.From * v.Tb, n, ct), Prints(to, Demux(src), s.At, n, ct)); if (x[0].Count == 0 || !x[0].SequenceEqual(x[1])) Bad($"copied frames differ at {N(s.At)}"); }
    }
    static string Demux(string src) => Format(src) switch { "mp4" or "mov" => "mov", "matroska" or "webm" => "matroska", var f => f };
    static async Task<List<string>> Prints(string f, string? fmt, double at, int n, CancellationToken ct)
    {
        var r = await FF.Run(FF.Ffmpeg!, [.. new[] { "-hide_banner", "-v", "error" }, .. fmt is null ? [] : new[] { "-f", fmt }, "-ss", N(Math.Max(0, at - 0.004)), "-i", f, "-map", "0:v:0", "-frames:v", n.ToString(), "-fps_mode", "passthrough", "-f", "framemd5", "-"], ct); return System.Text.Encoding.UTF8.GetString(r.stdout).Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(',')[^1].Trim()).ToList();
    }

    static async Task<(List<Stream>, double)> Streams(string f, CancellationToken ct, string? fmt = null)
    {
        var r = await FF.Run(FF.Ffprobe!, [.. new[] { "-v", "error" }, .. fmt is null ? [] : new[] { "-f", Demux("x" + Path.GetExtension(f.EndsWith(Part) ? f[..^Part.Length] : f)) }, "-show_entries", "format=duration:stream=index,codec_type,codec_name,codec_tag_string,profile,time_base,pix_fmt,avg_frame_rate,r_frame_rate,color_range,color_space,color_primaries,color_transfer:stream_tags=title,name:stream_disposition=attached_pic", "-of", "json", f], ct); if (r.code != 0) throw new InvalidOperationException("This file could not be read: " + r.stderr.Trim());
        using var doc = JsonDocument.Parse(r.stdout); var l = new List<Stream>(); foreach (var s in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            string G(string k) => s.TryGetProperty(k, out var x) ? x.ToString() : ""; if (s.TryGetProperty("disposition", out var dp) && dp.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1) continue; var type = G("codec_type"); if (type is not ("video" or "audio") || type == "video" && l.Any(x => x.Type == "video")) continue; var tb = G("time_base").Split('/'); var col = new Dictionary<string, string>();
            foreach (var (k, o) in new[] { ("color_range", "-color_range"), ("color_space", "-colorspace"), ("color_primaries", "-color_primaries"), ("color_transfer", "-color_trc") }) if (G(k) is { Length: > 0 } c && c is not ("unknown" or "reserved")) col[o] = c; double R(string x) { var q = x.Split('/'); return q.Length == 2 && double.TryParse(q[0], out var n) && double.TryParse(q[1], out var d) && d > 0 ? n / d : 0; } double fps = R(G("avg_frame_rate")); if (fps is < 1 or > 400) fps = R(G("r_frame_rate")); if (fps is < 1 or > 400) fps = 60;
            l.Add(new(s.GetProperty("index").GetInt32(), type, G("codec_name"), G("codec_tag_string"), long.Parse(tb[0]), long.Parse(tb[1]), G("pix_fmt"), G("profile"), fps, s.TryGetProperty("tags", out var t) && (t.TryGetProperty("title", out var ti) || t.TryGetProperty("name", out ti)) ? ti.GetString() ?? "" : "", col));
        }
        double dur = double.TryParse(doc.RootElement.GetProperty("format").TryGetProperty("duration", out var d) ? d.GetString() : "", CultureInfo.InvariantCulture, out var dv) ? dv : 0; return (l, dur);
    }
    /// <summary>The ending of a file that isn't finished, so nothing takes it for a clip.</summary>
    public const string Part = ".snapback-part";

    /// <summary>The order and times of the packets around every cut. Only those parts of the file are read.</summary>
    static async Task<(List<Pk> v, Dictionary<int, List<Pk>> a)> Packets(string src, Stream v, List<Stream> sound, List<Piece> keep, double dur, CancellationToken ct)
    {
        var spots = keep.SelectMany(p => new[] { p.In, p.Out }).Append(0).Append(dur).Distinct().Order().ToList(); var spans = new List<(double a, double b)>(); foreach (var t in spots) { double a = Math.Max(0, t - 0.6), b = Math.Min(dur + 1, t + 11); if (spans.Count > 0 && a <= spans[^1].b + 2) spans[^1] = (spans[^1].a, Math.Max(b, spans[^1].b)); else spans.Add((a, b)); }
        var r = await FF.Run(FF.Ffprobe!, ["-v", "error", "-read_intervals", string.Join(",", spans.Select(s => $"{N(s.a)}%{N(s.b)}")), "-show_entries", "packet=stream_index,pts,dts,duration,flags", "-of", "compact=p=0", src], ct); if (r.code != 0) throw new InvalidOperationException("This file could not be read: " + r.stderr.Trim());
        var all = new Dictionary<int, SortedDictionary<long, Pk>>(); foreach (var line in System.Text.Encoding.UTF8.GetString(r.stdout).Split('\n')) { if (line.Length < 5) continue; var m = new Dictionary<string, string>(); foreach (var kv in line.Trim().Split('|')) { int e = kv.IndexOf('='); if (e > 0) m[kv[..e]] = kv[(e + 1)..]; } if (!long.TryParse(m.GetValueOrDefault("pts"), out var pts)) continue; if (!long.TryParse(m.GetValueOrDefault("dts"), out var dts)) dts = pts; long.TryParse(m.GetValueOrDefault("duration"), out var du); int ix = int.Parse(m["stream_index"]); if (!all.TryGetValue(ix, out var l)) all[ix] = l = []; l[dts] = new(pts, dts, m.GetValueOrDefault("flags")?.StartsWith('K') == true, du); }
        return (all.GetValueOrDefault(v.Index)?.Values.ToList() ?? [], sound.ToDictionary(s => s.Index, s => all.GetValueOrDefault(s.Index)?.Values.ToList() ?? []));
    }
}
