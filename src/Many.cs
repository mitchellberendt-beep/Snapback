using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>Several pieces picked at once: Ctrl and click for one at a time, Shift and click for everything in between, across tracks too.</summary>
public sealed partial class Timeline
{
    object? _one, _anchor; readonly HashSet<object> _many = [];
    /// <summary>What was clicked last. Setting it leaves only that picked.</summary>
    public object? Selected { get => _one; set { _one = value; _many.Clear(); _anchor = null; if (value is AudioClip or Clip { Gap: false }) { _many.Add(value); _anchor = value; } } }
    public bool Many => _many.Count > 1; public int Count => _many.Count; public bool IsPicked(object? o) => o is not null && (_one == o || _many.Contains(o));
    public List<Clip> PickedClips => P.Clips.Where(_many.Contains).ToList(); public List<AudioClip> PickedSounds => P.Audio.Where(_many.Contains).OrderBy(a => a.Start).ToList();
    IEnumerable<object> Pieces => P.Clips.Where(c => !c.Gap).Concat<object>(P.Audio); public bool AllPicked => _many.Count > 0 && Pieces.All(_many.Contains);

    public void Pick(IEnumerable<object> l, object? last = null)
    {
        var n = l.ToList(); _many.Clear(); foreach (var o in n) _many.Add(o); _one = last is not null && _many.Contains(last) ? last : n.LastOrDefault(); if (_anchor is null || !_many.Contains(_anchor)) _anchor = _one; Told();
    }
    public void PickAll() => Pick(Pieces);
    /// <summary>Forget pieces that are no longer there.</summary>
    public void Prune() { var here = Pieces.ToHashSet(); _many.RemoveWhere(o => !here.Contains(o)); if ((_one is AudioClip or Snapback.Clip) && !here.Contains(_one) && !(_one is Clip { Gap: true } g && P.Clips.Contains(g))) _one = _many.LastOrDefault(); if (_anchor is not null && !here.Contains(_anchor)) _anchor = null; }
    /// <summary>Picking pieces puts a highlight away, so it is always clear what an action works on.</summary>
    void Told() { if (Range is not null) { Range = null; RangeChanged?.Invoke(); } InvalidateVisual(); SelectionChanged?.Invoke(); }

    // ---- clicks
    bool Shifted => FakeShift || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift); object? _hit; bool _hitRange, _hitAdd, _grp;
    /// <summary>Where a piece is: its row (0 is the picture with its sound, then each row of added audio) and its time. Clips that overlap meet in the middle.</summary>
    (int row, double a, double b) Place(object o)
    {
        if (o is AudioClip s) return (1 + _row.GetValueOrDefault(s), s.Start, s.End); var c = (Clip)o; int i = P.Clips.IndexOf(c); double at = P.StartOf(i); return (0, at + c.Over / 2, at + c.Length - (i + 1 < P.Clips.Count ? P.Clips[i + 1].Over / 2 : 0));
    }
    object? PieceAt(Point p)
    {
        if (p.Y < Top) return null; if (!Slim && p.Y >= MusicY) return P.Audio.LastOrDefault(a => RA(a).Contains(p)); double t = (p.X + Scroll) / Pps; return P.Clips.Find(c => !c.Gap && Place(c) is var q && t >= q.a && t < q.b);
    }
    void Toggle(object o) { if (!_many.Remove(o)) { _many.Add(o); _one = o; } else if (_one == o || !_many.Contains(_one!)) _one = _many.LastOrDefault(); if (_many.Count == 1) _one = _many.First(); _anchor = o; Told(); }
    void PickTo(object o, bool add)
    {
        var from = _anchor is not null && Pieces.Contains(_anchor) ? _anchor : o; var (r1, a1, b1) = Place(from); var (r2, a2, b2) = Place(o); int lo = Math.Min(r1, r2), hi = Math.Max(r1, r2); double a = Math.Min(a1, a2), b = Math.Max(b1, b2);
        var l = Pieces.Where(x => x == o || x == from || Place(x) is var q && q.row >= lo && q.row <= hi && Math.Min(q.b, b) - Math.Max(q.a, a) > 0.004).ToList(); _anchor = from; Pick(add ? _many.Union(l) : l, o);
    }

    // ---- moving them together
    sealed record Spot(Clip C, double Over, double At, bool Mine); List<Clip> _g0 = []; List<Spot> _gs = []; Dictionary<AudioClip, double> _ga = []; double _gLo, _gHi; bool _gSwap, _gOn;
    /// <summary>The picked clips, with the blank space between two that follow each other.</summary>
    public List<Clip> Block() { var l = new List<Clip>(); var wait = new List<Clip>(); bool on = false; foreach (var c in P.Clips) { if (c.Gap) { if (on) wait.Add(c); continue; } on = _many.Contains(c); if (on) { l.AddRange(wait); l.Add(c); } wait.Clear(); } return l; }
    void GroupStart()
    {
        _gOn = true; _g0 = [.. P.Clips]; _gs = []; for (int i = 0; i < P.Clips.Count; i++) if (!P.Clips[i].Gap) _gs.Add(new(P.Clips[i], P.Clips[i].Over, P.StartOf(i), _many.Contains(P.Clips[i]))); _ga = PickedSounds.ToDictionary(a => a, a => a.Start);
        _gLo = -_gs.Where(s => s.Mine).Select(s => s.At).Concat(_ga.Values).Min(); _gHi = double.MaxValue; for (int k = 1; k < _gs.Count; k++) { var (p, n) = (_gs[k - 1], _gs[k]); if (p.Mine == n.Mine) continue; double room = n.At - p.At - p.C.Length; if (n.Mine) _gLo = Math.Max(_gLo, -room); else _gHi = Math.Min(_gHi, room); }
    }
    void GroupBack() { P.Clips = [.. _g0]; foreach (var s in _gs) s.C.Over = s.Over; foreach (var (a, t) in _ga) a.Start = t; }
    /// <summary>Into blank space they slide, spacing and all. Past the middle of another clip they change places with it, like one clip does.</summary>
    void GroupMove(Point p, double dt)
    {
        if (!_gOn) GroupStart(); GroupBack(); _insert = -1; _gSwap = false; bool film = _gs.Any(s => s.Mine); double d = GroupSnap(dt); if (film) d = Math.Round(d * Fps0) / Fps0;
        double to = _gLo > _gHi ? 0 : Math.Clamp(d, _gLo, _gHi); if (Math.Abs(d) < Math.Abs(d - to)) to = 0; if (Math.Abs(to - d) > 1e-6) _snapX = -1;
        if (film && Math.Abs(to - d) > 1e-6 && InsertAt(p.X) is var at && Swapped(at) is { } n) { _gSwap = true; GroupPut(n); P.Clips = [.. _g0]; foreach (var s in _gs) s.C.Over = s.Over; _insert = at; }
        else if (Math.Abs(to) > 1e-6)
        {
            if (film) { var l = new List<Clip>(); double t = 0; Spot? was = null; foreach (var s in _gs) { double a = s.At + (s.Mine ? to : 0); if (was is not null && was.Mine == s.Mine && s.Over > 0) s.C.Over = s.Over; else { s.C.Over = 0; if (a - t >= 0.5 / s.C.Fps) l.Add(Project.NewGap(a - t, s.C.Fps)); } l.Add(s.C); t = a + s.C.Length; was = s; } P.Clips = l; }
            foreach (var (a, t) in _ga) a.Start = Math.Max(0, t + to);
        }
        Changing?.Invoke();
    }
    /// <summary>The order with the picked clips gathered at a place, or null when that changes nothing.</summary>
    List<Clip>? Swapped(int at) { var mine = Block(); var n = _g0.Take(at).Where(c => !mine.Contains(c)).Concat(mine).Concat(_g0.Skip(at).Where(c => !mine.Contains(c))).ToList(); return n.Where(c => !c.Gap).SequenceEqual(_g0.Where(c => !c.Gap)) ? null : n; }
    void GroupPut(List<Clip> n)
    {
        var mine = Block(); for (int i = 0; i < n.Count; i++) { int was = _g0.IndexOf(n[i]); if (i == 0 || was == 0 || _g0[was - 1] != n[i - 1]) n[i].Over = 0; } P.Clips = n; int last = n.IndexOf(mine[^1]);
        if (last + 1 < n.Count && n[last + 1].Gap) { int first = n.IndexOf(mine[0]); double left = n[last + 1].Freeze - (P.StartOf(last) + n[last].Length - P.StartOf(first)); var fps = n[last + 1].Fps; n.RemoveAt(last + 1); if (left >= 0.5 / fps) n.Insert(last + 1, Project.NewGap(left, fps)); }
        var at = _gs.Where(s => s.Mine).Select(s => (s.At, P.StartOf(n.IndexOf(s.C)))).ToList(); foreach (var (a, t) in _ga) a.Start = Carry(t, at);
    }
    /// <summary>A sound goes along with the clip it starts under.</summary>
    public static double Carry(double t, List<(double was, double now)> l) { if (l.Count == 0) return t; var k = l.FindLastIndex(x => x.was <= t + 0.001); var (w, n) = l[Math.Max(0, k)]; return Math.Max(0, n + t - w); }
    double GroupSnap(double dt)
    {
        _snapX = -1; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return dt; var to = new List<double> { 0, _start0 }; to.AddRange(P.Markers.Select(m => m.T)); foreach (var s in _gs) if (!s.Mine) { to.Add(s.At); to.Add(s.At + s.C.Length); } foreach (var a in P.Audio) if (!_ga.ContainsKey(a)) { to.Add(a.Start); to.Add(a.End); }
        double best = 8 / Pps, hit = dt; foreach (var e in _gs.Where(s => s.Mine).SelectMany(s => new[] { s.At, s.At + s.C.Length }).Concat(_ga.SelectMany(a => new[] { a.Value, a.Value + a.Key.Length }))) foreach (var t in to) if (Math.Abs(e + dt - t) < best) { best = Math.Abs(e + dt - t); hit = t - e; _snapX = t; } return hit;
    }
    /// <summary>Let go. True when something moved.</summary>
    bool GroupDrop() { if (!_gOn) return false; _gOn = false; int at = _insert; _insert = -1; if (_gSwap) { foreach (var (a, t) in _ga) a.Start = t; if (Swapped(at) is { } n) GroupPut(n); _gSwap = false; return true; } return !P.Clips.SequenceEqual(_g0) || _ga.Any(a => Math.Abs(a.Key.Start - a.Value) > 1e-6); }

    static readonly Pen SelBack = Pn("#D0101622", 5);
    void DrawPick(DrawingContext d, Rect r, double round = 3) { var q = new Rect(r.Left + 1.5, r.Top + 1.5, Math.Max(1, r.Width - 3), r.Height - 3); d.DrawRoundedRectangle(null, SelBack, q, round, round); d.DrawRoundedRectangle(Many ? SelFill : null, SelPen, q, round, round); }
    void DrawCount(DrawingContext d, double W) { if (!Many || Range is not null) return; var n = Tx($"{Count} selected", 11, Brushes.Black, Bold); double w = n.Width + 16; d.DrawRoundedRectangle(Amber, null, new Rect(W - w - 6, 4, w, 18), 5, 5); d.DrawText(n, new Point(W - w + 2, 13 - n.Height / 2)); }

    // ---- zoom
    /// <summary>Wider or tighter around the red line, which stays where it is on the screen. If it was out of sight, it comes to the middle.</summary>
    public void ZoomBy(double f) { double x = X(Position), w = ActualWidth; if (x < 0 || x > w) x = w / 2; double least = Total > 0 && w > 90 ? Math.Clamp((w - 40) / Total / 2, 0.02, 2000) : 0.02; Pps = Math.Clamp(Pps * f, Math.Min(Pps, least), 2400); Scroll = Position * Pps - x; Sync(); InvalidateVisual(); _head.InvalidateVisual(); }
}

/// <summary>What can be done with several pieces at once. Each is one step to undo.</summary>
public partial class MainWindow
{
    static bool _heldMany; static string Pieces(int clips, int sounds) => string.Join(", ", new[] { clips == 0 ? "" : clips == 1 ? "1 clip" : $"{clips} clips", sounds == 0 ? "" : sounds == 1 ? "1 sound" : $"{sounds} sounds" }.Where(s => s.Length > 0));
    /// <summary>Everything is picked first. Once more highlights it instead.</summary>
    void PickAll() { if (_p.Clips.Count(c => !c.Gap) + _p.Audio.Count > 1 && !Line.AllPicked) Line.PickAll(); else LightAll(); }
    void DeleteMany(bool blank)
    {
        double pos = Eng?.Position ?? 0; var l = Line.PickedClips; foreach (var a in Line.PickedSounds) _p.Audio.Remove(a); if (blank) foreach (var c in l) _p.Hole(c); else pos = _p.RemoveAll(l, pos); Line.Selected = null; Commit(pos);
    }
    (List<Clip> clips, List<AudioClip> sounds) CopyMany()
    {
        var from = Line.Block(); var l = from.Select(c => c.Copy()).ToList(); for (int i = 0; i < l.Count; i++) { int was = _p.Clips.IndexOf(from[i]); if (i == 0 || _p.Clips[was - 1] != from[i - 1]) l[i].Over = 0; }
        var t = new Project { Clips = l }; var at = from.Select((c, i) => (_p.StartOf(_p.Clips.IndexOf(c)), t.StartOf(i))).ToList(); var s = Line.PickedSounds; double first = s.Count > 0 ? s[0].Start : 0;
        return (l, s.Select(a => { var c = a.Copy(); c.Start = at.Count > 0 ? Timeline.Carry(a.Start, at) : a.Start - first; return c; }).ToList());
    }
    /// <summary>Put copies in at a time, or before a clip, and leave them picked.</summary>
    void PutMany(List<Clip> clips, List<AudioClip> sounds, double t, int before = -1)
    {
        var l = clips.Select(c => c.Copy()).ToList(); var s = sounds.Select(a => a.Copy()).ToList();
        if (l.Count > 0) { l[0].Over = 0; if (before < 0) _p.PadTo(t, l[0].Fps); double was = _p.VideoLength; int i = before < 0 ? _p.SplitAt(t) : before; if (i < _p.Clips.Count) _p.Clips[i].Over = 0; t = i < _p.Clips.Count ? _p.StartOf(i) : _p.VideoLength; _p.Clips.InsertRange(i, l); _p.Ripple(t, _p.VideoLength - was); }
        foreach (var a in s) a.Start += t; _p.Audio.AddRange(s); Line.Pick(l.Where(c => !c.Gap).Concat<object>(s)); Commit(t);
    }
    void AgainMany() { var (l, s) = CopyMany(); if (l.Count > 0) PutMany(l, s, 0, _p.Clips.IndexOf(Line.PickedClips[^1]) + 1); else PutMany(l, s, Line.PickedSounds.Max(a => a.End)); }
    void PasteMany()
    {
        if (_held.Any(c => !c.Gap && !System.IO.File.Exists(c.Path)) || _heldSound.Any(a => !System.IO.File.Exists(a.Path))) { Say("Something you copied was moved or deleted.", true); return; }
        while (_p.TrackOn.Count < 8) _p.TrackOn.Add(false); while (_p.TrackVol.Count < 8) _p.TrackVol.Add(1); for (int i = 0; i < _held.Count; i++) if (!_held[i].Gap) _p.Match(_held[i], SoundName, _held.Take(i)); PutMany(_held, _heldSound, Math.Min(Eng?.Position ?? 0, _held.Count > 0 ? _p.Length : double.MaxValue));
    }
    /// <summary>Split the picked pieces the red line goes through.</summary>
    void SplitMany(double t)
    {
        var all = Line.PickedClips.Concat<object>(Line.PickedSounds).ToList(); int n = all.Count; foreach (var a in Line.PickedSounds) if (t > a.Start + 0.02 && t < a.End - 0.02) all.Add(_p.Cut(a, t));
        if (_p.ClipAt(t) is { } c && all.Contains(c)) { int had = _p.Clips.Count, i = _p.SplitAt(t); if (_p.Clips.Count > had) all.Add(_p.Clips[i]); } if (all.Count == n) { Say("The red line isn't on any of the selected pieces."); return; } Line.Pick(all); Commit(t);
    }
    void FadeMany(bool start, bool picture)
    {
        var cs = Line.PickedClips; var ss = picture ? [] : Line.PickedSounds; double Now(Clip c) => picture ? start ? c.ShowIn : c.ShowOut : start ? c.FadeIn : c.FadeOut; bool off = cs.All(c => Now(c) > 0) && ss.All(a => (start ? a.FadeIn : a.FadeOut) > 0);
        foreach (var c in cs) { double v = off ? 0 : Now(c) > 0 ? Now(c) : Math.Min(0.5, c.Length / 3); if (picture) { if (start) c.ShowIn = v; else c.ShowOut = v; } else if (start) c.FadeIn = v; else c.FadeOut = v; }
        foreach (var a in ss) { double v = off ? 0 : Math.Min(0.5, a.Length / 3); if (start) a.FadeIn = v; else a.FadeOut = v; } Commit();
    }
    void MuteMany() { bool off = Line.PickedClips.All(c => c.Volume <= 0.001) && Line.PickedSounds.All(a => a.Volume <= 0.001); foreach (var c in Line.PickedClips) c.Volume = off ? 1 : 0; foreach (var a in Line.PickedSounds) a.Volume = off ? 1 : 0; Commit(); }
    void SpeedMany(double s) { foreach (var c in Line.PickedClips) if (c.Freeze == 0) c.Speed = s; Commit(); }
    void ZoomMany(double z) { foreach (var c in Line.PickedClips) { c.Crop.Clear(); c.Zoom = z; } Commit(); }
    void FxMany(FxDef d) { var l = Line.PickedClips; if (l.All(c => c.Fx.Any(f => f.Type == d.Id))) foreach (var c in l) c.Fx.RemoveAll(f => f.Type == d.Id); else { foreach (var c in l) if (c.Fx.All(f => f.Type != d.Id)) c.Fx.Add(d.New()); _p.NoFx = false; Used(d.Id); } Commit(); }
    /// <summary>Give every picked clip the crop or the effects of the one that was clicked last. Keys keep their place from the start of the clip.</summary>
    void SameMany(bool crop)
    {
        if (Line.Selected is not Clip { Gap: false } src) return; foreach (var c in Line.PickedClips.Where(c => c != src)) { var n = src.Copy(); void At(Pin k) => k.T = c.KeyTime(src.KeyLocal(k.T)); if (crop) { foreach (var k in n.Crop) At(k); c.Crop = n.Crop; (c.Zoom, c.ZoomX, c.ZoomY, c.Pan) = (src.Zoom, src.ZoomX, src.ZoomY, src.Pan); } else { foreach (var k in n.Fx.SelectMany(f => f.Keys)) At(k); c.Fx = n.Fx; } } Commit();
    }
    /// <summary>Picked clips that touch the picked clip before them.</summary>
    List<Clip> JoinsMany() => _p.Clips.Where((c, i) => i > 0 && !c.Gap && !_p.Clips[i - 1].Gap && Line.IsPicked(c) && Line.IsPicked(_p.Clips[i - 1])).ToList();
    void TransMany(string? id) { int no = 0; foreach (var c in JoinsMany()) if (id is null) { c.Over = 0; c.Trans = "fade"; c.Sound = null; } else if (!_p.Join(_p.Clips.IndexOf(c), id, Trans.Of(id).Length)) no++; Commit(); if (no > 0) Say(no == 1 ? "One pair of clips was too short for a transition." : $"{no} pairs of clips were too short for a transition."); }

    List<object> FxItemsMany() { var l = Line.PickedClips; return FxDef.All.Select(d => (object)Ui.Item(d.Icon, d.Name, null, () => FxMany(d), true, l.All(c => c.Fx.Any(f => f.Type == d.Id)))).ToList(); }
    List<object> TransItemsMany() { var j = JoinsMany(); return [.. Trans.All.Select(t => (object)Ui.Item(t.Icon, t.Name + (t.Sound.Length > 0 ? "   ♪" : ""), null, () => TransMany(t.Id), true, j.All(c => c.Over > 0 && c.Trans == t.Id))), new Separator(), Ui.Item("\uE74D", "Remove the transitions", null, () => TransMany(null), j.Any(c => c.Over > 0))]; }

    /// <summary>The right-hand panel while several pieces are picked.</summary>
    void ManyPanel(Action<string> head)
    {
        var cs = Line.PickedClips; var ss = Line.PickedSounds; bool any = cs.Count > 0; static string Pc(double v) => v <= 0.001 ? "Muted" : $"{v * 100:0}%"; static string Po(double v) => $"{v * 100:0}%"; const string NoPic = "Only for clips with a picture. None are selected.";
        var top = new DockPanel(); var x = new Button { Style = (Style)FindResource("Icon"), Content = "\uE711", FontSize = 12.5, ToolTip = "Clear the selection  (Esc)", Padding = new Thickness(6) }; x.Click += (_, _) => { Line.Selected = null; Line.InvalidateVisual(); BuildProps(); }; DockPanel.SetDock(x, Dock.Right); top.Children.Add(x); var t = Ui.Text($"{Line.Count} selected  ·  {Pieces(cs.Count, ss.Count)}", false, 15); t.FontWeight = FontWeights.SemiBold; t.VerticalAlignment = VerticalAlignment.Center; t.Foreground = Ui.B("#F2C14E"); top.Children.Add(t); Props.Children.Add(top);
        UniformGrid G(int n = 2) { var g = new UniformGrid { Columns = n, Margin = new Thickness(-2, 2, -2, 0) }; Props.Children.Add(g); return g; }
        ButtonBase B(Panel to, string icon, string text, string tip, Action a, string? no = null, bool? check = null) { var b = Act(to, icon, text, no ?? tip, a, no is null, check); ToolTipService.SetShowOnDisabled(b, true); if (icon.Length == 0) b.Padding = new Thickness(1, 6, 1, 6); return b; }
        void Sl(string label, double max, List<double> now, Func<double, string> fmt, Action<double> set) { var (_, v) = Slide(label, 0, max, now[0], fmt, set, 1, 1); if (now.Any(n => Math.Abs(n - now[0]) > 0.004)) v.Text = "Mixed"; }
        var cut = G(); B(cut, "\uE74D", "Remove", "Take them out and close the gaps  (Delete)", () => DeleteMany(false)); B(cut, "\uE75C", "Leave blank", "Take them out and leave blank space  (Shift+Delete)", () => DeleteMany(true)); B(cut, "\uE8C8", "Duplicate", "Put a copy straight after the last one", AgainMany); B(cut, "\uE8C8", "Copy", "Then Ctrl+V puts them in at the red line  (Ctrl+C)", () => CopyLit());
        head("Sound"); Sl("Volume", 2, [.. cs.Select(c => c.Volume), .. ss.Select(a => a.Volume)], Pc, v => { foreach (var c in cs) c.Volume = v; foreach (var a in ss) a.Volume = v; }); bool quiet = cs.All(c => c.Volume <= 0.001) && ss.All(a => a.Volume <= 0.001); var snd = G(3); B(snd, "", "Mute", "Silence all of them", MuteMany, null, quiet); B(snd, "", "Fade in", "Bring the sound up at the start of each. Again takes it off", () => FadeMany(true, false)); B(snd, "", "Fade out", "Take the sound down at the end of each. Again takes it off", () => FadeMany(false, false));
        var go = cs.Where(c => c.Freeze == 0).ToList(); head("Speed" + (go.Select(c => Math.Round(c.Speed, 2)).Distinct().Count() > 1 ? "  ·  mixed" : "")); var sp = G(6); foreach (var s in new[] { 0.25, 0.5, 1, 1.5, 2, 4 }) B(sp, "", $"{s:0.##}×", "Speed of each clip", () => SpeedMany(s), go.Count == 0 ? any ? "A freeze frame has no speed." : "Only for clips with a picture. Added sounds keep their speed." : null, go.Count > 0 && go.All(c => c.Speed == s));
        head("Picture"); if (any) Sl("Opacity", 1, [.. cs.Select(c => c.Opacity)], Po, v => { foreach (var c in cs) c.Opacity = v; }); string? np = any ? null : NoPic; var sh = G(); B(sh, "", "Fade from black", "Bring the picture up at the start of each. Again takes it off", () => FadeMany(true, true), np); B(sh, "", "Fade to black", "Take the picture down at the end of each. Again takes it off", () => FadeMany(false, true), np);
        var z = G(4); foreach (var k in new[] { 1, 1.25, 1.5, 2 }) B(z, "", k == 1 ? "Full" : $"{k:0.##}×", k == 1 ? "No zoom" : "Punch in", () => ZoomMany(k), np, any && cs.All(c => c.Crop.Count == 0 && Math.Abs(c.Zoom - k) < 0.01));
        var fx = G(); B(fx, "\uE790", "Effects…", "Put an effect on all of them, or take it off", () => Ui.Popup(FxItemsMany()), np); B(fx, "\uE8AB", "Transitions…", "Between the selected clips that touch", () => Ui.Popup(TransItemsMany()), np ?? (JoinsMany().Count == 0 ? "None of the selected clips touch each other." : null));
        string? one = np ?? (cs.Count < 2 ? "Select another clip to copy it to." : Line.Selected is Clip ? null : "Ctrl+click the clip to copy from last."); string from = Line.Selected is Clip f ? System.IO.Path.GetFileNameWithoutExtension(f.Path) : ""; B(fx, "\uE7A8", "Same crop", $"Give them all the crop and zoom of the clip you clicked last ({from})", () => SameMany(true), one); B(fx, "\uE790", "Same effects", $"Give them all the effects of the clip you clicked last ({from})", () => SameMany(false), one);
        var n = Caps.Note(Ui.Text("Drag any of them to move them together. Ctrl+click adds or takes away one, Shift+click picks everything in between.", true, 12)); n.TextWrapping = TextWrapping.Wrap; n.Margin = new Thickness(0, 12, 0, 0); Props.Children.Add(n);
    }
    /// <summary>The same on a right-click.</summary>
    List<object> ManyMenu()
    {
        bool any = Line.PickedClips.Count > 0, go = Line.PickedClips.Any(c => c.Freeze == 0); return [Ui.Item("\uE74D", $"Delete {Line.Count} and close the gaps", "Del", () => DeleteMany(false)), Ui.Item("\uE75C", "Remove and leave blank space", "Shift+Del", () => DeleteMany(true)), Ui.Item("\uE8C6", "Split at the red line", "S", Split), new Separator(),
            Ui.Item("\uE8C8", "Copy", "Ctrl+C", () => CopyLit()), Ui.Item("\uE8C6", "Cut", "Ctrl+X", () => { if (CopyLit()) DeleteMany(false); }), Ui.Item("\uE8C8", "Duplicate", null, AgainMany), new Separator(),
            Ui.Item("\uE74F", "Mute or unmute", null, MuteMany), Ui.Item("\uE995", "Fade sound in", null, () => FadeMany(true, false)), Ui.Item("\uE992", "Fade sound out", null, () => FadeMany(false, false)), Ui.Item("\uE995", "Fade picture in from black", null, () => FadeMany(true, true), any), Ui.Item("\uE992", "Fade picture out to black", null, () => FadeMany(false, true), any), new Separator(),
            Ui.Sub("\uEC4A", "Speed", new[] { 0.25, 0.5, 0.75, 1, 1.5, 2, 4 }.Select(s => (object)Ui.Item("", $"{s:0.##}×", null, () => SpeedMany(s), go))), Ui.Sub("\uE8A3", "Punch-in zoom", new[] { 1, 1.25, 1.5, 2, 3 }.Select(z => (object)Ui.Item("", z == 1 ? "Off" : $"{z:0.##}×", null, () => ZoomMany(z), any))), .. any ? new object[] { Ui.Sub("\uE790", "Effects", FxItemsMany()) } : [], .. JoinsMany().Count > 0 ? new object[] { Ui.Sub("\uE8AB", "Transitions between them", TransItemsMany()) } : [], new Separator(), Ui.Item("\uE8B3", "Select everything", "Ctrl+A", () => Line.PickAll()), Ui.Item("\uE711", "Clear the selection", "Esc", () => { Line.Selected = null; Line.InvalidateVisual(); BuildProps(); })];
    }
}
