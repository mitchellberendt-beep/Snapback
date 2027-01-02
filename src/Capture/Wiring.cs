namespace Snapback.Capture;
/// <summary>Turns the plan for a game into what each track listens to, and keeps it up to date as programs come and go.</summary>
public static class Wiring
{
    /// <summary>The two tracks there can be when Windows can't give each program its own sound.</summary>
    public static readonly List<string> Plain = ["PC sound", "Microphone"];
    public static List<(string key, int track, Func<(IAudioClient?, int, string)> open)> Sources(Plan p, List<SoundApp> apps, string? mic)
    {
        if (!Audio.PerApp) { var two = new List<(string, int, Func<(IAudioClient?, int, string)>)> { ("pc", 0, () => Audio.Output(null)) }; if (mic is not null) two.Add(("mic:" + mic, 1, () => Audio.Mic(mic))); return two; }
        var l = new List<(string, int, Func<(IAudioClient?, int, string)>)>(); foreach (var a in apps) { int t = p.Tracks.IndexOf(p.Of(a)); if (t < 0) continue; foreach (int r in a.Roots) l.Add(($"{a.Exe}:{r}", t, () => Audio.Program(r))); }
        if (mic is not null && p.Kind("Microphone") is { } m) l.Add(("mic:" + mic, p.Tracks.IndexOf(m), () => Audio.Mic(mic))); if (p.Device is { } d && p.DeviceTrack is { } dt && p.Tracks.IndexOf(dt) is >= 0 and var i) l.Add(("device:" + d, i, () => Audio.Output(d))); return l;
    }
}
