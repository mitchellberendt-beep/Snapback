using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
namespace Snapback.Capture;

/// <summary>A webcam or capture card that is being read. Only its newest picture is kept.</summary>
public sealed class Cam : IDisposable
{
    readonly string _dev, _mode; volatile bool _stop; Process? _p; readonly Lock _l = new(); byte[] _now = [], _next = []; volatile bool _wait; public static string Busy = "";
    /// <summary>Another program has it. Snapback leaves it alone until someone asks for another try.</summary>
    public bool Taken => _wait; public void Again() { Problem = ""; _wait = false; }
    long _at; public long Seq { get; private set; } public int W { get; private set; } public int H { get; private set; } public string Problem { get; private set; } = "";
    public static bool Testing => Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1"; public static string KeyOf(Layer l) => l.Device + "|" + l.DeviceMode;
    public Cam(string dev, string mode) { _dev = dev; _mode = mode; _runs.TryGetValue(dev, out var old); var t = new Thread(() => { old?.Join(5000); Run(); }) { IsBackground = true, Name = "Camera", Priority = ThreadPriority.AboveNormal }; _runs[dev] = t; t.Start(); }
    // Windows ends the reading program together with Snapback, also after a crash or End task, so a capture card is never left in use.
    static readonly nint _job = Job();
    static unsafe nint Job() { nint j = CreateJobObjectW(0, 0); byte* b = stackalloc byte[144]; new Span<byte>(b, 144).Clear(); *(uint*)(b + 16) = 0x2000; if (j == 0 || !SetInformationJobObject(j, 9, b, 144)) Store.Log("camera: no job"); return j; }
    static void Tie(Process p) { try { if (_job != 0 && !AssignProcessToJobObject(_job, p.Handle)) Store.Log("camera: not tied"); } catch (InvalidOperationException) { } }
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern nint CreateJobObjectW(nint a, nint n);
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern unsafe bool SetInformationJobObject(nint j, int k, byte* i, int n);
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool AssignProcessToJobObject(nint j, nint p);
    static readonly ConcurrentDictionary<string, Thread> _runs = []; // The same device opens again only after it was let go of.
    /// <summary>A picture came in during the last second. If not, the layer is see-through.</summary>
    public bool Live => Seq > 0 && Win.Now - Interlocked.Read(ref _at) < 10_000_000;
    void Run()
    {
        while (!_stop)
        {
            try
            {
                string input, mat = "auto"; if (Testing && !_dev.StartsWith("test:")) { Problem = "Not during checks"; return; } if (_dev == Busy) { Problem = Plain("already in use"); _wait = true; } while (_wait && !_stop) Thread.Sleep(50); if (_stop) return; if (_dev == Busy) continue; if (_dev.StartsWith("test:")) input = "-re -f lavfi -i \"" + _dev[5..] + "\"";
                else
                {
                    var all = Modes(_dev); var m = all.FirstOrDefault(x => x.Key == _mode) ?? Best(all); mat = m is null || m.Mjpeg || m.H < 720 ? "bt601" : "bt709"; var n = CultureDot(m?.Fps ?? 0);
                    input = "-fflags nobuffer -rtbufsize 200M -f dshow " + (m is null ? "" : (m.Mjpeg ? "-vcodec mjpeg " : m.Pix != "" ? $"-pixel_format {m.Pix} " : "") + $"-video_size {m.W}x{m.H} -framerate {n} ") + $"-i video=\"{_dev.Replace("\"", "")}\"";
                }
                if (_stop) return; using var p = _p = Process.Start(new ProcessStartInfo(Engine.Ff, $"-hide_banner -nostats -loglevel info {input} -an -vf scale=in_color_matrix={mat}:out_color_matrix=bt709:out_range=tv,format=nv12 -fps_mode passthrough -f rawvideo pipe:1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!; Tie(p); if (_stop) return; var size = new TaskCompletionSource<(int, int)>(); string last = "";
                var says = new Thread(() => { bool o = false; while (p.StandardError.ReadLine() is { } s) { if (s.StartsWith("Output #0")) o = true; if (o && Regex.Match(s, @"Video: rawvideo.*?[ ,](\d{2,5})x(\d{2,5})") is { Success: true } z) size.TrySetResult((int.Parse(z.Groups[1].Value), int.Parse(z.Groups[2].Value))); else if (s.Contains("rror") || s.Contains("ould not")) last = s; } size.TrySetResult((0, 0)); }) { IsBackground = true }; says.Start();
                var (w, h) = size.Task.Result; if (w > 0) { lock (_l) { W = w; H = h; int n = w * h * 3 / 2; _now = new byte[n]; _next = new byte[n]; } var s = p.StandardOutput.BaseStream; while (!_stop) { s.ReadExactly(_next); lock (_l) { (_now, _next) = (_next, _now); Seq++; Interlocked.Exchange(ref _at, Win.Now); Problem = ""; } } }
                else if (!_stop) { Problem = Plain(last); _wait = Problem == InUse; }
            }
            catch (EndOfStreamException) { Problem = "It stopped sending a picture"; } catch (Exception e) { if (!_stop) { Problem = e.Message; Store.Log("camera: " + e.Message); } }
            finally { try { if (_p is { } q) { q.Kill(); q.WaitForExit(2000); } } catch { } _p = null; } for (int i = 0; i < 30 && !_stop && !_wait; i++) Thread.Sleep(100);
        }
    }
    public const string InUse = "In use by another app"; static string Plain(string s) => s.Contains("already in use", StringComparison.OrdinalIgnoreCase) || s.Contains("Could not run graph", StringComparison.OrdinalIgnoreCase) ? InUse : s.Contains("Could not find", StringComparison.OrdinalIgnoreCase) ? "It isn't connected" : "It isn't sending a picture"; static string CultureDot(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>Hand over the newest picture if it is newer than the one the caller has.</summary>
    public unsafe bool Newest(ref long seen, Action<nint, int, int> use) { lock (_l) { if (Seq == seen || Seq == 0) return false; seen = Seq; fixed (byte* p = _now) use((nint)p, W, H); return true; } }
    public void Dispose() { _stop = true; try { _p?.Kill(); } catch { } }

    // ---------------------------------------------------------------- what is connected
    public sealed record Mode(int W, int H, double Fps, bool Mjpeg, string Pix) { public string Key => $"{W}x{H}@{CultureDot(Fps)}"; public string Shown => $"{W} x {H}, {Fps:0.##} frames a second"; }
    static readonly ConcurrentDictionary<string, List<Mode>> _modes = [];
    static string Ask(string a) { using var p = Process.Start(new ProcessStartInfo(Engine.Ff, "-hide_banner " + a) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = System.Text.Encoding.UTF8 })!; var t = p.StandardError.ReadToEndAsync(); if (!p.WaitForExit(8000)) { p.Kill(); return ""; } return t.Result; }
    /// <summary>The names of every webcam and capture card. Nothing is opened for this.</summary>
    public static List<string> Devices() { if (Testing) return [.. Environment.GetEnvironmentVariable("SNAPBACK_CAM") is { } c ? new[] { c } : [], "test:testsrc2=size=1280x720:rate=30", "test:smptehdbars=size=1920x1080:rate=60"]; try { return [.. Regex.Matches(Ask("-list_devices true -f dshow -i dummy"), "\"([^\"\\r\\n]+)\" \\((?:video|none|audio, video|video, audio)\\)").Select(m => m.Groups[1].Value).Distinct()]; } catch { return []; } }
    /// <summary>The sizes and frame rates the device itself offers, best first.</summary>
    public static List<Mode> Modes(string dev)
    {
        if (dev.StartsWith("test:")) return [new(1280, 720, 30, false, ""), new(640, 360, 30, false, "")]; if (_modes.TryGetValue(dev, out var k) && k.Count > 0) return k; var l = new List<Mode>();
        try { foreach (Match m in Regex.Matches(Ask($"-list_options true -f dshow -i video=\"{dev.Replace("\"", "")}\""), @"(vcodec|pixel_format)=(\S+)\s+min s=\d+x\d+ fps=\S+ max s=(\d+)x(\d+) fps=([\d.]+)")) { bool mj = m.Groups[2].Value == "mjpeg"; if (m.Groups[1].Value == "vcodec" && !mj) continue; double f = Math.Round(double.Parse(m.Groups[5].Value, System.Globalization.CultureInfo.InvariantCulture), 3); l.Add(new(int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), f > 59.9 && f < 60.01 && f != 59.94 ? 60 : f, mj, mj ? "" : m.Groups[2].Value)); } } catch { }
        // The same size often comes both plain and compressed. Plain is sharper and needs no unpacking.
        return _modes[dev] = [.. l.GroupBy(x => x.Key).Select(g => g.OrderBy(x => x.Mjpeg).ThenBy(x => x.Pix is "nv12" or "yuyv422" ? 0 : 1).First()).OrderByDescending(x => x.W * x.H).ThenByDescending(x => x.Fps)];
    }
    public static Mode? Best(List<Mode> l) => l.Where(m => m.H <= 1080 && m.Fps >= 29).OrderByDescending(m => m.W * m.H).ThenByDescending(m => Math.Min(m.Fps, 60)).ThenBy(m => m.Fps).FirstOrDefault() ?? l.FirstOrDefault();
    public static bool Card(string dev) => Regex.IsMatch(dev, @"capture|hdmi|cam link|elgato (hd|4k|game)|live gamer|xr1|ripsaw|avermedia|magewell|usb ?3?\.?0? video|video grabber|smptehd", RegexOptions.IgnoreCase) && !Regex.IsMatch(dev, "facecam|webcam", RegexOptions.IgnoreCase);
}

/// <summary>Every device that is open right now. The preview and the recording share them, because most devices can only be opened once.</summary>
public static class Cams
{
    static readonly Dictionary<string, Cam> _open = []; static readonly Lock _l = new();
    /// <summary>Try the ones that another program had.</summary>
    public static void Again(string dev) { lock (_l) foreach (var (k, c) in _open) if (k.StartsWith(dev + "|") && c.Taken) c.Again(); }
    public static int Open { get { lock (_l) return _open.Count; } }
    public static Cam? Get(Layer l) { lock (_l) return _open.GetValueOrDefault(Cam.KeyOf(l)); }
    /// <summary>Open exactly the devices these layers need, and let go of the rest.</summary>
    public static void Keep(IEnumerable<Layer> want) { lock (_l) { var w = want.Where(x => x.Kind == "camera" && x.Show && x.Device != "").GroupBy(x => x.Device).Select(g => g.First()).ToDictionary(Cam.KeyOf); foreach (var k in _open.Keys.Where(k => !w.ContainsKey(k)).ToList()) { _open[k].Dispose(); _open.Remove(k); } foreach (var (k, x) in w) if (!_open.ContainsKey(k)) _open[k] = new(x.Device, x.DeviceMode); } }
}
