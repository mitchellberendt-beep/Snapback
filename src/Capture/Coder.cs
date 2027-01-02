using System.Diagnostics;
namespace Snapback.Capture;

/// <summary>
/// One way of turning the picture into video. The graphics card's own video chip is used wherever there is one, because it hardly slows a game down.
/// Each way is tried for a moment on this PC, and the first one that works is used.
/// </summary>
public sealed record Coder(string Id, string Maker, string Codec)
{
    public bool Software => Maker == ""; public string Name => $"{Codec}_{Id}";
    public string Shown => Software ? "the processor, because no supported video chip was found" : $"the video chip on the {Maker} graphics card";
    public string Args(Quality q, int level, int max)
    {
        int g = q.Fps; string tail = $"-g {g} -bf 0 -bsf:v {Codec}_metadata=colour_primaries=1:transfer_characteristics=1:matrix_coefficients=1:video_full_range_flag=0"; return Id switch
        {
            "nvenc" => $"-c:v {Name} -preset {q.Speed} -tune hq -rc vbr -cq {level} -b:v 0 -maxrate {max}M -bufsize {max}M -forced-idr 1 {tail}",
            "amf" => $"-c:v {Name} -usage transcoding -quality {(q.Speed is "p5" ? "quality" : q.Speed is "p3" ? "speed" : "balanced")} -rc cqp -qp_i {level} -qp_p {level + 2} -forced_idr 1 {tail}",
            "qsv" => $"-c:v {Name} -preset {(q.Speed is "p5" ? "medium" : q.Speed is "p3" ? "veryfast" : "fast")} -global_quality {level} -look_ahead 0 -forced_idr 1 {tail}",
            _ => $"-c:v libx264 -preset {(q.Speed is "p5" ? "veryfast" : "superfast")} -crf {level} -maxrate {max}M -bufsize {max}M -forced-idr 1 {tail}"
        };
    }

    static IEnumerable<Coder> All(string codec)
    {
        foreach (var c in codec == "hevc" ? new[] { "hevc", "h264" } : ["h264"]) { yield return new("nvenc", "NVIDIA", c); yield return new("amf", "AMD", c); yield return new("qsv", "Intel", c); }
        yield return new("x264", "", "h264");
    }
    static readonly Dictionary<string, Coder?> _found = []; static readonly Lock _l = new();
    public static Coder? Known(string codec) { lock (_found) return _found.GetValueOrDefault(codec); }
    /// <summary>Try them in order. This takes about a second, so it runs in the background and only once. Null means not even the processor could do it.</summary>
    public static Coder? Find(string codec)
    {
        lock (_l)
        {
            lock (_found) if (_found.TryGetValue(codec, out var k)) return k; string only = Environment.GetEnvironmentVariable("SNAPBACK_CODER") ?? "";
            var c = All(codec).FirstOrDefault(c => (only == "" || only == c.Id) && Works(c)); Store.Log($"capture uses {c?.Name ?? "nothing"}"); lock (_found) _found[codec] = c; return c;
        }
    }
    static bool Works(Coder c)
    {
        try
        {
            var i = new ProcessStartInfo(Engine.Ff, $"-hide_banner -loglevel error -f lavfi -i color=red:size=640x360:rate=60 -vf format=nv12 -frames:v 4 {c.Args(new Quality(), 20, 50)} -f null -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using var p = Process.Start(i)!; _ = p.StandardError.ReadToEndAsync(); if (!p.WaitForExit(8000)) { p.Kill(); return false; } return p.ExitCode == 0;
        }
        catch (Exception e) { Store.Log("capture check: " + e.Message); return false; }
    }
}
