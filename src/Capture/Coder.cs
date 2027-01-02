using System.Diagnostics;
namespace Snapback.Capture;

/// <summary>
/// One way of turning the picture into video. The graphics card's own video chip is used wherever there is one, because it hardly slows a game down.
/// Each way is tried for a moment on this PC, and the first one that works is used.
/// </summary>
public sealed record Coder(string Id, string Maker, int Vendor, string Codec, bool Memory)
{
    public bool Software => Vendor == 0; public string Name => $"{Codec}_{Id}";
    public string Shown => Software ? "the processor, because no supported video chip was found" : $"the video chip on the {Maker} graphics card";
    public string Init => Vendor == 0 || Vendor == 0x8086 ? "-init_hw_device d3d11va=gpu -filter_hw_device gpu" : $"-init_hw_device d3d11va=gpu:,vendor_id=0x{Vendor:x} -filter_hw_device gpu";
    /// <summary>What happens between the captured picture and the encoder. Ways that can't take it straight from the card bring it into memory first.</summary>
    public string Chain => !Memory ? "" : ",hwdownload,format=bgra,scale=flags=bilinear:out_color_matrix=bt709:out_range=tv,format=nv12";
    public string Args(Quality q, int level, int max)
    {
        int g = q.Fps; string tail = $"-g {g} -bf 0 -bsf:v {Codec}_metadata=colour_primaries=1:transfer_characteristics=1:matrix_coefficients={(Matrix)}:video_full_range_flag=0"; return Id switch
        {
            "nvenc" => $"-c:v {Name} -preset {q.Speed} -tune hq -rc vbr -cq {level} -b:v 0 -maxrate {max}M -bufsize {max}M -forced-idr 1 {tail}",
            "amf" => $"-c:v {Name} -usage transcoding -quality {(q.Speed is "p5" ? "quality" : q.Speed is "p3" ? "speed" : "balanced")} -rc cqp -qp_i {level} -qp_p {level + 2} -forced_idr 1 {tail}",
            "qsv" => $"-c:v {Name} -preset {(q.Speed is "p5" ? "medium" : q.Speed is "p3" ? "veryfast" : "fast")} -global_quality {level} -look_ahead 0 -forced_idr 1 {tail}",
            _ => $"-c:v libx264 -preset {(q.Speed is "p5" ? "veryfast" : "superfast")} -crf {level} -maxrate {max}M -bufsize {max}M -forced-idr 1 {tail}"
        };
    }
    /// <summary>The recipe the picture was turned into video colours by, which the file has to name. Cards that take it straight use the older one.</summary>
    int Matrix => Memory ? 1 : 5;

    static IEnumerable<Coder> All(string codec)
    {
        foreach (var c in codec == "hevc" ? new[] { "hevc", "h264" } : ["h264"]) { yield return new("nvenc", "NVIDIA", 0x10de, c, false); yield return new("amf", "AMD", 0x1002, c, c == "h264"); yield return new("amf", "AMD", 0x1002, c, true); yield return new("qsv", "Intel", 0x8086, c, true); }
        yield return new("x264", "", 0, "h264", true);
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
            string pic = c.Memory ? "format=bgra,scale=out_color_matrix=bt709:out_range=tv,format=nv12" : "format=bgra,hwupload", dev = c.Memory ? "" : c.Init; var i = new ProcessStartInfo(Engine.Ff, $"-hide_banner -loglevel error {dev} -f lavfi -i color=red:size=640x360:rate=60 -vf {pic} -frames:v 4 {c.Args(new Quality(), 20, 50)} -f null -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using var p = Process.Start(i)!; _ = p.StandardError.ReadToEndAsync(); if (!p.WaitForExit(8000)) { p.Kill(); return false; } return p.ExitCode == 0;
        }
        catch (Exception e) { Store.Log("capture check: " + e.Message); return false; }
    }
}
