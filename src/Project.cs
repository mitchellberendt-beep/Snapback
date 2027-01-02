using System.IO;
using System.Text.Json.Serialization;

namespace Snapback;

/// <summary>A piece of video on the timeline. In/Out are seconds in the source file.</summary>
public sealed class Clip
{
    public string Path { get; set; } = "";
    public double In { get; set; }
    public double Out { get; set; }
    public double Speed { get; set; } = 1;
    public double Volume { get; set; } = 1;
    public double FadeIn { get; set; }
    public double FadeOut { get; set; }
    /// <summary>How solid the picture is, 0 to 1, and how long it takes to come up from black and go back to it. The sound has its own.</summary>
    public double Opacity { get; set; } = 1; public double ShowIn { get; set; } public double ShowOut { get; set; }
    public double ShowAt(double t) => Math.Clamp(Opacity, 0, 1) * Fade.At(t, Length, ShowIn, ShowOut);
    public double Zoom { get; set; } = 1;
    public double ZoomX { get; set; } = 0.5;
    public double ZoomY { get; set; } = 0.5;
    /// <summary>Left/right position of the vertical crop, 0..1.</summary>
    public double Pan { get; set; } = 0.5;
    /// <summary>When above zero this is a still of the frame at In, held for this many seconds.</summary>
    public double Freeze { get; set; }
    /// <summary>Blank space on the timeline: black and silent. Its length is kept in Freeze.</summary>
    public bool Gap { get; set; }
    /// <summary>How long this clip overlaps the one before it. Above zero there is a transition between them.</summary>
    public double Over { get; set; }
    public string Trans { get; set; } = "fade";
    /// <summary>Transition sound: null for the one that suits it, empty for none.</summary>
    public string? Sound { get; set; }
    public double SoundVol { get; set; } = 0.8;
    /// <summary>Crop keys. Times are seconds in the source file, so they stay with the picture through trims and splits.</summary>
    public List<CropKey> Crop { get; set; } = [];
    public List<Fx> Fx { get; set; } = [];
    // Facts about the source, stored so a saved edit can be laid out without reading the file.
    public double SrcDuration { get; set; }
    public double Fps { get; set; } = 60;
    public int Tracks { get; set; }
    /// <summary>The timeline row of each sound track. Left out when every track is in the row with its own number, as in all edits before 1.6.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<int>? Rows { get; set; }
    public int RowOf(int track) => Rows is { } r && track < r.Count ? r[track] : track;
    /// <summary>The sound track that is in a row, or -1.</summary>
    public int TrackIn(int row) { for (int i = 0; i < Tracks; i++) if (RowOf(i) == row) return i; return -1; }
    public int W { get; set; }
    public int H { get; set; }

    [JsonIgnore] public double Length => Freeze > 0 ? Freeze : (Out - In) / Speed;
    public Clip Copy() { var c = (Clip)MemberwiseClone(); c.Crop = Crop.Select(k => k.Copy()).ToList(); c.Fx = Fx.Select(f => f.Copy()).ToList(); return c; }
    public void ShiftKeys(double by) { foreach (var k in Crop) k.T += by; foreach (var f in Fx) foreach (var k in f.Keys) k.T += by; }
    /// <summary>Crop-key time for a point in the clip, and back.</summary>
    public double KeyTime(double local) => Freeze > 0 ? In + local : In + local * Speed;
    public double KeyLocal(double key) => Freeze > 0 ? key - In : (key - In) / Speed;
    [JsonIgnore] public CropBox ZoomBox { get { if (Zoom <= 1.001) return CropBox.Full; double z = 1 / Zoom; return new(z / 2 + (1 - z) * ZoomX, z / 2 + (1 - z) * ZoomY, z, z, 0); } }
    public CropBox BoxAt(double local) => Crop.Count > 0 ? CropKey.At(Crop, KeyTime(local)) : ZoomBox;
    [JsonIgnore] public bool Plain => Zoom <= 1.001 && Opacity > 0.999 && ShowIn <= 0 && ShowOut <= 0 && Over <= 0 && Fx.All(f => !f.On) && Crop.All(k => k.Box.IsFull);
    public double ToSource(double local) => Freeze > 0 ? In : In + local * Speed;
    public double Snap(double src) => Math.Round(src * Fps) / Fps;
    /// <summary>Fade multiplier at a point in the clip (timeline seconds from its start).</summary>
    public double FadeAt(double t) => Fade.At(t, Length, FadeIn, FadeOut);
    /// <summary>True when b simply carries on from this clip, so playback can run straight through the cut.</summary>
    public bool FlowsInto(Clip b) => !Gap && !b.Gap && Path == b.Path && Freeze == 0 && b.Freeze == 0 && b.Over <= 0 && Math.Abs(Out - b.In) < 0.002 && Speed == b.Speed;
}

public static class Fade
{
    public static double At(double t, double len, double fi, double fo)
    {
        double g = 1;
        if (fi > 0 && t < fi) g = Math.Min(g, Math.Max(0, t / fi));
        if (fo > 0 && t > len - fo) g = Math.Min(g, Math.Max(0, (len - t) / fo));
        return g;
    }
}

/// <summary>Imported audio, free to sit anywhere on its own lane.</summary>
public sealed class AudioClip
{
    public string Path { get; set; } = "";
    public double In { get; set; }
    public double Out { get; set; }
    public double Start { get; set; }
    public double Volume { get; set; } = 1;
    public double FadeIn { get; set; }
    public double FadeOut { get; set; }
    public double SrcDuration { get; set; }
    [JsonIgnore] public double Length => Out - In;
    [JsonIgnore] public double End => Start + Length;
    public AudioClip Copy() => (AudioClip)MemberwiseClone();
}

/// <summary>A flag on the timeline at an exact frame.</summary>
public sealed class Marker { public double T { get; set; } public string Name { get; set; } = ""; }

public sealed class Project
{
    public List<Marker> Markers { get; set; } = [];
    public string Id { get; set; } = NewId(); public static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
    /// <summary>The file this edit was saved to, if there is one.</summary>
    public string? File { get; set; }
    public string Name { get; set; } = "Untitled";
    public List<Clip> Clips { get; set; } = [];
    public List<AudioClip> Audio { get; set; } = [];
    public List<bool> TrackOn { get; set; } = [true, false, false, false, false];
    public List<double> TrackVol { get; set; } = [1, 1, 1, 1, 1];
    /// <summary>The fader on the Video track.</summary>
    public double VideoOpacity { get; set; } = 1;
    public bool Vertical { get; set; }
    /// <summary>0 shows the whole width over the background; 1 fills the frame top to bottom.</summary>
    public double VFill { get; set; } = 1;
    public bool VBlur { get; set; } = true;
    /// <summary>0 at the top, 1 at the bottom, when the picture is smaller than the frame.</summary>
    public double VY { get; set; } = 0.5;
    public double VBlurAmount { get; set; } = 0.5;
    /// <summary>Crop keys and effects laid over the whole video. Times are timeline seconds.</summary>
    public List<CropKey> Crop { get; set; } = [];
    public List<Fx> Fx { get; set; } = [];
    /// <summary>False until the user changes something, so an untouched timeline can be swapped for another clip.</summary>
    /// <summary>Everything of a kind switched off at once, in the preview and in renders alike. The settings stay.</summary>
    public bool NoFx { get; set; }
    public bool NoCrop { get; set; }
    public bool Edited { get; set; }

    /// <summary>Where the last clip ends. Added audio can go on past it.</summary>
    [JsonIgnore] public double VideoLength { get { double t = 0; for (int i = 0; i < Clips.Count; i++) t += Clips[i].Length - (i > 0 ? Clips[i].Over : 0); return t; } }
    /// <summary>The whole timeline: up to the end of the last clip or the last added audio, whichever is later. No clip is needed.</summary>
    [JsonIgnore] public double Length { get { double t = VideoLength; foreach (var a in Audio) t = Math.Max(t, a.End); return t; } }
    /// <summary>True where added audio goes on after the last clip, or there is no clip at all. The picture is black there.</summary>
    public bool PastVideo(double t) => t >= VideoLength - 1e-6 && Length > VideoLength + 1e-3;
    /// <summary>The clip with a picture at a time, or null in blank space and where only added audio plays.</summary>
    public Clip? ClipAt(double t) => Clips.Count == 0 || PastVideo(t) || Clips[IndexAt(t)] is not { Gap: false } c ? null : c;
    /// <summary>The added audio at a time. The one drawn on top if there are several.</summary>
    public AudioClip? AudioAt(double t) => Audio.FindLast(a => t > a.Start + 0.02 && t < a.End - 0.02);
    /// <summary>Cut a piece of added audio in two. Returns the later one.</summary>
    public AudioClip Cut(AudioClip a, double t) { var b = a.Copy(); double cut = a.In + (t - a.Start); a.Out = cut; a.FadeOut = 0; b.In = cut; b.Start = t; b.FadeIn = 0; Audio.Add(b); return b; }
    /// <summary>Blank space up to a time past the last clip, so a clip can be put there.</summary>
    public void PadTo(double t, double fps = 60) { double by = t - VideoLength; if (by > 0.5 / fps) Clips.Add(NewGap(by, fps)); }
    /// <summary>Real blank space under added audio that goes on after the last clip, so a render gives black there.</summary>
    public void FillEnd() => PadTo(Length, Clips.FindLast(c => !c.Gap)?.Fps ?? 60);
    /// <summary>True when there is nothing for the compositor to do, so a render can take the direct path.</summary>
    [JsonIgnore] public bool Plain => VideoOpacity > 0.999 && Crop.All(k => k.Box.IsFull) && Fx.All(f => !f.On) && Clips.All(c => c.Plain);
    public double StartOf(int i) { double t = 0; for (int k = 0; k < i; k++) t += Clips[k].Length; for (int k = 1; k <= i && k < Clips.Count; k++) t -= Clips[k].Over; return t; }
    public int IndexAt(double t)
    {
        double s = 0; for (int i = 0; i < Clips.Count; i++) { s += Clips[i].Length - (i > 0 ? Clips[i].Over : 0); if (t < s - 1e-6) return i; }
        return Clips.Count - 1;
    }
    /// <summary>Start with the framing that was picked in View.</summary>
    public Project Framed(bool tall) { if (!tall) return this; var s = Settings.Current; (Vertical, VFill, VBlur, VY, VBlurAmount) = (true, s.ViewFill, s.ViewBlur, s.ViewVY, s.ViewBlurAmount); foreach (var c in Clips) c.Pan = s.ViewPan; return this; }
    public Project Copy() => Json.Parse<Project>(Json.Str(this))!;

    /// <summary>The sound tracks of a clip that can be heard.</summary>
    public List<(int index, double volume)> TracksFor(Clip c) =>
        Enumerable.Range(0, c.Tracks).Select(i => (i, row: c.RowOf(i))).Where(x => x.row < TrackOn.Count && TrackOn[x.row]).Select(x => (x.i, x.row < TrackVol.Count ? TrackVol[x.row] : 1)).ToList();
    public const int MostRows = 8;
    /// <summary>Rows that at least one clip has sound for. Only these are shown.</summary>
    public bool[] RowsUsed() { var b = new bool[MostRows]; foreach (var c in Clips) if (!c.Gap) for (int i = 0; i < c.Tracks; i++) if (c.RowOf(i) is >= 0 and < MostRows and var r) b[r] = true; return b; }
    static bool Plain0(string n) => n.Equals("Full Mix", StringComparison.OrdinalIgnoreCase) || System.Text.RegularExpressions.Regex.IsMatch(n, @"^Track \d+$");
    /// <summary>
    /// Give a new clip's sound tracks their rows: first the row with the same name, then the one with the same number, unless both have a real name and
    /// those differ. What is left gets a row of its own.
    /// </summary>
    public void Match(Clip c, Func<Clip, int, string> name, IEnumerable<Clip>? also = null)
    {
        c.Rows = null; int n = Math.Min(c.Tracks, MostRows); var l = Clips.Concat(also ?? []).Where(o => o != c && !o.Gap && o.Tracks > 0).ToList(); if (n == 0 || l.Count == 0) return;
        var rows = new Dictionary<int, string>(); foreach (var o in l) for (int i = 0; i < Math.Min(o.Tracks, MostRows); i++) rows.TryAdd(o.RowOf(i), name(o, i));
        if (l.Find(o => o.Path == c.Path && o.Tracks == c.Tracks) is { } same) c.Rows = same.Rows;
        else
        {
            var to = Enumerable.Repeat(-1, n).ToArray(); var names = Enumerable.Range(0, n).Select(i => name(c, i).Trim()).ToArray();
            for (int i = 0; i < n; i++) foreach (var (r, x) in rows.OrderBy(x => x.Key != i)) if (!to.Contains(r) && x.Trim().Equals(names[i], StringComparison.OrdinalIgnoreCase)) { to[i] = r; break; }
            for (int i = 0; i < n; i++) if (to[i] < 0 && !to.Contains(i) && (!rows.TryGetValue(i, out var x) || Plain0(x) || Plain0(names[i]))) to[i] = i;
            for (int i = 0; i < n; i++) if (to[i] < 0) { var free = Enumerable.Range(0, MostRows).Where(r => !to.Contains(r)).ToList(); to[i] = free.OrderBy(r => rows.ContainsKey(r)).ThenBy(r => r == 0).First(); }
            if (to.Where((r, i) => r != i).Any()) c.Rows = [.. to, .. Enumerable.Range(n, Math.Max(0, c.Tracks - n))];
        }
        // A clip whose sound is all in new rows would be silent, because new rows start switched off.
        while (TrackOn.Count < MostRows) TrackOn.Add(false); if (TracksFor(c).Count == 0) for (int i = 0; i < n; i++) if (!rows.ContainsKey(c.RowOf(i))) TrackOn[c.RowOf(i)] = true;
    }

    /// <summary>Full Mix already contains gameplay, mic and voice, so those switch it off and vice versa. Brave can play with either.</summary>
    public static void Toggle(IList<bool> on, int i, Func<int, bool>? mixed = null)
    {
        mixed ??= k => k is > 0 and < 4; on[i] = !on[i]; if (!on[i]) return;
        if (i == 0) { for (int k = 1; k < on.Count; k++) if (mixed(k)) on[k] = false; }
        else if (mixed(i)) on[0] = false;
    }
    /// <summary>The same in Edit, where a clip's second to fourth track can be in any row.</summary>
    public void Toggle(int row) => Toggle(TrackOn, row, k => Clips.Any(c => !c.Gap && c.TrackIn(k) is > 0 and < 4));

    /// <summary>Split the video at a time. Returns the index of the piece that starts there.</summary>
    public int SplitAt(double t)
    {
        if (Clips.Count == 0) return 0; if (t <= 0) return 0; if (t >= VideoLength - 1e-6) return Clips.Count;
        int i = IndexAt(t); var c = Clips[i]; double local = t - StartOf(i); double min = 0.5 / c.Fps;
        if (i + 1 < Clips.Count && Clips[i + 1] is { Over: > 0 } n && t > StartOf(i + 1) - 1e-6)
        {   // Cutting inside a transition turns it into a plain cut at that point.
            double bs = StartOf(i + 1), into = Math.Max(0, t - bs), cutA = c.Length - local; if (into >= n.Length - min || local < min) return i + 1; Shorten(c, cutA, true); Shorten(n, into, false); n.Over = 0; return i + 1;
        }
        if (local < min) return i; if (c.Length - local < min) return i + 1;
        var b = c.Copy(); double fo = c.FadeOut, fi = c.FadeIn; double so = c.ShowOut; c.FadeOut = c.ShowOut = 0; b.FadeIn = b.ShowIn = 0; b.Over = 0;
        if (c.Freeze > 0) { b.Freeze = c.Freeze - local; c.Freeze = local; b.ShiftKeys(-local); }
        else { double cut = c.Snap(c.ToSource(local)); if (cut <= c.In + 1e-6 || cut >= c.Out - 1e-6) { c.FadeOut = fo; c.ShowOut = so; return i + 1; } c.Out = cut; b.In = cut; }
        Clips.Insert(i + 1, b); return i + 1;
    }
    /// <summary>Take time off one end of a clip.</summary>
    static void Shorten(Clip c, double by, bool end)
    {
        if (c.Freeze > 0) { c.Freeze = Math.Max(1 / c.Fps, c.Freeze - by); if (!end) c.ShiftKeys(-by); } else if (end) c.Out = Math.Max(c.In + 1 / c.Fps, c.Snap(c.Out - by * c.Speed)); else c.In = Math.Min(c.Out - 1 / c.Fps, c.Snap(c.In + by * c.Speed));
    }
    /// <summary>Take a clip off the timeline. What follows closes up, along with any crop keys laid over it.</summary>
    public void Remove(Clip c)
    {
        int i = Clips.IndexOf(c); if (i < 0) return; double before = VideoLength, at = StartOf(i); if (i + 1 < Clips.Count) Clips[i + 1].Over = 0; Clips.RemoveAt(i); Closed(i, at, VideoLength - before);
    }
    /// <summary>After clips were taken out before index i. If none follow but added audio does, nothing moved, so markers and keys stay too.</summary>
    void Closed(int i, double at, double by) { if (i < Clips.Count || Length <= at + 0.01) Ripple(at, by); }
    /// <summary>Keep keys laid over the whole video in step when time is removed (or added) at a point.</summary>
    public void Ripple(double at, double by)
    {
        if (Math.Abs(by) >= 1e-6) { if (by < 0) Markers.RemoveAll(m => m.T > at + 1e-6 && m.T < at - by - 1e-6); foreach (var m in Markers) if (m.T > at + 1e-6) m.T = Math.Max(at, m.T + by); }
        if (Math.Abs(by) < 1e-6) return; Move(Crop); foreach (var f in Fx) Move(f.Keys);
        void Move<K>(List<K> l) where K : Pin { if (by < 0) l.RemoveAll(k => k.T > at + 1e-6 && k.T < at - by - 1e-6 && l.Count > 1); foreach (var k in l) if (k.T > at + 1e-6) k.T = Math.Max(at, k.T + by); }
    }
    // ---- transitions ----
    /// <summary>Join two clips with a transition, using footage beyond the cut where there is some so the timeline keeps its length.</summary>
    public bool Join(int i, string trans, double len = 0)
    {
        if (i < 1 || i >= Clips.Count || Clips[i].Gap || Clips[i - 1].Gap) return false; var a = Clips[i - 1]; var b = Clips[i]; b.Trans = trans; b.Sound = null; if (b.Over > 0 && len <= 0) return true;
        if (len <= 0) len = Snapback.Trans.Of(trans).Length; double have = b.Over, max = Math.Min(a.Length - a.Over, b.Length - (i + 1 < Clips.Count ? Clips[i + 1].Over : 0)) * 0.95; double need = len - have;
        if (need > 0) { double h = need / 2, ea = a.Freeze > 0 ? h : Math.Clamp((a.SrcDuration - a.Out) / a.Speed, 0, h), eb = b.Freeze > 0 ? h : Math.Clamp(b.In / b.Speed, 0, h); Grow(a, ea, true); Grow(b, eb, false); max += Math.Min(ea, eb); }
        b.Over = Frames(Math.Min(len, max), b.Fps); return b.Over > 0;
        static void Grow(Clip c, double by, bool end) { if (by <= 0) return; if (c.Freeze > 0) { c.Freeze += by; if (!end) c.ShiftKeys(by); } else if (end) c.Out = Math.Min(c.SrcDuration, c.Snap(c.Out + by * c.Speed)); else c.In = Math.Max(0, c.Snap(c.In - by * c.Speed)); }
    }
    static double Frames(double t, double fps) => Math.Max(1, Math.Round(t * fps)) / fps;
    /// <summary>Loudness of a clip at a moment, including its fades and any crossfade.</summary>
    public double GainAt(int i, double t)
    {
        var c = Clips[i]; double at = StartOf(i), local = t - at, g = c.Volume * c.FadeAt(local); if (i > 0 && c.Over > 0 && local < c.Over) g *= Math.Sin(Math.Clamp(local / c.Over, 0, 1) * Math.PI / 2);
        if (i + 1 < Clips.Count && Clips[i + 1].Over is > 0 and var o && c.Length - local < o) g *= Math.Sin(Math.Clamp((c.Length - local) / o, 0, 1) * Math.PI / 2); return g;
    }
    /// <summary>The sounds that belong to transitions, laid out as ordinary audio.</summary>
    public List<AudioClip> Whooshes()
    {
        var l = new List<AudioClip>(); for (int i = 1; i < Clips.Count; i++)
        {
            var c = Clips[i]; if (c.Over <= 0 || c.SoundVol <= 0) continue; var tr = Snapback.Trans.Of(c.Trans); var kind = c.Sound ?? tr.Sound; if (kind.Length == 0) continue; double len = Sfx.LengthFor(kind, c.Over), at = StartOf(i) + c.Over / 2 - Sfx.Peak(kind, len), skip = Math.Max(0, -at);
            l.Add(new AudioClip { Path = Sfx.File(kind, c.Over, -tr.Dx), In = skip, Out = len, Start = Math.Max(0, at), Volume = c.SoundVol, SrcDuration = len });
        }
        return l;
    }
    // ---- blank space ----
    [JsonIgnore] public bool HasGaps => Clips.Any(c => c.Gap);
    /// <summary>Leave a hole where a clip was. Nothing else moves.</summary>
    public void Hole(Clip c) { int i = Clips.IndexOf(c); if (i < 0) return; double len = c.Length - c.Over; if (i + 1 < Clips.Count) { len -= Clips[i + 1].Over; Clips[i + 1].Over = 0; } Clips[i] = NewGap(Math.Max(1 / c.Fps, len), c.Fps); }
    /// <summary>Take several clips off and close up. Returns where a moment ends up.</summary>
    public double RemoveAll(IEnumerable<Clip> l, double pos)
    {
        foreach (var c in l.OrderByDescending(Clips.IndexOf).ToList()) { int i = Clips.IndexOf(c); if (i < 0) continue; double at = StartOf(i), was = VideoLength; bool end = i == Clips.Count - 1; Remove(c); if (pos > at && !(end && Length > at + 0.01)) pos = Math.Max(at, pos - (was - VideoLength)); } return pos;
    }
    internal static Clip NewGap(double len, double fps) => new() { Gap = true, Freeze = len, Fps = fps };
    public double GapBefore(Clip c) { int i = Clips.IndexOf(c); return i > 0 && Clips[i - 1].Gap ? Clips[i - 1].Freeze : 0; }
    public double GapAfter(Clip c) { int i = Clips.IndexOf(c); return i >= 0 && i + 1 < Clips.Count && Clips[i + 1].Gap ? Clips[i + 1].Freeze : 0; }
    public bool IsLast(Clip c) => Clips.FindLast(x => !x.Gap) == c;
    public void SetGapBefore(Clip c, double len)
    {
        int i = Clips.IndexOf(c); bool has = i > 0 && Clips[i - 1].Gap; if (len < 0.5 / c.Fps) { if (has) Clips.RemoveAt(i - 1); }
        else if (has) Clips[i - 1].Freeze = len; else Clips.Insert(i, NewGap(len, c.Fps));
    }
    public void SetGapAfter(Clip c, double len)
    {
        int i = Clips.IndexOf(c) + 1; bool has = i < Clips.Count && Clips[i].Gap; if (len < 0.5 / c.Fps) { if (has) Clips.RemoveAt(i); }
        else if (has) Clips[i].Freeze = len; else Clips.Insert(i, NewGap(len, c.Fps));
    }
    /// <summary>Put a clip in at an index. If blank space follows, the clip fills it instead of pushing everything along.</summary>
    public void InsertFilling(int i, Clip c) { c.Over = 0; if (i < Clips.Count) Clips[i].Over = 0; Clips.Insert(i, c); if (i + 1 < Clips.Count && Clips[i + 1].Gap) SetGapAfter(c, Clips[i + 1].Freeze - c.Length); }
    /// <summary>Remove a stretch of time but leave the hole.</summary>
    public void Blank(double a, double b)
    {
        int i = SplitAt(a), j = SplitAt(b); if (j <= i) return; double len = 0; for (int k = i; k < j; k++) len += Clips[k].Length - (k > i ? Clips[k].Over : 0); if (j < Clips.Count) Clips[j].Over = 0; double fps = Clips[i].Fps; Clips.RemoveRange(i, j - i); Clips.Insert(i, NewGap(len, fps));
    }
    /// <summary>Join neighbouring blanks and drop any left dangling after the last clip.</summary>
    public void Tidy()
    {
        for (int i = Clips.Count - 1; i > 0; i--) if (Clips[i].Gap && Clips[i - 1].Gap) { Clips[i - 1].Freeze += Clips[i].Freeze; Clips.RemoveAt(i); }
        while (Clips.Count > 0 && Clips[^1].Gap) Clips.RemoveAt(Clips.Count - 1);
        for (int i = 0; i < Clips.Count; i++)
        {
            var c = Clips[i]; if (c.Over <= 0) { c.Over = 0; continue; } if (i == 0 || c.Gap || Clips[i - 1].Gap) { c.Over = 0; continue; }
            double max = Math.Min(Clips[i - 1].Length - Clips[i - 1].Over, c.Length); if (c.Over > max) c.Over = Math.Floor(max * c.Fps * 0.98) / c.Fps; if (c.Over < 0.6 / c.Fps) c.Over = 0;
        }
        foreach (var l in Clips.Select(c => c.Crop).Append(Crop)) l.Sort((x, y) => x.T.CompareTo(y.T)); foreach (var f in Clips.SelectMany(c => c.Fx).Concat(Fx)) f.Keys.Sort((x, y) => x.T.CompareTo(y.T));
    }
    /// <summary>Where picture or added sound first begins. Exports start here rather than on a black screen.</summary>
    [JsonIgnore] public double ContentStart => Clips.Count == 0 ? Audio.Select(a => a.Start).DefaultIfEmpty().Min() : Clips[0].Gap ? Audio.Select(a => a.Start).Append(Clips[0].Freeze).Min() : 0;

    /// <summary>Remove a stretch of time and close the gap.</summary>
    public void CutOut(double a, double b) { int i = SplitAt(a), j = SplitAt(b); if (j <= i) return; double was = VideoLength; if (j < Clips.Count) Clips[j].Over = 0; Clips.RemoveRange(i, j - i); Closed(i, a, VideoLength - was); }
    /// <summary>Remove the added audio between two times. With close, and no clip further on to stay in step with, what follows moves up.</summary>
    public void CutAudio(double a, double b, bool close)
    {
        foreach (var t in new[] { a, b }) foreach (var x in Audio.ToList()) if (t > x.Start + 0.01 && t < x.End - 0.01) Cut(x, t);
        Audio.RemoveAll(x => Math.Min(x.End, b) - Math.Max(x.Start, a) > 0.5 * x.Length && x.Start > a - 0.02 && x.End < b + 0.02); if (!close || VideoLength > a + 0.01) return; foreach (var x in Audio) if (x.Start >= b - 0.02) x.Start = Math.Max(0, x.Start - (b - a)); Ripple(a, a - b);
    }

    /// <summary>A copy containing only what lies between two times (for exporting a selection).</summary>
    public Project Slice(double a, double b)
    {
        var p = Copy(); a = Math.Max(0, a); b = Math.Min(b, Length);
        int j = p.SplitAt(b); p.Clips.RemoveRange(j, p.Clips.Count - j); int i = p.SplitAt(a); p.Clips.RemoveRange(0, i); if (p.Clips.Count > 0) p.Clips[0].Over = 0; foreach (var k in p.Crop.Concat<Pin>(p.Fx.SelectMany(f => f.Keys))) k.T -= a; p.Markers.RemoveAll(m => m.T < a - 1e-6 || m.T > b + 1e-6); foreach (var m in p.Markers) m.T -= a;
        var keep = new List<AudioClip>();
        foreach (var x in p.Audio)
        {
            double s = Math.Max(x.Start, a), e = Math.Min(x.End, b); if (e - s < 0.01) continue;
            if (s > x.Start) x.FadeIn = 0; if (e < x.End) x.FadeOut = 0;
            x.In += s - x.Start; x.Out = x.In + (e - s); x.Start = s - a; keep.Add(x);
        }
        p.Audio = keep; return p;
    }

    public static async Task<Clip> NewClip(string path)
    {
        var m = await MediaInfo.Probe(path);
        if (!m.HasVideo) throw new InvalidOperationException("That file has no video in it.");
        double end = Math.Floor(m.Duration * m.Fps + 0.01) / m.Fps;
        return new Clip { Path = path, In = 0, Out = end, SrcDuration = end, Fps = m.Fps, Tracks = m.AudioTracks, W = m.Width, H = m.Height };
    }
    public static async Task<AudioClip> NewAudio(string path, double start)
    {
        var m = await MediaInfo.Probe(path);
        if (m.AudioTracks == 0) throw new InvalidOperationException("That file has no sound in it.");
        return new AudioClip { Path = path, Out = m.Duration, SrcDuration = m.Duration, Start = Math.Max(0, start) };
    }

    // ---- saved edits ----
    static string Folder => Paths.Dir("edits");
    public void Save() { if (Clips.Count > 0 || Audio.Count > 0) Json.Write(System.IO.Path.Combine(Folder, Id + ".json"), this); }
    public static void Forget(string id) { try { System.IO.File.Delete(System.IO.Path.Combine(Folder, id + ".json")); System.IO.File.Delete(System.IO.Path.Combine(Folder, id + ".json.bak")); } catch { } }
    public static Project? Kept(string id) => System.IO.File.Exists(System.IO.Path.Combine(Folder, id + ".json")) ? Json.Read<Project>(System.IO.Path.Combine(Folder, id + ".json")) : null;
    public static List<(string file, Project p, DateTime when)> Recent(int max = 12)
    {
        var l = new List<(string, Project, DateTime)>();
        try
        {
            foreach (var f in new DirectoryInfo(Folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTime).Take(max))
                if (Json.Read<Project>(f.FullName) is { } p) l.Add((f.FullName, p, f.LastWriteTime));
        }
        catch { }
        return l;
    }
    /// <summary>Follow a clip that was renamed or moved.</summary>
    public bool Repath(string from, string to)
    {
        bool hit = false;
        foreach (var c in Clips) if (c.Path.Equals(from, StringComparison.OrdinalIgnoreCase)) { c.Path = to; hit = true; }
        foreach (var a in Audio) if (a.Path.Equals(from, StringComparison.OrdinalIgnoreCase)) { a.Path = to; hit = true; }
        return hit;
    }
}

/// <summary>Undo and redo by keeping snapshots.</summary>
public sealed class History
{
    readonly List<string> _undo = [], _redo = []; string _now = "";
    public void Reset(Project p) { _undo.Clear(); _redo.Clear(); _now = Json.Str(p); }
    public void Commit(Project p) { var s = Json.Str(p); if (s == _now) return; _undo.Add(_now); if (_undo.Count > 200) _undo.RemoveAt(0); _redo.Clear(); _now = s; }
    /// <summary>Saving changes nothing that undo should know about.</summary>
    public void Same(Project p) => _now = Json.Str(p);
    public Project? Undo() => Step(_undo, _redo);
    public Project? Redo() => Step(_redo, _undo);
    Project? Step(List<string> from, List<string> to) { if (from.Count == 0) return null; to.Add(_now); _now = from[^1]; from.RemoveAt(from.Count - 1); return Json.Parse<Project>(_now); }
    public bool CanUndo => _undo.Count > 0; public bool CanRedo => _redo.Count > 0;
}

