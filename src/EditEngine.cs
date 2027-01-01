using System.Diagnostics;
using System.IO;

namespace Snapback;

/// <summary>
/// Plays the timeline live, with no rendering. Two players take turns: while one plays the current piece, the other
/// is already sitting on the first frame of the next, so cuts swap instantly and transitions can show both at once.
/// </summary>
public sealed class EditEngine : IDisposable
{
    sealed class Deck
    {
        public required Mpv M; public required int I; public Run? Run; public bool Ready; public double? Want; public string Snd = ""; public bool Busy; public double Gain = -1, At = double.NaN;
    }
    /// <summary>One or more clips that carry straight on from each other.</summary>
    sealed class Run { public required Clip C; public double Start, End; public int First, Last; }

    readonly Deck[] _d = new Deck[2]; int _a; readonly Stage _stage; readonly VideoHost _host;
    Deck Act => _d[_a]; Deck Next => _d[1 - _a];
    readonly Dictionary<AudioClip, (Mpv m, bool ready)> _aud = new(); List<AudioClip> _sfx = []; IEnumerable<AudioClip> Sounds => P.Audio.Concat(_sfx);
    List<Run> _runs = []; readonly Clip _rest = new() { Gap = true, Fps = 60 }; // black, for added audio that plays where there is no clip
    readonly Stopwatch _clock = new(); double _clockBase;
    HashSet<string> _lost = []; // files that are gone, which must not show the last picture instead
    double _lastDrift; bool _mixing, _stalled, _dirty = true;
    public Project P { get; private set; } = new();
    public double Position { get; private set; }
    public bool Playing { get; private set; }
    public double Master = 1;
    public (double a, double b)? LoopRange;
    /// <summary>Stop here when playing a short sample, such as a transition that was just added.</summary>
    public double? StopAt;
    /// <summary>What the crop box on screen belongs to: null for none, a clip, or the project for the whole video.</summary>
    public object? CropTarget { get => _crop; set { _crop = value; _dirty = true; } } object? _crop;
    public event Action? StateChanged;
    public Stage Stage => _stage;

    public EditEngine(VideoHost host, IntPtr wnd)
    { host.Uncovered += Redraw;
        _host = host; _stage = new Stage(wnd);
        for (int i = 0; i < 2; i++)
        {
            var d = new Deck { I = i, M = new Mpv(IntPtr.Zero, null, true) }; _d[i] = d; _stage.Attach(i, d.M);
            d.M.Restarted += () => { d.Busy = false; if (d.Want is { } w) { d.Want = null; SeekDeck(d, w); } else d.Ready = true; };
            d.M.FileLoaded += () => { d.Snd = ""; Dress(d); };
            d.M.Failed += m => Log.Write("preview: " + m);
        }
    }

    /// <summary>For testing: play the edit through one particular output.</summary>
    internal string TestOutput(string name) { var l = Act.M.Get("audio-device-list") ?? ""; var m = System.Text.RegularExpressions.Regex.Match(l, "\"name\":\"([^\"]+)\",\"description\":\"[^\"]*" + System.Text.RegularExpressions.Regex.Escape(name)); if (!m.Success) return "no output " + l; _out = m.Groups[1].Value; foreach (var d in _d) d.M.Set("audio-device", _out); foreach (var v in _aud.Values) v.m.Set("audio-device", _out); return _out; } string? _out;
    public void SetProject(Project p) { P = p; _crop = null; Rebuild(); }

    /// <summary>Call after any change to the timeline.</summary>
    public void Rebuild()
    {
        var l = new List<Run>();
        for (int i = 0; i < P.Clips.Count; i++)
        {
            var c = P.Clips[i]; double t = P.StartOf(i);
            if (l.Count > 0 && P.Clips[i - 1].FlowsInto(c)) { l[^1].End += c.Length; l[^1].Last = i; }
            else l.Add(new Run { C = c, Start = t, End = t + c.Length, First = i, Last = i });
        }
        double film = P.VideoLength, all0 = P.Length; if (all0 > film + 1e-3) { _rest.Freeze = all0 - film; _rest.Fps = P.Clips.FindLast(c => !c.Gap)?.Fps ?? 60; l.Add(new Run { C = _rest, Start = film, End = all0, First = -1, Last = -1 }); }
        _runs = l; _dirty = true; _lost = P.Clips.Where(c => !c.Gap && !File.Exists(c.Path)).Select(c => c.Path).ToHashSet();
        try { var want = P.Whooshes(); _sfx = want.Select(w => _sfx.Find(o => o.Path == w.Path && Math.Abs(o.Start - w.Start) < 1e-6 && o.Volume == w.Volume && o.In == w.In) ?? w).ToList(); } catch (Exception e) { Log.Write("sound: " + e.Message); _sfx = []; }
        var all = Sounds.ToHashSet(); foreach (var k in _aud.Keys.Where(k => !all.Contains(k)).ToList()) { _aud[k].m.Dispose(); _aud.Remove(k); }
        if (_runs.Count == 0) { foreach (var d in _d) { if (d.Run is not null) d.M.Unload(); d.Run = null; } Position = 0; if (Playing) Pause(); return; }
        // If what is on screen has not moved, let it carry on rather than jumping.
        double at = Math.Min(Position, P.Length);
        if (Playing && Act.Run is not null && !Act.Busy && RunAt(at) is { C.Freeze: 0 } r && Act.M.Path == r.C.Path && Math.Abs(Act.M.Time - Src(r, at)) < 0.12 && !(NextOf(r) is { } nx && nx.Start <= at)) { Act.Run = r; Next.Run = null; Next.At = double.NaN; _mixing = _stalled = false; Next.M.Pause(true); Dress(Act); PrepareNext(); return; }
        foreach (var d in _d) d.Run = d.Run is { } old ? _runs.Find(x => x.C == old.C) ?? new Run { C = old.C, Start = -9, End = -9, First = -1, Last = -1 } : null;
        Seek(at);
    }

    Run? RunAt(double t) => _runs.FirstOrDefault(r => t < r.End - 1e-6) ?? _runs.LastOrDefault();
    Run? NextOf(Run r) { int i = _runs.IndexOf(r) + 1; return i > 0 && i < _runs.Count ? _runs[i] : null; }
    static double Src(Run r, double t) => r.C.Freeze > 0 ? r.C.In : r.C.In + (t - r.Start) * r.C.Speed;

    void SeekDeck(Deck d, double src)
    {
        if (d.Busy) { d.Want = src; return; } // one seek at a time; only the newest waits its turn
        d.Busy = true; d.Ready = false; d.M.Seek(src);
    }
    void Put(Deck d, Run r, double t)
    {
        d.At = t; if (r.C.Gap) { d.Run = r; if (d.M.Path is not null) d.M.Unload(); d.Busy = false; d.Want = null; d.Snd = ""; d.Ready = true; return; }
        double src = Src(r, t); bool same = d.Run is not null && d.M.Path == r.C.Path; d.Run = r;
        // Stop a hair inside the last frame so a clip's end still shows a picture.
        src = Math.Min(src, Math.Max(0, r.C.SrcDuration - 0.6 / r.C.Fps));
        if (!same) { d.Busy = true; d.Want = null; d.Ready = false; _stage.Size(d.I, r.C.W, r.C.H); d.M.Load(r.C.Path, src); }
        else { if (Math.Abs(d.M.Time - src) > 0.0005 || d.Busy) SeekDeck(d, src); else d.Ready = true; Dress(d); }
    }
    /// <summary>Apply speed and audio tracks to a player. How the picture looks is up to the stage.</summary>
    void Dress(Deck d)
    {
        if (d.Run is not { } r || r.C.Gap) return; var c = r.C; d.M.Set("audio-pitch-correction", Settings.Current.PitchFollows ? "no" : "yes"); d.M.Set("speed", c.Speed);
        var tr = c.Freeze > 0 ? [] : P.TracksFor(c.Tracks); var s = "t" + string.Join(",", tr.Select(x => x.index + ":" + x.volume.ToString("0.00"))); if (s != d.Snd && d.M.Loaded) { d.M.SetTracks(tr); d.Snd = s; }
        SetGain(d, Position);
    }
    /// <summary>Something about the picture or sound changed. It shows on the next screen refresh.</summary>
    public void RefreshLook() { _dirty = true; foreach (var d in _d) Dress(d); }
    /// <summary>Only the picture changed, so leave the players alone.</summary>
    public void Redraw() => _dirty = true;
    /// <summary>Show the picture without effects next to the result.</summary>
    public bool Compare; public (double z, double x, double y) Look = (1, 0, 0);

    void SetGain(Deck d, double t)
    {
        double g = Master;
        if (d.Run is { First: >= 0 } r && P.Clips.Count > 0)
        {
            int i = d == Act ? Math.Clamp(P.IndexAt(t), r.First, r.Last) : r.First; if (i >= P.Clips.Count) return; g *= P.GainAt(i, d == Act || t >= r.Start ? t : r.Start + 1e-4);
        }
        if (Math.Abs(g - d.Gain) > 0.004) { d.Gain = g; d.M.SetGain(g); }
    }

    void PrepareNext()
    {
        if (Act.Run is not { } r || NextOf(r) is not { } n) return; double at = Math.Max(n.Start, Position);
        if (Next.Run == n && (Next.Ready || Next.Busy) && Math.Abs(Next.At - at) < 1e-6) return;
        Next.M.Pause(true); Put(Next, n, at);
    }

    public void Seek(double t)
    {
        _mixing = _stalled = false; _dirty = true; if (_runs.Count == 0) { Position = 0; return; }
        t = Math.Clamp(t, 0, P.Length); Position = t; var r = RunAt(t)!;
        if (Act.Run != r && (Next.Run == r || Act.M.Path != r.C.Path && Next.Run is not null && Next.M.Path == r.C.Path)) { Act.M.Pause(true); _a = 1 - _a; }
        // Show blank space on the spare player, so the clip beside it stays loaded and ready.
        else if (r.C.Gap && Act.Run is { C.Gap: false }) { Act.M.Pause(true); _a = 1 - _a; }
        Put(Act, r, t); bool mix = NextOf(r) is { } n && t >= n.Start && n.Start < r.End;
        if (Playing && r.C.Freeze == 0 && !mix) Act.M.Pause(false); else Act.M.Pause(true);
        if (Playing && mix) _stalled = true; // both sides of the transition start together, in Tick
        _clockBase = t; _clock.Restart(); _wait = Playing ? Environment.TickCount64 + 600 : 0;
        foreach (var (k, v) in _aud.ToList()) { v.m.Pause(true); _aud[k] = (v.m, false); }
        if (!_scrub || mix) { Next.M.Pause(true); PrepareNext(); }
    }
    bool _scrub;
    public void Scrub(double t, bool done) { StopAt = null; _scrub = !done; Seek(t); }

    public void Play()
    {
        if (_runs.Count == 0) return;
        if (Position >= P.Length - 0.02) Seek(LoopRange?.a ?? 0);
        Playing = true; _clockBase = Position; _clock.Restart(); _wait = Environment.TickCount64 + 600; PrepareNext(); if (Act.Run is { } r && NextOf(r) is { } n && Position >= n.Start && n.Start < r.End) _stalled = true; else if (Act.Run?.C.Freeze == 0) Act.M.Pause(false); StateChanged?.Invoke();
    }
    /// <summary>Play a short stretch and stop, to show something off.</summary>
    public void Sample(double a, double b) { _scrub = false; Seek(Math.Max(0, a)); StopAt = Math.Min(b, P.Length); Play(); }
    public void Pause()
    {
        Playing = false; StopAt = null; _stalled = false; foreach (var d in _d) d.M.Pause(true); foreach (var v in _aud.Values) v.m.Pause(true); StateChanged?.Invoke();
    }
    public void Toggle() { if (Playing) Pause(); else Play(); }
    public void Step(int dir)
    {
        if (Playing) Pause(); if (_runs.Count == 0) return; _scrub = false;
        var c = RunAt(Position)!.C; if (c != _rest) c = P.Clips[Math.Max(0, P.IndexAt(Position))]; double f = 1 / c.Fps / c.Speed;
        Seek(Math.Clamp(Math.Round((Position + dir * f) / f) * f, 0, Math.Max(0, P.Length - f)));
    }

    double _shown = -1; (double, double) _size; bool _guide;
    /// <summary>The moment under the playhead, ready to draw.</summary>
    public Scene Moment()
    {
        var s = Scene.At(P, Position, P.Vertical, Exporter.Frame(P, 99999)); int Deck(Layer? l) => l is null ? -1 : Act.Run is { } r && l.Clip >= r.First && l.Clip <= r.Last ? _a : Next.Run is { } n && l.Clip >= n.First && l.Clip <= n.Last ? 1 - _a : -1;
        s.DeckA = Deck(s.A); s.DeckB = Deck(s.B); s.Guide = _guide; s.Look = Look; return s;
    }
    void Publish()
    {
        var size = (_host.ActualWidth, _host.ActualHeight); bool g = P.Vertical && Settings.Current.SafeZone; if (!_dirty && Position == _shown && size == _size && g == _guide) return; _dirty = false; _shown = Position; _size = size; _guide = g; var s = Moment(); if (_lost.Count > 0) { if (s.B is { } lb && _lost.Contains(P.Clips[lb.Clip].Path)) s.B = null; if (s.A is { } la && _lost.Contains(P.Clips[la.Clip].Path)) (s.A, s.B) = (null, null); }
        if (_crop is Clip c) { if (s.A is { } a && P.Clips[a.Clip] == c) { s.Edit = a.Box; s.EditClip = true; } else if (s.B is { } b && P.Clips[b.Clip] == c) { (s.DeckA, s.DeckB) = (s.DeckB, -1); s.A = b; s.B = null; s.Edit = b.Box; s.EditClip = true; } } else if (_crop is not null && s.A is not null) s.Edit = s.Over;
        if (Compare && P.Clips.Count > 0) { if (s.Edit is null) s.Before = s.Plain(false); else s.Raw = true; } _stage.Show(s);
    }

    /// <summary>Called once per screen refresh.</summary>
    public void Tick()
    {
        if (_runs.Count == 0 || Act.Run is not { } r) { if (_dirty) { _dirty = false; _stage.Show(new Scene { W = 1920, H = 1080, Vertical = P.Vertical }); } return; }
        if (Playing)
        {
            var n = NextOf(r); bool over = n is not null && n.Start < r.End - 1e-6;
            if (_stalled)
            {   // Waiting for the other side of a transition to be on its first frame.
                _clockBase = Position; _clock.Restart(); if (n is null || !over) _stalled = false; else { PrepareNext(); if (Next.Ready && Act.Ready) { _stalled = false; _mixing = true; if (r.C.Freeze == 0) Act.M.Pause(false); if (n.C.Freeze == 0) Next.M.Pause(false); Next.Gain = -1; } }
            }
            else if (r.C.Freeze > 0) { if (Act.Ready && !Waiting()) Position = _clockBase + _clock.Elapsed.TotalSeconds; else { _clock.Restart(); _clockBase = Position; } }
            else if (!Act.Busy && Act.M.Loaded) Position = Math.Max(r.Start, r.Start + (Act.M.Time - r.C.In) / r.C.Speed);

            if (StopAt is { } stop && Position >= stop) { double p = Position; Pause(); _scrub = false; Seek(p); Publish(); return; }
            if (LoopRange is { } lr && (Position >= lr.b - Math.Max(0.004, 0.55 / r.C.Fps / r.C.Speed) || lr.b >= P.Length - 0.05 && n is null && r.C.Freeze == 0 && Act.M.Eof && !Act.Busy)) { Seek(lr.a); return; }
            double half = 0.5 / r.C.Fps / r.C.Speed; bool ended = r.C.Freeze == 0 && Act.M.Eof && !Act.Busy;
            if (over && !_mixing && !_stalled && Position >= n!.Start - half)
            {
                if (Next.Run == n && Next.Ready) { _mixing = true; Next.Gain = -1; SetGain(Next, Position); if (n.C.Freeze == 0) Next.M.Pause(false); }
                else { Position = Math.Max(Position, n.Start); Act.M.Pause(true); _stalled = true; }
            }
            if (Position >= r.End - half || ended)
            {
                if (n is null) { Position = Math.Min(r.End, P.Length); Pause(); }
                else if (Next.Run == n && Next.Ready)
                {
                    var old = Act; bool mixed = _mixing; _a = 1 - _a; _mixing = false; Position = mixed ? Math.Max(r.End, n.C.Freeze == 0 && Act.M.Loaded ? n.Start + (Act.M.Time - n.C.In) / n.C.Speed : r.End) : n.Start; _clockBase = Position; _clock.Restart(); Act.Gain = -1; Act.At = double.NaN; SetGain(Act, Position);
                    if (n.C.Freeze == 0) Act.M.Pause(false); old.M.Pause(true); old.At = double.NaN; PrepareNext();
                }
                else { Position = r.End - 1e-4; Act.M.Pause(true); PrepareNext(); if (!(Next.Busy || Next.Ready)) Seek(n.Start); }
            }
            SetGain(Act, Position); if (_mixing) SetGain(Next, Position);
        }
        Publish(); TickAudio();
    }

    long _wait;
    /// <summary>With no video to keep time, the clock starts once the sound under the red line is loaded, so its first moment isn't cut off. Never for long.</summary>
    bool Waiting()
    {
        if (_wait == 0) return false; if (Environment.TickCount64 < _wait && Sounds.Any(a => Position >= a.Start && Position < a.End - 0.01 && !(_aud.TryGetValue(a, out var v) && v.ready))) return true; _wait = 0; return false;
    }
    void TickAudio()
    {
        bool check = Math.Abs(Position - _lastDrift) > 1; if (check) _lastDrift = Position;
        bool moving = Playing && !_stalled && _wait == 0 | Act.Run is { C.Freeze: 0 } && Act.Ready | !Act.M.Paused;
        foreach (var a in Sounds)
        {
            bool near = Position > a.Start - 4 && Position < a.End;
            if (!_aud.TryGetValue(a, out var v))
            {
                if (!near) continue;
                var m = new Mpv(IntPtr.Zero); if (_out is not null) m.Set("audio-device", _out); v = (m, false); _aud[a] = v;
                m.Restarted += () => { if (_aud.TryGetValue(a, out var x)) _aud[a] = (x.m, true); };
                m.Load(a.Path, a.In + Math.Max(0, Position - a.Start)); continue;
            }
            bool inside = Position >= a.Start && Position < a.End - 0.01; double src = a.In + Math.Max(0, Position - a.Start);
            if (inside && moving)
            {
                v.m.SetGain(Master * a.Volume * Fade.At(Position - a.Start, a.Length, a.FadeIn, a.FadeOut));
                if (v.m.Paused)
                {
                    if (!v.ready && !v.m.Seeking || v.ready && Math.Abs(v.m.Time - src) > 0.05 && Position - a.Start > 0.05) { _aud[a] = (v.m, false); v.m.Seek(src + 0.05); v.m.Pause(false); }
                    else if (v.ready) v.m.Pause(false);
                }
                else if (check && !v.m.Seeking && Math.Abs(v.m.Time - src) > 0.09) v.m.Seek(src);
            }
            else
            {
                if (!v.m.Paused) { v.m.Pause(true); _aud[a] = (v.m, false); }
                else if (near && !v.ready && !v.m.Seeking && v.m.Loaded) v.m.Seek(src);
            }
        }
    }

    public string Debug() => $"deck={_a} ready={Act.Ready} busy={Act.Busy} mt={Act.M.Time:0.000} mpaused={Act.M.Paused} next={(Next.Run is null ? "-" : Next.Run.Start.ToString("0.000"))}/{Next.Ready}/{Next.M.Time:0.000} mix={_mixing} aud={string.Join(",", _aud.Values.Select(v => (v.m.Paused ? "P" : "R") + v.m.Time.ToString("0.00")))} drop={Act.M.Get("frame-drop-count")}/{Act.M.Get("decoder-frame-drop-count")} hw={Act.M.Get("hwdec-current")} frames={_stage.Frames(0)}/{_stage.Frames(1)} draws={_stage.Draws} ms={_stage.LastMs:0.0} win={_stage.Window} err={_stage.Error}";
    public string? Prop(string n) => Act.M.Get(n);
    public void Screenshot(string file)
    {
        if (_stage.Grab(Moment()) is not { } g) return; for (int i = 0; i < g.rgba.Length; i += 4) { (g.rgba[i], g.rgba[i + 2]) = (g.rgba[i + 2], g.rgba[i]); g.rgba[i + 3] = 255; }
        var b = System.Windows.Media.Imaging.BitmapSource.Create(g.w, g.h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, g.rgba, g.w * 4); var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var f = File.Create(file); e.Save(f);
    }
    /// <summary>Let go of files so they can be renamed, moved or deleted.</summary>
    public void Release(string path)
    {
        foreach (var d in _d) if (d.M.Path == path) { d.M.Unload(); d.Run = null; d.Ready = false; d.Busy = false; d.At = double.NaN; }
        foreach (var k in _aud.Keys.Where(k => k.Path == path).ToList()) { _aud[k].m.Dispose(); _aud.Remove(k); }
    }
    public void Dispose() { _stage?.Dispose(); foreach (var d in _d) d?.M.Dispose(); foreach (var v in _aud.Values) v.m.Dispose(); }
}
