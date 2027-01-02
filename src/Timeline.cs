using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>A transition picked on the timeline, named by the clip it leads into.</summary>
public sealed record TransSel(Clip B);

/// <summary>The Vegas-style timeline: ruler, video lane, one lane per game audio track, and imported audio.</summary>
public sealed partial class Timeline : FrameworkElement
{
    public const double RulerH = 26, VideoH = 68, MusicH = 42, HeadH = 20;
    /// <summary>The lane for whatever is laid over the whole video. Only there when it is needed.</summary>
    /// <summary>What lies over the whole video, one row each: the crop (null), then every effect.</summary>
    public List<Fx?> Overs => (ShowOver || P.Crop.Count > 0 ? new Fx?[] { null } : []).Concat(P.Fx.Where(f => FxDef.Of(f.Type) is not null)).ToList(); public const double OverRow = 23; public double OverH => Overs.Count is var n && n > 0 ? n * OverRow + 3 : 0; public bool ShowOver; double Top => RulerH + OverH; public object? CropOn; public string? OverOn;
    internal void Poke(int row) => OverTool?.Invoke(Overs[row] is null ? "crop" : "fx", Overs[row]); internal void PokeClip(Clip c, string tool) { Selected = c; SelectionChanged?.Invoke(); ClipTool?.Invoke(c, tool); }
    static readonly Pen OverPen = new(new SolidColorBrush(Color.FromRgb(0xF7, 0xCE, 0x6E)), 1.5); public event Action<Clip, string>? ClipTool; public event Action<string, object?>? OverTool;
    /// <summary>Only the picture lane, for trimming a clip in View. Pieces stay in order and next to each other, and dragging an edge closes up behind it.</summary>
    public bool Slim; double _scroll0;
    bool[] _has = new bool[Project.MostRows]; /// <summary>Rows without sound in any clip take no space.</summary>
    public bool HasRow(int i) => i >= 0 && i < _has.Length && _has[i]; public double LaneH(int i) => Slim || !HasRow(i) ? 0 : Wave(i) ? 40 : 22; double LaneY(int i) { double y = 0; for (int k = 0; k < i; k++) y += LaneH(k); return y; }
    /// <summary>Whether a track shows its waveform.</summary>
    public Func<int, bool> Wave = i => i == 0; public int Lanes;
    public Project P = new(); public double Pps = 40, Scroll, Position; public (double a, double b)? Range; public ScrollBar? Bar;

    public event Action<double, bool>? Scrub; public event Action? SelectionChanged, Changing, Committed, RangeChanged; public event Action<object?, double>? Menu; public event Action<string[], double, bool>? Dropped;
    /// <summary>While an edge is dragged, the timeline time worth showing in the preview.</summary>
    public event Action<double>? Peek;

    enum M { None, Pick, Mark, OKey, OBar, Crop, Fx, Scrub, Range, Move, L, R, StretchL, Stretch, FI, FO, AMove, AL, AR, AFI, AFO, VI, VO }
    M _m; Point _down; Clip? _c, _c0; AudioClip? _a, _a0; Pin? _k; Marker? _mk; double _ov, _ovn, _k0; Clip? _pv, _nx; int _insert = -1; double _dragX, _snapX = -1, _rangeFrom, _start0; bool _moved; double _gl, _gr; bool _last; double _at0; double _dropX = -1; bool _dropAudio;
    readonly Dictionary<string, string> _keys = new(); readonly HashSet<string> _asked = []; readonly Dictionary<string, Wave?> _waves = new();
    readonly Head _head;

    public Timeline() { ClipToBounds = true; AllowDrop = true; Focusable = false; _head = new Head(this); AddVisualChild(_head); Loaded += (_, _) => { if (Window.GetWindow(this) is { } w) { w.PreviewKeyDown -= CtrlKey; w.PreviewKeyDown += CtrlKey; w.PreviewKeyUp -= CtrlKey; w.PreviewKeyUp += CtrlKey; } }; }
    sealed class Head(Timeline t) : FrameworkElement
    {
        static readonly Brush Red = Ui.Fix("#F05B4F"), Lit = Ui.Fix("#FF8557");
        protected override void OnRender(DrawingContext d) { if (t.Band(t._over) is { Height: > 0 } o) d.DrawRectangle(t._overB, null, o); t.DrawTake(d); double x = Math.Round(t.X(t.Position)) + 0.5; if (x < -8 || x > t.ActualWidth + 8) return; var red = t._hot ? Lit : Red; double w = t._hot ? 2.5 : 1.5; d.DrawRectangle(red, null, new Rect(x - w / 2, 0, w, t.ActualHeight)); d.DrawGeometry(red, null, Geometry.Parse($"M{Mpv.N(x - 6)},0 L{Mpv.N(x + 6)},0 L{Mpv.N(x + 6)},8 L{Mpv.N(x)},15 L{Mpv.N(x - 6)},8 Z")); }
    }
    // The track under the mouse lights up a little: 0 is the picture, then each sound track, then the added audio.
    int _over = -1; readonly SolidColorBrush _overB = new(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)); internal int OverTrack => _over;
    Rect Band(int i) => i < 0 ? Rect.Empty : i == 0 ? new(0, Top, ActualWidth, VideoH) : i <= Lanes ? new(0, Top + VideoH + LaneY(i - 1), ActualWidth, LaneH(i - 1)) : new(0, MusicY, ActualWidth, MusicRows * MusicH);
    int TrackAt(double y) { for (int i = 0; i <= Lanes + 1; i++) if (Band(i) is var r && y >= r.Top && y < r.Bottom) return i; return -1; }
    internal void LightTrack(int i) { if (i == _over) return; _over = i; _overB.BeginAnimation(Brush.OpacityProperty, i >= 0 && Settings.Current.Moves ? Motion.To(1, 90, 0) : null); _head.InvalidateVisual(); }
    protected override int VisualChildrenCount => 1; protected override Visual GetVisualChild(int i) => _head;
    protected override Size MeasureOverride(Size s) { _head.Measure(s); return new Size(double.IsInfinity(s.Width) ? 100 : s.Width, WantedHeight); }
    protected override Size ArrangeOverride(Size s) { _head.IsHitTestVisible = false; _head.Arrange(new Rect(s)); return s; }

    public double WantedHeight => Top + VideoH + LaneY(Lanes) + MusicRows * MusicH + 2;
    public double X(double t) => t * Pps - Scroll; public double T(double x) => Math.Max(0, (x + Scroll) / Pps);
    double Total => Math.Max(Math.Max(P.Length, P.Audio.Count > 0 ? P.Audio.Max(a => a.End) : 0), Take is null ? 0 : TakeEnd);

    // ---- a voice being recorded: it grows from the playhead, on a row nothing else is using
    public Recorder? Take; public double TakeAt, TakeLag; int _takeRow; double TakeEnd => TakeAt + Math.Max(0, Take!.Now - TakeLag); Rect TakeBox => new(X(TakeAt), MusicY + _takeRow * MusicH, Math.Max(3, (TakeEnd - TakeAt) * Pps), MusicH);
    static readonly Brush TakeB = Ui.Fix("#6B2530"), TakeWave = Ui.Fix("#FF9A92"), TakeDot = Ui.Fix("#FF4B55");
    public void ShowTake() { if (Take is not null) BringIntoView(new Rect(0, MusicY + _takeRow * MusicH, 10, MusicH)); }
    public void Pulse(bool playing) { if (Take is null) return; if (!playing && ActualWidth > 0 && X(TakeEnd) > ActualWidth - 30) { Scroll = TakeEnd * Pps; Sync(); InvalidateVisual(); } _head.InvalidateVisual(); }
    void DrawTake(DrawingContext d)
    {
        if (Take is not { } m) return; var r = TakeBox; if (r.Right < 0 || r.Left > ActualWidth) return; var box = new Rect(r.Left + 0.5, r.Top + 1, Math.Max(2, r.Width - 1), r.Height - 2); d.DrawRoundedRectangle(TakeB, null, box, 3, 3);
        DrawWave(d, m.Wave, 0, new Rect(box.X, box.Y + 14, box.Width, box.Height - 14), Math.Max(r.Left, -4), Math.Min(r.Right, ActualWidth + 4), x => TakeLag + (x - r.Left) / Pps, TakeWave, 1, _ => 1);
        double tx = Math.Max(r.Left, 0) + 6; d.DrawEllipse(TakeDot, null, new Point(tx + 4, r.Top + 8.5), 4, 4); d.DrawText(Tx(m.State == Recorder.At.Opening ? "Starting the microphone" : "Recording  " + Ui.Time(TakeEnd - TakeAt), 10.5, White, Bold), new Point(tx + 13, r.Top + 1));
    }
    internal string TakeState => Take is null ? "none" : $"row={_takeRow}/{MusicRows} box={TakeBox.X:0}+{TakeBox.Width:0} peak={Take.Wave.Max(0, 0, Take.Length):0.000} lag={TakeLag:0.000}";

    public void SetPosition(double t, bool follow)
    {
        Position = t; double x = X(t);
        if (follow && ActualWidth > 0 && (x > ActualWidth - 30 || x < 0)) { Scroll = Math.Max(0, t * Pps - 60); Sync(); InvalidateVisual(); }
        _head.InvalidateVisual();
    }
    public void Sync() { double max = Math.Max(0, Total * Pps - ActualWidth + 200); Scroll = Math.Clamp(Scroll, 0, max); if (Bar is null) return; Bar.Maximum = max; Bar.ViewportSize = ActualWidth; Bar.LargeChange = ActualWidth * 0.8; Bar.SmallChange = 40; Bar.Value = Scroll; }
    public void Refresh() { _has = P.RowsUsed(); Lanes = Array.LastIndexOf(_has, true) + 1; if (Range is { } g && g.b > P.Length + 0.01) { Range = g.a < P.Length - 0.05 ? (g.a, P.Length) : null; RangeChanged?.Invoke(); } LayoutMusic(); Sync(); InvalidateMeasure(); InvalidateVisual(); _head.InvalidateVisual(); }
    public void Fit() { if (Total <= 0 || ActualWidth < 50) return; Pps = Math.Clamp((ActualWidth - 40) / Total, 0.02, 2000); Scroll = 0; Refresh(); }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); double was = i.PreviousSize.Width, now = i.NewSize.Width; if (i.WidthChanged && was > 100 && now > 100) { double k = now / was; Pps = Math.Clamp(Pps * k, 0.02, 2400); Scroll *= k; InvalidateVisual(); _head.InvalidateVisual(); } Sync(); }

    // ---- imported audio is stacked into as many rows as overlaps need
    readonly Dictionary<AudioClip, int> _row = new(); public int MusicRows { get; private set; } = 1;
    void LayoutMusic()
    {
        _row.Clear(); var ends = new List<double>();
        foreach (var a in P.Audio.OrderBy(a => a.Start)) { int r = ends.FindIndex(e => e <= a.Start + 0.001); if (r < 0) { ends.Add(0); r = ends.Count - 1; } ends[r] = a.End; _row[a] = r; }
        if (Take is not null) { _takeRow = ends.FindIndex(e => e <= TakeAt + 0.001); if (_takeRow < 0) { _takeRow = ends.Count; ends.Add(0); } }
        MusicRows = Slim ? 0 : Math.Max(1, ends.Count);
    }
    double MusicY => Top + VideoH + LaneY(Lanes);
    Rect RC(int i) { double x = X(P.StartOf(i)) + Shift(i); return new Rect(x, Top, Math.Max(1, P.Clips[i].Length * Pps), VideoH + LaneY(Lanes)); }
    Rect RA(AudioClip a) => new(X(a.Start), MusicY + _row.GetValueOrDefault(a) * MusicH, Math.Max(1, a.Length * Pps), MusicH);

    // ---------------------------------------------------------------- drawing
    static readonly Brush Bg = Ui.B("#1A202C"), Ruler = Ui.B("#2B3445"), LaneA = Ui.B("#202836"), LaneB = Ui.B("#273041"), Vid = Ui.Fix("#2C639F"), VidTop = Ui.Fix("#28558C"), Off = Ui.Fix("#38445B"), Mus = Ui.Fix("#3B5E4A"), White = Ui.Fix("#E8EAED"), Dim = Ui.B("#B7C1D4"), SelFill = Ui.Fix("#30E0A458"), Amber = Ui.Fix("#E0A458"), Shade = Ui.Fix("#90101114"), WaveMus = Ui.Fix("#8FD6AE"), DropB = Ui.Fix("#304FB3D9");
    static Pen Pn(string c, double w, bool follow = false) { var p = new Pen(follow ? Ui.B(c) : Ui.Fix(c), w); if (p.CanFreeze) p.Freeze(); return p; }
    static readonly Brush MarkB = Ui.Fix("#5FD0E8"); static readonly Pen MarkPen = Pn("#8C5FD0E8", 1), Grid = Pn("#36435C", 1, true), Edge = Pn("#10151F", 1, true), SelPen = Pn("#FFD27A", 2), FadePen = Pn("#E8EAED", 1.2), Snap = Pn("#FFD27A", 1), Ins = Pn("#4FB3D9", 3);
    static readonly Brush GapB = Ui.B("#70090C12"); static readonly Pen GapPen = Dash(); static Pen Dash() { var p = new Pen(Ui.B("#7385A6"), 1) { DashStyle = new DashStyle([4, 4], 0) }; return p; }
    static readonly Typeface Face = new(Caps.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new(Caps.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Hint = new(Caps.Slant, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), IconFace = new(Ui.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    FormattedText Tx(string s, double size, Brush b, Typeface? f = null, double max = 0) { var t = new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f ?? Face, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip); if (max > 0) { t.MaxTextWidth = max; t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; } return t; }

    protected override void OnRender(DrawingContext d)
    {
        double W = ActualWidth, H = Math.Max(ActualHeight, WantedHeight); d.DrawRectangle(Bg, null, new Rect(0, 0, W, ActualHeight)); d.DrawRectangle(Ruler, null, new Rect(0, 0, W, RulerH));
        for (int i = 0; i < Lanes; i++) if (LaneH(i) > 0) d.DrawRectangle(i % 2 == 0 ? LaneA : LaneB, null, new Rect(0, Top + VideoH + LaneY(i), W, LaneH(i)));
        d.DrawRectangle(LaneB, null, new Rect(0, MusicY, W, MusicRows * MusicH));
        // ruler
        double[] steps = [1 / 60.0, 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600]; double st = steps.FirstOrDefault(s => s * Pps >= 74, 7200);
        for (double t = Math.Floor(T(0) / st) * st; X(t) < W; t += st) { double x = Math.Round(X(t)) + 0.5; d.DrawLine(Grid, new Point(x, 14), new Point(x, H)); d.DrawText(Tx(Ui.Time(t + 1e-6, st < 1), 10.5, Dim), new Point(x + 4, 6)); }

        if (P.Clips.Count == 0) d.DrawText(Tx(P.Audio.Count > 0 ? "No video here, so the picture is black. Drag a clip here to add one" : "Drag clips here from the file list, or from File Explorer", 13, Dim, Hint), new Point(18, Top + 20));
        if (!Slim && P.Audio.Count == 0 && Take is null) d.DrawText(Tx("Drop music or sound effects here, click Import, or record your voice", 12, Dim, Hint), new Point(18, MusicY + 12));

        for (int i = 0; i < P.Clips.Count; i++) { var r = RC(i); if (r.Right < 0 || r.Left > W) continue; if (_insert >= 0 && (_grp ? _many.Contains(P.Clips[i]) : _m == M.Move && P.Clips[i] == _c)) d.PushOpacity(0.45); else d.PushOpacity(1); DrawClip(d, P.Clips[i], r, W); d.Pop(); }
        for (int i = 1; i < P.Clips.Count; i++) if (P.Clips[i].Over > 0 && _insert < 0) DrawTrans(d, i, W);
        if (OverH > 0) DrawOver(d, W);
        foreach (var a in P.Audio) { var r = RA(a); if (r.Right < 0 || r.Left > W) continue; DrawAudio(d, a, r, W); }

        foreach (var k in P.Markers)
        {
            double x = Math.Round(X(k.T)) + 0.5; if (x < -120 || x > W + 8) continue; bool on = Selected == k; d.DrawLine(MarkPen, new Point(x, 0), new Point(x, H)); var n = Tx((P.Markers.IndexOf(k) + 1) + (k.Name.Length > 0 ? "  " + k.Name : ""), 10, Brushes.Black, null, 120); double w = n.Width + 9;
            d.DrawGeometry(MarkB, on ? SelPen : null, Geometry.Parse($"M{Mpv.N(x)},1 L{Mpv.N(x + w)},1 L{Mpv.N(x + w + 5)},7.5 L{Mpv.N(x + w)},14 L{Mpv.N(x)},14 Z")); d.DrawText(n, new Point(x + 4, 1.5));
        }
        if (Range is { } g) { double a = X(g.a), b = X(g.b); d.DrawRectangle(SelFill, null, new Rect(a, 0, Math.Max(0, b - a), H)); d.DrawRectangle(Amber, null, new Rect(a, 0, Math.Max(0, b - a), 4)); foreach (var x in new[] { a, b }) { d.DrawRectangle(Amber, null, new Rect(x - 0.75, 0, 1.5, H)); d.DrawRoundedRectangle(Amber, null, new Rect(x - 4, 0, 8, RulerH), 2.5, 2.5); d.DrawRectangle(Brushes.Black, null, new Rect(x - 0.5, 16, 1, 7)); }
            var n = Tx(Ui.Time(g.b - g.a, true), 11, Brushes.Black, Bold); double w = n.Width + 14; if (b - a > w + 14) { double c = Math.Clamp((Math.Max(a, 0) + Math.Min(b, W)) / 2, a + w / 2 + 6, b - w / 2 - 6); d.DrawRoundedRectangle(Amber, null, new Rect(c - w / 2, 4, w, 18), 5, 5); d.DrawText(n, new Point(c - w / 2 + 7, 13 - n.Height / 2)); } }
        if (_dropX >= 0 && !_dropAudio && _drop.Count > 0) DrawDrop(d); else if (_insert >= 0 && Slim) { double x = Math.Clamp(X(P.StartOf(_insert)), 5, Math.Max(5, W - 5)); d.DrawRoundedRectangle(Amber, null, new Rect(x - 2, Top, 4, VideoH), 2, 2); foreach (double y in new[] { Top + 5, Top + VideoH - 5 }) Dia(d, x, y, 5.5, Amber); } else if (_insert >= 0) { double x = X(P.StartOf(_insert)); d.DrawLine(Ins, new Point(x, Top), new Point(x, MusicY)); }
        if (_snapX >= 0) d.DrawLine(Snap, new Point(X(_snapX), 0), new Point(X(_snapX), H)); DrawStretch(d); DrawCount(d, W);
        if (_dropX >= 0) { if (_dropAudio) DrawDrop(d); else if (_drop.Count == 0 && _insert < 0) d.DrawRectangle(DropB, null, new Rect(_dropX, Top, 160, VideoH)); }
    }

    void DrawClip(DrawingContext d, Clip c, Rect r, double W)
    {
        if (c.Gap)
        {
            d.DrawRectangle(GapB, GapPen, new Rect(r.Left + 1, r.Top + 1, Math.Max(1, r.Width - 2), r.Height - 2)); if (r.Width > 60) d.DrawText(Tx("Blank", 11, Dim, null, r.Width - 12), new Point(Math.Max(r.Left, 0) + 7, r.Top + 4));
            if (Selected == c) d.DrawRectangle(null, SelPen, new Rect(r.Left + 1, r.Top + 1, Math.Max(1, r.Width - 2), r.Height - 2)); return;
        }
        double l = Math.Max(r.Left, -4), rt = Math.Min(r.Right, W + 4); var box = new Rect(r.Left + 0.5, r.Top + 0.5, Math.Max(1, r.Width - 1), VideoH - 1);
        d.DrawRoundedRectangle(Vid, null, box, 3, 3);
        // pictures along the clip
        double ty = r.Top + HeadH + 1, th = VideoH - HeadH - 2, tw = th * (c.H > 0 ? (double)c.W / c.H : 16 / 9.0);
        d.PushClip(new RectangleGeometry(new Rect(Math.Max(l, r.Left + 1), ty, Math.Max(0, Math.Min(rt, r.Right - 1) - Math.Max(l, r.Left + 1)), th)));
        if (r.Width > 14)
        {
            double step = 0.25; while (step < tw / Pps * c.Speed) step *= 2;
            for (double x = r.Left + Math.Floor((l - r.Left) / tw) * tw; x < rt; x += tw)
            {
                if (x < r.Left - 0.1) continue; double src = c.Freeze > 0 ? c.In : c.ToSource((x - r.Left + tw / 2) / Pps), q = Math.Clamp(Math.Round(src / step) * step, 0, Math.Max(0, c.SrcDuration - 0.2)); if (c.Freeze > 0) q = Math.Round(c.In, 2);
                if (Thumb(c.Path, q) is { } b) d.DrawImage(b, new Rect(x, ty, tw, th));
            }
        }
        d.Pop(); double seen = Math.Clamp(c.Opacity, 0, 1) * P.VideoOpacity; if (seen < 0.999) { d.PushOpacity((1 - seen) * 0.85); d.DrawRectangle(Brushes.Black, null, new Rect(r.Left + 1, ty, Math.Max(0, r.Width - 2), th)); d.Pop(); }
        d.DrawRoundedRectangle(VidTop, null, new Rect(box.X, box.Y, box.Width, HeadH), 3, 3);
        int me = P.Clips.IndexOf(c); double ovL = c.Over * Pps; if (!Slim) DrawFades(d, new Rect(r.Left, r.Top + HeadH, r.Width, VideoH - HeadH), c.ShowIn, c.ShowOut, default, c.Over <= 0, me + 1 >= P.Clips.Count || P.Clips[me + 1].Over <= 0); double ovR = me + 1 < P.Clips.Count ? P.Clips[me + 1].Over * Pps : 0; bool btn = !Slim && r.Width - ovL - ovR > 84;
        if (btn) { var (b1, b2) = Btns(r, ovR); Mini(d, b1, "\uE7A8", !P.NoCrop && (c.Crop.Count > 0 || c.Zoom > 1.001), CropOn == c); Mini(d, b2, "\uE710", !P.NoFx && c.Fx.Any(f => f.On), false, "fx"); }
        double tx = Math.Max(r.Left + ovL, 0) + 6, room = r.Right - ovR - tx - (btn ? 54 : 6);
        if (room > 24) { var tag = (c.Freeze > 0 ? "❄ Freeze · " : "") + (c.Speed != 1 ? $"{c.Speed:0.##}× · " : "") + (c.Zoom > 1.001 ? $"Zoom {c.Zoom:0.#}× · " : "") + (c.Opacity < 0.995 ? $"Opacity {c.Opacity * 100:0}% · " : "") + (Math.Abs(c.Volume - 1) > 0.01 ? $"Vol {c.Volume * 100:0}% · " : ""); d.DrawText(Tx(Slim ? Ui.Time(c.Length, true) : tag + Caps.Up(System.IO.Path.GetFileNameWithoutExtension(c.Path)), 11, White, Bold, room), new Point(tx, r.Top + 2.5)); }
        foreach (var k in c.Fx.Where(f => f.On).SelectMany(f => f.Keys)) { double kx = r.Left + c.KeyLocal(k.T) * Pps; if (kx >= r.Left - 1 && kx <= r.Right + 1) Dia(d, kx, r.Top + VideoH - (c.Crop.Count > 0 ? 19 : 8), 5, FxB); }
        foreach (var k in c.Crop) { double kx = r.Left + c.KeyLocal(k.T) * Pps; if (kx >= r.Left - 1 && kx <= r.Right + 1) Dia(d, kx, r.Top + VideoH - 8, 5, Amber); }
        // audio lanes
        for (int i = 0; i < (Slim ? 0 : Lanes); i++)
        {
            if (!HasRow(i)) continue; double y = r.Top + VideoH + LaneY(i); int src = c.TrackIn(i); bool has = src >= 0 && c.Freeze == 0, on = has && i < P.TrackOn.Count && P.TrackOn[i]; var lane = new Rect(r.Left + 0.5, y + 1, Math.Max(1, r.Width - 1), LaneH(i) - 2);
            if (!has) { d.PushOpacity(0.35); d.DrawRoundedRectangle(LaneB, Grid, lane, 2, 2); d.Pop(); continue; }
            d.PushOpacity(on ? 0.28 : 0.10); d.DrawRoundedRectangle(Ui.TrackColor[i], null, lane, 2, 2); d.Pop();
            if (Wave(i) && WaveOf(c.Path, c.Tracks) is { } w) { d.PushOpacity(on ? 1 : 0.35); DrawWave(d, w, src, lane, l, rt, x => c.ToSource((x - r.Left) / Pps), Ui.TrackColor[i], c.Volume * (i < P.TrackVol.Count ? P.TrackVol[i] : 1), x => c.FadeAt((x - r.Left) / Pps)); d.Pop(); }
        }
        if (!Slim) DrawFades(d, new Rect(r.Left, r.Top + VideoH, r.Width, LaneY(Lanes)), c.FadeIn, c.FadeOut, new Point(0, r.Top + VideoH));
        d.DrawLine(Edge, new Point(r.Right, r.Top), new Point(r.Right, r.Bottom));
        if (IsPicked(c)) DrawPick(d, r);
    }
    static readonly Brush BtnB = Ui.Fix("#50FFFFFF"), BtnOn = Ui.Fix("#E0A458"), BtnHot = Ui.Fix("#4FB3D9"), Ink = Ui.Fix("#0A1128"), TransB = Ui.Fix("#C0101A3C"), OverB = Ui.Fix("#4B3A9A"), OverT = Ui.Fix("#33286E"); static readonly Pen TransPen = Pn("#8FB4FF", 1.6), DiaPen = Pn("#0A1128", 1);
    static (Rect crop, Rect fx) Btns(Rect r, double ovR) { double x = r.Right - ovR - 4; return (new Rect(x - 45, r.Top + 2.5, 21, 15), new Rect(x - 21, r.Top + 2.5, 21, 15)); }
    void Mini(DrawingContext d, Rect r, string icon, bool used, bool hot, string? word = null) { d.DrawRoundedRectangle(hot ? BtnHot : used ? BtnOn : BtnB, null, r, 3, 3); var t = Tx(word ?? icon, word is null ? 11 : 10.5, used || hot ? Ink : White, word is null ? IconFace : new Typeface(Caps.Font, FontStyles.Italic, FontWeights.Bold, FontStretches.Normal)); d.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2)); }
    public static void Dia(DrawingContext d, double x, double y, double s, Brush b, Pen? p = null) { var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(x, y - s), true, true); c.LineTo(new Point(x + s, y), true, false); c.LineTo(new Point(x, y + s), true, false); c.LineTo(new Point(x - s, y), true, false); } g.Freeze(); d.DrawGeometry(b, p ?? DiaPen, g); }
    Rect RT(int i) { double x = X(P.StartOf(i)); return new Rect(x, Top, Math.Max(2, P.Clips[i].Over * Pps), VideoH); }
    void DrawTrans(DrawingContext d, int i, double W)
    {
        var c = P.Clips[i]; var r = RT(i); if (r.Right < 0 || r.Left > W) return; var t = Trans.Of(c.Trans); d.DrawRectangle(TransB, null, r); d.PushClip(new RectangleGeometry(r));
        void Curve(bool up, Rect q) { var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new Point(q.Left, up ? q.Bottom : q.Top), false, false); x.BezierTo(new Point(q.Left + q.Width * 0.5, up ? q.Bottom : q.Top), new Point(q.Left + q.Width * 0.5, up ? q.Top : q.Bottom), new Point(q.Right, up ? q.Top : q.Bottom), true, false); } g.Freeze(); d.DrawGeometry(null, TransPen, g); }
        Curve(true, r); Curve(false, r); if (r.Width > 26) { double s = 24; var b = new Rect(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2 - (r.Width > 64 ? 6 : 0), s, s); d.DrawRoundedRectangle(OverB, TransPen, b, 6, 6); var ic = Tx(t.Icon, 13, White, IconFace); d.DrawText(ic, new Point(b.X + (s - ic.Width) / 2, b.Y + (s - ic.Height) / 2)); } if (r.Width > 64) { var n = Tx(t.Name, 10.5, White, null, r.Width - 6); d.DrawText(n, new Point(r.X + (r.Width - n.Width) / 2, r.Bottom - 20)); }
        d.Pop(); var lanes = new Rect(r.X, r.Bottom, r.Width, LaneY(Lanes)); d.PushOpacity(0.55); Curve(true, lanes); Curve(false, lanes); d.Pop(); if (Selected is TransSel q2 && q2.B == c) d.DrawRectangle(null, SelPen, new Rect(r.X + 1, r.Y + 1, Math.Max(1, r.Width - 2), r.Height - 2));
    }
    static readonly Brush FxB = Ui.Fix("#FF8FB8");
    void DrawOver(DrawingContext d, double W)
    {
        d.DrawRectangle(LaneA, null, new Rect(0, RulerH, W, OverH)); if (P.Length <= 0) return; double x0 = X(0), x1 = X(P.Length); int n = 0;
        foreach (var f in Overs)
        {
            double y = RulerH + 1 + n++ * OverRow, mid = y + OverRow / 2; var r = new Rect(x0, y + 1, Math.Max(2, x1 - x0), OverRow - 2); var def = f is null ? null : FxDef.Of(f.Type); bool off = f is null ? P.NoCrop : P.NoFx || !f.On; if (off) d.PushOpacity(0.38);
            var col = def is null ? Color.FromRgb(0x7B, 0x5C, 0xE8) : (Color)ColorConverter.ConvertFromString(def.From); d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(f is null && CropOn is Project ? 0x88 : 0x48), col.R, col.G, col.B)), f is not null && f.Type == OverOn ? OverPen : null, r, 3, 3); d.DrawRectangle(new SolidColorBrush(col), null, new Rect(r.X, r.Y, 3, r.Height));
            var keys = f is null ? (IReadOnlyList<Pin>)P.Crop : f.Keys; string s = f is null ? P.Crop.Count == 0 ? "Move the crop box to set the first key" : "Crop" : def!.Name + (keys.Count > 0 ? "" : "  " + def.A.Fmt(f.A)); if (off) s += "   off";
            for (int i = 0; i + 1 < keys.Count; i++) if (!keys[i].Same(keys[i + 1])) d.DrawLine(TransPen, new Point(X(keys[i].T), mid), new Point(X(keys[i + 1].T), mid));
            double tx = Math.Max(0, x0) + 9; if (keys.Count == 0 || X(keys[0].T) > tx + 70) d.DrawText(Tx(s, 11, White, null, Math.Max(20, r.Width - 14)), new Point(tx, mid - 7.5));
            foreach (var k in keys) { double kx = X(k.T); if (kx > -8 && kx < W + 8) Dia(d, kx, mid, 6.5, Selected == k ? White : f is null ? Amber : FxB); } if (off) d.Pop();
        }
    }
    void DrawAudio(DrawingContext d, AudioClip a, Rect r, double W)
    {
        var box = new Rect(r.Left + 0.5, r.Top + 1, Math.Max(1, r.Width - 1), r.Height - 2); d.DrawRoundedRectangle(Mus, null, box, 3, 3); double l = Math.Max(r.Left, -4), rt = Math.Min(r.Right, W + 4);
        if (WaveOf(a.Path, 1) is { } w) DrawWave(d, w, 0, new Rect(box.X, box.Y + 14, box.Width, box.Height - 14), l, rt, x => a.In + (x - r.Left) / Pps, WaveMus, a.Volume, x => Fade.At((x - r.Left) / Pps, a.Length, a.FadeIn, a.FadeOut));
        double tx = Math.Max(r.Left, 0) + 6, room = r.Right - tx - 6; if (room > 24) d.DrawText(Tx((Math.Abs(a.Volume - 1) > 0.01 ? $"Vol {a.Volume * 100:0}% · " : "") + Caps.Up(System.IO.Path.GetFileNameWithoutExtension(a.Path)), 10.5, White, Bold, room), new Point(tx, r.Top + 1));
        DrawFades(d, r, a.FadeIn, a.FadeOut, new Point(0, r.Top)); if (IsPicked(a)) DrawPick(d, r);
    }
    void DrawFades(DrawingContext d, Rect r, double fi, double fo, Point _, bool dotL = true, bool dotR = true)
    {
        if (fi <= 0 && fo <= 0 && r.Width <= 40) return; d.PushClip(new RectangleGeometry(r));
        if (fi > 0) { double x = r.Left + fi * Pps; Tri(new(r.Left, r.Top), new(x, r.Top), new(r.Left, r.Bottom)); d.DrawLine(FadePen, new(r.Left, r.Bottom), new(x, r.Top)); }
        if (fo > 0) { double x = r.Right - fo * Pps; Tri(new(r.Right, r.Top), new(x, r.Top), new(r.Right, r.Bottom)); d.DrawLine(FadePen, new(x, r.Top), new(r.Right, r.Bottom)); }
        if (r.Width > 40) { if (dotL) d.DrawEllipse(White, null, new(r.Left + fi * Pps + (fi > 0 ? 0 : 5), r.Top + 4), 3, 3); if (dotR) d.DrawEllipse(White, null, new(r.Right - fo * Pps - (fo > 0 ? 0 : 5), r.Top + 4), 3, 3); }
        d.Pop();
        void Tri(Point a, Point b, Point c) { var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(a, true, true); x.LineTo(b, false, false); x.LineTo(c, false, false); } g.Freeze(); d.DrawGeometry(Shade, null, g); }
    }
    static void DrawWave(DrawingContext d, Wave w, int track, Rect r, double l, double rt, Func<double, double> src, Brush b, double vol, Func<double, double> fade)
    {
        double x0 = Math.Max(l, r.Left), x1 = Math.Min(rt, r.Right), mid = r.Top + r.Height / 2, half = r.Height / 2 - 1; if (x1 - x0 < 2) return; var top = new List<Point>((int)(x1 - x0) + 2);
        for (double x = x0; x <= x1; x++) { double m = Math.Min(1, Math.Sqrt(w.Max(track, src(x), src(x + 1))) * Math.Sqrt(vol * fade(x))); top.Add(new Point(x, Math.Max(0.4, m * half))); }
        var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(top[0].X, mid - top[0].Y), true, true); for (int i = 1; i < top.Count; i++) c.LineTo(new Point(top[i].X, mid - top[i].Y), false, false); for (int i = top.Count - 1; i >= 0; i--) c.LineTo(new Point(top[i].X, mid + top[i].Y), false, false); }
        g.Freeze(); d.DrawGeometry(b, null, g);
    }
    ImageSource? Thumb(string path, double t)
    {
        if (!_keys.TryGetValue(path, out var k)) { try { k = Paths.Key(path); } catch { k = ""; } _keys[path] = k; }
        if (k == "") return null; if (Thumbs.TryGet(k, t) is { } b) return b; var id = k + t; if (_asked.Add(id)) Ask(path, t, id); return null;
        async void Ask(string p, double tt, string i) { await Thumbs.Get(p, tt); await Dispatcher.InvokeAsync(() => { _asked.Remove(i); Redraw(); }); }
    }
    bool _queued; void Redraw() { if (_queued) return; _queued = true; Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { _queued = false; InvalidateVisual(); }); }
    Wave? WaveOf(string path, int n)
    {
        var key = path + "|" + n; if (_waves.TryGetValue(key, out var w)) return w; _waves[key] = null; Go(); return null;
        async void Go() { var r = await Snapback.Wave.Get(path, n); await Dispatcher.InvokeAsync(() => { _waves[key] = r; Redraw(); }); }
    }
    public void Forget(string path) { _keys.Remove(path); foreach (var k in _waves.Keys.Where(k => k.StartsWith(path + "|")).ToList()) _waves.Remove(k); }

    // ---------------------------------------------------------------- mouse
    /// <summary>The indicator comes first: on it, a drag scrubs. A highlight end hidden under it is still there, on the lower half of the ruler.</summary>
    (object? o, M m) Hit(Point p)
    {
        var h = Under(p); if (P.Length <= 0 || Shifted || Ctrl && p.Y >= Top) return h; double off = Math.Abs(X(Position) - p.X);
        if (p.Y < RulerH) return off <= 8 && !(h.m == M.Range && p.Y >= 16) ? (null, M.Scrub) : h; return off <= 4 && (h.m is M.Pick or M.Move or M.AMove or M.OBar || h.m == M.None && h.o is null) ? (null, M.Scrub) : h;
    }
    double _grab; bool _hot; void Hot(bool on) { if (on == _hot) return; _hot = on; _head.InvalidateVisual(); }
    (object? o, M m) Under(Point p)
    {
        if (p.Y < 15) foreach (var k in P.Markers.AsEnumerable().Reverse()) { double x = X(k.T); if (p.X >= x - 4 && p.X <= x + (k.Name.Length > 0 ? 40 : 18)) return (k, M.Mark); }
        if (p.Y < RulerH && Range is { } rg) { if (Math.Abs(X(rg.a) - p.X) < 6) return (rg.b, M.Range); if (Math.Abs(X(rg.b) - p.X) < 6) return (rg.a, M.Range); } if (p.Y < RulerH) return (null, M.Pick);
        if (Slim)
        {
            for (int i = 0; i < P.Clips.Count; i++) { var r = RC(i); bool end = i == P.Clips.Count - 1; if (p.X < r.Left || p.X >= r.Right + (end ? 6 : 0)) continue; double e = Math.Min(7, r.Width / 4); return (P.Clips[i], p.X < r.Left + e ? M.L : p.X > r.Right - e ? M.R : P.Clips.Count > 1 ? M.Move : M.Pick); } return (null, M.Pick);
        }
        M Edge(Clip c, bool left) => Ctrl && c.Freeze == 0 && !c.Gap ? left ? M.StretchL : M.Stretch : left ? M.L : M.R; // Like Vegas: Ctrl on an edge changes the speed instead of trimming.
        if (p.Y < Top) { var ov = Overs; int row = (int)((p.Y - RulerH - 1) / OverRow); if (row < 0 || row >= ov.Count) return (null, M.Pick); var f = ov[row]; foreach (var k in f is null ? (IReadOnlyList<Pin>)P.Crop : f.Keys) if (Math.Abs(X(k.T) - p.X) < 8) return (k, M.OKey); return p.X >= X(0) && p.X <= X(P.Length) ? (f ?? (object)P, M.OBar) : (null, M.Pick); }
        if (p.Y >= MusicY)
        {
            foreach (var a in P.Audio.AsEnumerable().Reverse()) { var r = RA(a); if (!Rect.Inflate(r, 3, 0).Contains(p)) continue; if (p.Y < r.Top + 12 && r.Width > 40) { if (Math.Abs(p.X - (r.Left + a.FadeIn * Pps + (a.FadeIn > 0 ? 0 : 5))) < 8) return (a, M.AFI); if (Math.Abs(p.X - (r.Right - a.FadeOut * Pps - (a.FadeOut > 0 ? 0 : 5))) < 8) return (a, M.AFO); } double e = Math.Min(7, r.Width / 4); if (p.X < r.Left + e) return (a, M.AL); if (p.X > r.Right - e) return (a, M.AR); return (a, M.AMove); }
            return (null, M.Pick);
        }
        for (int i = 1; i < P.Clips.Count; i++)
        {   // The overlap between two clips: its edges trim the clips, its middle is the transition.
            if (P.Clips[i].Over <= 0) continue; var r = RT(i); if (p.X < r.Left || p.X >= r.Right || p.Y >= r.Bottom && !Ctrl) continue; double e = Math.Min(6, r.Width / 5); if (p.X < r.Left + e) return (P.Clips[i], Edge(P.Clips[i], true)); if (p.X > r.Right - e) return (P.Clips[i - 1], Edge(P.Clips[i - 1], false)); if (p.Y < r.Bottom) return (new TransSel(P.Clips[i]), M.None);
        }
        for (int i = 0; i < P.Clips.Count; i++)
        {
            var r = RC(i); if (p.X < r.Left || p.X >= r.Right) continue; var c = P.Clips[i]; double fy = r.Top + VideoH; double ovR = i + 1 < P.Clips.Count ? P.Clips[i + 1].Over * Pps : 0;
            if (!c.Gap && r.Width - c.Over * Pps - ovR > 84 && p.Y < r.Top + HeadH) { var (b1, b2) = Btns(r, ovR); if (Rect.Inflate(b1, 1, 3).Contains(p)) return (c, M.Crop); if (Rect.Inflate(b2, 1, 3).Contains(p)) return (c, M.Fx); }
            if (c.Gap) { if (p.Y >= fy && !Ctrl) return (c, M.Pick); double q = Math.Min(6, r.Width / 3); if (i > 0 && p.X < r.Left + q) return (P.Clips[i - 1], Edge(P.Clips[i - 1], false)); if (i + 1 < P.Clips.Count && p.X > r.Right - q) return (P.Clips[i + 1], Edge(P.Clips[i + 1], true)); return (c, M.Pick); }
            if (p.Y >= fy && p.Y < fy + 13 && r.Width > 40) { if (Math.Abs(p.X - (r.Left + c.FadeIn * Pps + (c.FadeIn > 0 ? 0 : 5))) < 8) return (c, M.FI); if (Math.Abs(p.X - (r.Right - c.FadeOut * Pps - (c.FadeOut > 0 ? 0 : 5))) < 8) return (c, M.FO); }
            if (!Ctrl && p.Y >= r.Top + HeadH && p.Y < r.Top + HeadH + 12 && r.Width > 40) { if (c.Over <= 0 && Math.Abs(p.X - (r.Left + c.ShowIn * Pps + (c.ShowIn > 0 ? 0 : 5))) < 8) return (c, M.VI); if (ovR <= 0 && Math.Abs(p.X - (r.Right - c.ShowOut * Pps - (c.ShowOut > 0 ? 0 : 5))) < 8) return (c, M.VO); }
            if (p.Y >= fy && !Ctrl) return (c, M.Pick); // Right up to the edges, so a highlight can start exactly on a cut. Trimming is on the picture.
            double e = Math.Min(7, r.Width / 4); if (p.X < r.Left + e) return (c, Edge(c, true)); if (p.X > r.Right - e) return (c, Edge(c, false)); return (c, p.Y >= fy ? M.Pick : M.Move); // The sound highlights, the picture moves the clip.
        }
        if (P.Clips.Count > 0) { var r = RC(P.Clips.Count - 1); if (p.X >= r.Right && p.X < r.Right + 6 && p.Y < MusicY) return (P.Clips[^1], Edge(P.Clips[^1], false)); }
        return (null, M.Pick);
    }
    /// <summary>Pull a time onto nearby cut points, the playhead or the start.</summary>
    double SnapTo(double t, object? skip, bool clips = true)
    {
        _snapX = -1; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return t; double best = (_m is M.Range or M.Pick ? 11 : 8) / Pps, hit = t; void Try(double s) { double d = Math.Abs(s - t); if (d < best) { best = d; hit = s; _snapX = s; } }
        Try(0); Try(_start0); foreach (var k in P.Markers) if (k != _mk || _m != M.Mark) Try(k.T); if (clips) for (int i = 0; i < P.Clips.Count; i++) { double s = P.StartOf(i); if (P.Clips[i] != _c || _m is not (M.L or M.R or M.Move or M.Stretch or M.StretchL)) { Try(s); Try(s + P.Clips[i].Length); } } foreach (var a in P.Audio) if (a != skip) { Try(a.Start); Try(a.End); } if (Range is { } g) { Try(g.a); Try(g.b); } return hit;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Down(e.GetPosition(this)); }
    public void Down(Point p)
    {
        _down = p; _moved = false; _scroll0 = Scroll; _start0 = Position; var (o, m) = Hit(p); _m = m; _grp = _gOn = false; (_hitRange, _hitAdd) = (Shifted, Ctrl); _hit = Shifted || Ctrl ? PieceAt(p) : null;
        if (m == M.Range) { _rangeFrom = (double)o!; return; } if (Shifted && (m is M.Scrub or M.Pick or M.Move or M.AMove) || _hit is not null && (m is M.Crop or M.Fx or M.None) || Ctrl && p.Y >= Top && (o is null or Clip { Gap: true })) { _m = M.Pick; return; }
        if (m == M.Scrub) { _grab = Position - T(p.X); Hot(true); return; } if (m == M.Pick && p.Y < RulerH) { Scrub?.Invoke(Math.Clamp(T(p.X), 0, P.Length), true); return; }
        if (m == M.Mark) { _mk = (Marker)o!; Selected = o; SelectionChanged?.Invoke(); Scrub?.Invoke(Math.Min(_mk.T, P.Length), true); InvalidateVisual(); return; }
        if (m == M.OKey) { _k = (Pin)o!; _k0 = _k.T; Selected = o; Scrub?.Invoke(Math.Clamp(_k.T, 0, P.Length), true); OverTool?.Invoke(_k is FxKey ? "fx" : "crop", _k); InvalidateVisual(); return; }
        if (m == M.OBar) { _m = M.None; Scrub?.Invoke(Math.Min(T(p.X), P.Length), true); OverTool?.Invoke(o is Fx ? "fx" : "crop", o as Fx); return; }
        if (m is M.Crop or M.Fx) { _m = M.None; Selected = o; SelectionChanged?.Invoke(); ClipTool?.Invoke((Clip)o!, m == M.Crop ? "crop" : "fx"); InvalidateVisual(); return; }
        bool keep = _hit is not null; if (!keep && Many && (m is M.Move or M.AMove) && IsPicked(o)) keep = _grp = true; if (!keep) Selected = o; _c = o as Clip; _c0 = _c?.Copy(); _a = o as AudioClip; _a0 = _a?.Copy(); if (_c is not null) { _gl = P.GapBefore(_c); _gr = P.GapAfter(_c); _last = P.IsLast(_c); int ci = P.Clips.IndexOf(_c); _at0 = P.StartOf(ci); _pv = P.Clips.Take(ci).LastOrDefault(x => !x.Gap); _nx = P.Clips.Skip(ci + 1).FirstOrDefault(x => !x.Gap); _ov = _c.Over; _ovn = _nx?.Over ?? 0; } if (!keep) SelectionChanged?.Invoke();
        if (_hit is null && (m is M.None or M.Pick or M.Move or M.AMove)) Scrub?.Invoke(Math.Min(T(p.X), P.Length), true);
        InvalidateVisual();
    }
    /// <summary>True while a highlight is being dragged out.</summary>
    public bool Lighting => _m == M.Range; internal bool FakeShift; bool _byDrag;
    /// <summary>Highlight a stretch of time, or nothing.</summary>
    public void Light((double a, double b)? r) { if (r is not null && Many) { Selected = null; SelectionChanged?.Invoke(); } Range = r; _byDrag = true; InvalidateVisual(); RangeChanged?.Invoke(); }
    /// <summary>A highlight set with the keys stays when something else is clicked, so the other end can still be found.</summary>
    public void Mark((double a, double b)? r) { Light(r); _byDrag = false; }
    /// <summary>For testing: act as if Ctrl is held.</summary>
    internal bool FakeCtrl; bool Ctrl => FakeCtrl || Keyboard.Modifiers.HasFlag(ModifierKeys.Control); (Clip?, M) _wave;
    void CtrlKey(object s, KeyEventArgs e) { if (e.Key is Key.LeftCtrl or Key.RightCtrl && !e.IsRepeat && IsMouseOver && _m == M.None) Hover(Mouse.GetPosition(this)); }
    protected override void OnMouseMove(MouseEventArgs e) { var p = e.GetPosition(this); LightTrack(TrackAt(p.Y)); if (_m == M.None || e.LeftButton != MouseButtonState.Pressed) Hover(p); else Drag(p); }
    /// <summary>What the mouse is over: the pointer, the fx preview, and the wavy edge that says a drag here changes the speed.</summary>
    internal void Hover(Point p)
    {
        { var fh = Hit(p); Hot(fh.m == M.Scrub); var fc = fh.m == M.Fx ? fh.o as Clip : null; if (fc != OnFx) { OnFx = fc; if (fc is null) FxHover?.Invoke(null, default); else { int fi = P.Clips.IndexOf(fc); FxHover?.Invoke(fc, Btns(RC(fi), fi + 1 < P.Clips.Count ? P.Clips[fi + 1].Over * Pps : 0).fx); } } if ((fh.m is M.Stretch or M.StretchL ? (fh.o as Clip, fh.m) : (null, M.None)) is var wv && wv != _wave) { _wave = wv; InvalidateVisual(); } Cursor = fh.m switch { M.L or M.R or M.AL or M.AR or M.Stretch or M.StretchL or M.Range => Cursors.SizeWE, M.Pick when P.Clips.Count + P.Audio.Count > 0 => Cursors.IBeam, M.Mark or M.Scrub or M.FI or M.FO or M.VI or M.VO or M.AFI or M.AFO or M.OKey or M.OBar or M.Crop or M.Fx => Cursors.Hand, _ => Cursors.Arrow }; }
    }
    /// <summary>The edge that Ctrl is stretching, or would: a wavy line, and while dragging the speed and the new length.</summary>
    void DrawStretch(DrawingContext d)
    {
        bool live = _m is M.Stretch or M.StretchL; var (c, m) = live ? (_c, _m) : _wave; if (c is null || P.Clips.IndexOf(c) is not (>= 0 and var i)) return; var r = RC(i); double x = m == M.StretchL ? r.Left : r.Right; if (x < -8 || x > ActualWidth + 8) return;
        var g = new StreamGeometry(); using (var s = g.Open()) { s.BeginFigure(new Point(x, r.Top), false, false); int n = 0; for (double y = r.Top + 5; y <= r.Bottom; y += 5) s.LineTo(new Point(x + (n++ % 2 == 0 ? 3 : -3), y), true, true); } d.DrawGeometry(null, WaveBack, g); d.DrawGeometry(null, WavePen, g); if (!live || !_moved) return;
        var t = Tx($"{c.Speed:0.00}×  {(c.Speed > 1.004 ? "faster" : c.Speed < 0.996 ? "slower" : "normal")}   {Ui.Time(c.Length)}", 12, White, Bold); double w = t.Width + 18, bx = Math.Clamp(m == M.StretchL ? x + 9 : x - w - 9, 4, Math.Max(4, ActualWidth - w - 4)), by = r.Top + VideoH / 2 - 12; d.DrawRoundedRectangle(BadgeB, WavePen, new Rect(bx, by, w, 24), 5, 5); d.DrawText(t, new Point(bx + 9, by + 12 - t.Height / 2));
    }
    static readonly Pen WavePen = new(Ui.Fix("#FFC36B"), 1.6) { LineJoin = PenLineJoin.Round }, WaveBack = new(Ui.Fix("#B0000000"), 4) { LineJoin = PenLineJoin.Round }; static readonly Brush BadgeB = Ui.Fix("#E6141822");
    public void Drag(Point p)
    {
        if (!_moved && Math.Abs(p.X - _down.X) < (Slim && _m == M.Move ? 5 : 3) && _m is not M.Range) return; if (_m == M.Pick) { if (Math.Abs(p.X - _down.X) < 5) return; Range = null; _rangeFrom = OnFrame(SnapTo(T(_down.X), null)); _m = M.Range; _byDrag = true; if (Selected is not null) { Selected = null; SelectionChanged?.Invoke(); } _hit = null; }
        if (_hit is not null) { object? o = (object?)_c ?? _a; _hit = null; if (_m is M.Move or M.AMove && o is not null) { if (!_many.Contains(o)) Toggle(o); _grp = Many; } else { Selected = o; SelectionChanged?.Invoke(); } }
        _moved = true; double dt = (p.X - _down.X) / Pps; _snapX = -1; if (Slim && _m == M.Move) { SlimMove(p); return; } if (_grp && (_m is M.Move or M.AMove)) { GroupMove(p, dt); InvalidateVisual(); return; } if (Slim && _m is M.L or M.R) { SlimEdge(dt); InvalidateVisual(); return; }
        switch (_m)
        {
            case M.Scrub: if (p.X > ActualWidth - 16) Scroll += p.X - ActualWidth + 16; else if (p.X < 16 && Scroll > 0) Scroll -= 16 - p.X; Sync(); Scrub?.Invoke(Math.Clamp(T(p.X) + _grab, 0, P.Length), false); InvalidateVisual(); return;
            case M.Range: { if (p.X > ActualWidth - 16) Scroll += p.X - ActualWidth + 16; else if (p.X < 16 && Scroll > 0) Scroll -= 16 - p.X; Sync(); Range = null; double end = P.Length > 0 ? P.Length : Total, t = Math.Min(OnFrame(SnapTo(Math.Min(T(p.X), end), null)), end); Range = (Math.Min(t, _rangeFrom), Math.Max(t, _rangeFrom)); RangeChanged?.Invoke(); Scrub?.Invoke(Math.Max(0, t > _rangeFrom ? t - 1 / Fps0 : t), false); break; }
            case M.Mark: { _mk!.T = Math.Clamp(Math.Round(SnapTo(T(p.X), null) * Fps0) / Fps0, 0, P.Length); P.Markers.Sort((a, b) => a.T.CompareTo(b.T)); Scrub?.Invoke(_mk.T, false); break; }
            case M.OKey: { _k!.T = Math.Clamp(SnapTo(Math.Round(T(p.X) * Fps0) / Fps0, null), 0, P.Length); P.Crop.Sort((a, b) => a.T.CompareTo(b.T)); foreach (var f in P.Fx) f.Keys.Sort((a, b) => a.T.CompareTo(b.T)); Scrub?.Invoke(_k.T, false); break; }
            case M.Move:
                {   // Slide through blank space, or over a neighbour to crossfade with it. Past a neighbour's middle, the clip changes places instead.
                    var c = _c!; double L0 = _gl - _ov, R0 = _gr - _ovn; Left(c, L0); Right(c, R0); int here = P.Clips.IndexOf(c), ins = InsertAt(p.X); bool near = ins >= here - (_gl > 0 ? 1 : 0) && ins <= here + 1 + (_gr > 0 ? 1 : 0), slide = near && (dt < 0 ? _gl > 0 || _pv is not null : _last || _gr > 0 || _nx is not null); double by = 0, stop;
                    if (slide)
                    {
                        double lo = _pv is null ? -_gl : -(L0 + MaxL(c)), hi = _last ? double.MaxValue : R0 + MaxR(c), a = SnapTo(_at0 + dt, null, false) - _at0, sx = _snapX, b = SnapTo(_at0 + _c0!.Length + dt, null, false) - _at0 - _c0.Length; by = sx >= 0 ? a : b; if (sx >= 0) _snapX = sx;
                        foreach (var touch in new[] { -L0, _last ? double.NaN : R0, 0 }) if (Math.Abs(dt - touch) * Pps < 8) { by = touch; _snapX = -1; } by = Math.Clamp(Math.Round(by * c.Fps) / c.Fps, lo, hi);
                        bool blank = _gl > 0 || _gr > 0 || _last && by > 0; if (blank || by <= 0) Left(c, L0 + by); if (!_last && (blank || by >= 0)) Right(c, R0 - by);
                    }
                    _dragX = p.X; _insert = slide ? -1 : InsertAt(p.X); if (slide) { int i = P.Clips.IndexOf(c); if (by < 0 && c.Over > 0) Peek?.Invoke(P.StartOf(i) + c.Over / 2); else if (by > 0 && _nx is { Over: > 0 } nx) Peek?.Invoke(P.StartOf(P.Clips.IndexOf(nx)) + nx.Over / 2); else Changing?.Invoke(); } stop = 0; _ = stop; break;
                }
            case M.L:
                {
                    var c = _c!; double L0 = _gl - _ov; // The trimmed part leaves blank space. Pulled the other way, it crossfades over the clip before.
                    double t = SnapTo(_at0 + dt, null, false) - _at0; if (_pv is not null) t = Math.Max(t, -L0 - MaxL(c));
                    if (c.Freeze > 0) c.Freeze = Math.Max(0.1, _c0!.Freeze - t); else c.In = Math.Clamp(c.Snap(_c0!.In + t * c.Speed), 0, c.Out - 1 / c.Fps);
                    Left(c, L0 + _c0.Length - c.Length); int i = P.Clips.IndexOf(c); Live(P.StartOf(i) + (c.Over > 0 ? c.Over / 2 : 0)); break;
                }
            case M.R:
                {
                    var c = _c!; double at = P.StartOf(P.Clips.IndexOf(c)), t = SnapTo(at + _c0!.Length + dt, null, false) - at, most = _nx is null ? double.MaxValue : _c0.Length + _gr - _ovn + MaxR(c); t = Math.Min(t, most);
                    if (c.Freeze > 0) c.Freeze = Math.Max(0.1, t); else c.Out = Math.Clamp(c.Snap(c.In + t * c.Speed), c.In + 1 / c.Fps, c.SrcDuration); if (_nx is not null) Right(c, _gr - _ovn + _c0.Length - c.Length); Live(_nx is { Over: > 0 } n ? at + c.Length - n.Over / 2 : at + c.Length - 0.5 / c.Fps); break;
                }
            case M.Stretch: { var c = _c!; double at = P.StartOf(P.Clips.IndexOf(c)); Rate(c, SnapTo(at + _c0!.Length + dt, null, false) - at, _ov, _nx is null ? double.MaxValue : _c0.Length + _gr - _ovn + MaxR(c)); if (_nx is not null) Right(c, _gr - _ovn + _c0.Length - c.Length); Live(_nx is { Over: > 0 } n ? at + c.Length - n.Over / 2 : at + c.Length - 0.5 / c.Fps); break; }
            case M.StretchL: { var c = _c!; double L0 = _gl - _ov; Rate(c, _at0 + _c0!.Length - SnapTo(_at0 + dt, null, false), _ovn, _pv is null ? double.MaxValue : _c0.Length + L0 + MaxL(c)); Left(c, L0 + _c0.Length - c.Length); int i = P.Clips.IndexOf(c); Live(P.StartOf(i) + (c.Over > 0 ? c.Over / 2 : 0)); break; }
            case M.FI: _c!.FadeIn = Math.Clamp(_c0!.FadeIn + dt, 0, _c.Length - _c.FadeOut); if (_c.FadeIn < 3 / Pps) _c.FadeIn = 0; Changing?.Invoke(); break;
            case M.VI: _c!.ShowIn = Math.Clamp(_c0!.ShowIn + dt, 0, _c.Length - _c.ShowOut); if (_c.ShowIn < 3 / Pps) _c.ShowIn = 0; Changing?.Invoke(); break;
            case M.VO: _c!.ShowOut = Math.Clamp(_c0!.ShowOut - dt, 0, _c.Length - _c.ShowIn); if (_c.ShowOut < 3 / Pps) _c.ShowOut = 0; Changing?.Invoke(); break;
            case M.FO: _c!.FadeOut = Math.Clamp(_c0!.FadeOut - dt, 0, _c.Length - _c.FadeIn); if (_c.FadeOut < 3 / Pps) _c.FadeOut = 0; Changing?.Invoke(); break;
            case M.AMove: { double s = _a0!.Start + dt, a = SnapTo(s, _a), sx = _snapX, b = SnapTo(s + _a!.Length, _a); if (sx >= 0 && (_snapX < 0 || Math.Abs(a - s) <= Math.Abs(b - s - _a.Length))) { _a.Start = Math.Max(0, a); _snapX = sx; } else _a.Start = Math.Max(0, b - _a.Length); Changing?.Invoke(); break; }
            case M.AL: { double t = SnapTo(_a0!.Start + dt, _a); double inn = Math.Clamp(_a0.In + (t - _a0.Start), Math.Max(0, _a0.In - _a0.Start), _a!.Out - 0.03); _a.In = inn; _a.Start = _a0.Start + (inn - _a0.In); Changing?.Invoke(); break; }
            case M.AR: { double t = SnapTo(_a0!.End + dt, _a); _a!.Out = Math.Clamp(_a.In + (t - _a.Start), _a.In + 0.03, _a.SrcDuration); Changing?.Invoke(); break; }
            case M.AFI: _a!.FadeIn = Math.Clamp(_a0!.FadeIn + dt, 0, _a.Length - _a.FadeOut); if (_a.FadeIn < 3 / Pps) _a.FadeIn = 0; Changing?.Invoke(); break;
            case M.AFO: _a!.FadeOut = Math.Clamp(_a0!.FadeOut - dt, 0, _a.Length - _a.FadeIn); if (_a.FadeOut < 3 / Pps) _a.FadeOut = 0; Changing?.Invoke(); break;
        }
        InvalidateVisual();
        // The same stretch of video, played over a new length. It settles on normal speed when it comes close.
        void Rate(Clip c, double len, double keep, double most) { double src = c.Out - c.In; if (Math.Abs(len - src) * Pps < 5 && _snapX < 0) len = src; double lo = Math.Max(src / 8, keep + 2 / c.Fps), asked = len; len = Math.Max(lo, Math.Min(Math.Min(len, src / 0.1), most)); if (Math.Abs(len - asked) > 1e-9) _snapX = -1; c.Speed = Math.Abs(len - src) < 1e-6 ? 1 : src / len; (c.FadeIn, c.FadeOut) = (_c0!.FadeIn, _c0.FadeOut); }
        // Place a clip against its neighbour: a positive distance is blank space, a negative one is an overlap.
        double MaxL(Clip c) => _pv is null ? 0 : Math.Max(0, Math.Min(_pv.Length - _pv.Over, _m is M.L or M.StretchL ? double.MaxValue : c.Length - _ovn) - 2 / c.Fps); double MaxR(Clip c) => _nx is null ? 0 : Math.Max(0, Math.Min(_nx.Length - After(_nx), _m is M.R or M.Stretch ? double.MaxValue : c.Length - _ov) - 2 / c.Fps);
        double After(Clip c) { int i = P.Clips.IndexOf(c) + 1; return i < P.Clips.Count ? P.Clips[i].Over : 0; }
        void Join(Clip b, double ov, double was) { if (ov < 1.5 / b.Fps) ov = 0; b.Over = ov; if (ov > 0 && was <= 0) { b.Trans = "fade"; b.Sound = null; } }
        void Left(Clip c, double e) { c.Over = 0; P.SetGapBefore(c, Math.Max(0, e)); if (_pv is not null) Join(c, Math.Max(0, -e), _ov); }
        void Right(Clip c, double e) { if (_nx is null) return; _nx.Over = 0; P.SetGapAfter(c, Math.Max(0, e)); Join(_nx, Math.Max(0, -e), _ovn); }
        void Live(double show) { Clamp(_c!); Peek?.Invoke(show); }
    }
    static void Clamp(Clip c) { if (c.ShowIn + c.ShowOut > c.Length) { c.ShowIn = Math.Min(c.ShowIn, c.Length / 2); c.ShowOut = Math.Min(c.ShowOut, c.Length / 2); } if (c.FadeIn + c.FadeOut > c.Length) { c.FadeIn = Math.Min(c.FadeIn, c.Length / 2); c.FadeOut = Math.Min(c.FadeOut, c.Length / 2); } }
    /// <summary>Pull one end of a piece in or out, up to the piece beside it. The end that is not held stays where it is on the screen.</summary>
    void SlimEdge(double dt)
    {
        var c = _c!; int i = P.Clips.IndexOf(c); double one = 1 / c.Fps, lo = P.Clips.Where(x => x != c && x.Out <= _c0!.In + one / 2).Select(x => x.Out).DefaultIfEmpty(0).Max(), hi = P.Clips.Where(x => x != c && x.In >= _c0!.Out - one / 2).Select(x => x.In).DefaultIfEmpty(c.SrcDuration).Min(); // the pieces may be in another order than in the clip
        if (_m == M.L) { double t = SnapTo(_at0 + dt, null, false) - _at0; _snapX = -1; c.In = Math.Clamp(c.Snap(_c0!.In + t), lo, Math.Max(lo, c.Out - one)); Scroll = _scroll0 + (c.Length - _c0.Length) * Pps; Peek?.Invoke(P.StartOf(i) + one / 2); }
        else { double t = SnapTo(_at0 + _c0!.Length + dt, null, false) - _at0; c.Out = Math.Clamp(c.Snap(c.In + t), Math.Min(hi, c.In + one), hi); Peek?.Invoke(_at0 + c.Length - one / 2); }
    }
    // ---- pieces of one clip in another order: whole pieces change places, so there is never a gap or an overlap
    System.Windows.Threading.DispatcherTimer? _roll; Point _rollAt;
    List<Clip>? Order(int at) { var mine = _grp ? Block() : [_c!]; var n = P.Clips.Take(at).Except(mine).Concat(mine).Concat(P.Clips.Skip(at).Except(mine)).ToList(); return n.SequenceEqual(P.Clips) ? null : n; }
    void SlimMove(Point p)
    {
        _rollAt = p; if (_roll is null) { _roll = new() { Interval = TimeSpan.FromMilliseconds(30) }; _roll.Tick += (_, _) => { double by = _rollAt.X > ActualWidth - 24 ? 12 : _rollAt.X < 24 ? -12 : 0; if (by == 0 || !Moving) return; Scroll += by; Sync(); SlimMove(_rollAt); }; } _roll.Start();
        int at = InsertAt(p.X); _insert = Order(at) is null ? -1 : at; InvalidateVisual();
    }
    bool Moving => Slim && _m == M.Move && _moved;
    /// <summary>Let go of pieces that are being dragged, without moving them.</summary>
    public bool CancelMove() { if (!Moving) return false; _roll?.Stop(); _m = M.None; _insert = -1; _grp = _moved = false; ReleaseMouseCapture(); InvalidateVisual(); return true; }
    int InsertAt(double x) { double t = T(x); for (int i = 0; i < P.Clips.Count; i++) if (t < P.StartOf(i) + P.Clips[i].Length / (P.Clips[i].Gap ? 1 : 2)) return i; return P.Clips.Count; } double OnFrame(double t) => _snapX >= 0 ? t : Math.Round(t * Fps0) / Fps0; double Fps0 => P.Clips.Find(c => !c.Gap)?.Fps ?? 60;
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); Up(e.GetPosition(this)); }
    public void Up(Point p)
    {
        if (Moving) { _roll?.Stop(); var n = _insert >= 0 ? Order(_insert) : null; _m = M.None; _insert = -1; _grp = _moved = false; if (n is not null) { P.Clips = n; Refresh(); Committed?.Invoke(); } else InvalidateVisual(); return; }
        var m = _m; _m = M.None; _snapX = -1; if (_hit is { } hit) { _hit = null; if (m != M.Range) { if (_hitRange) PickTo(hit, _hitAdd); else Toggle(hit); return; } }
        if (_grp) { _grp = false; if (_moved) { if (GroupDrop()) { Refresh(); Committed?.Invoke(); } else InvalidateVisual(); return; } Selected = (object?)_c ?? _a; SelectionChanged?.Invoke(); }
        if (m == M.Scrub)
        {
            if (_moved) { Scrub?.Invoke(Math.Clamp(T(p.X) + _grab, 0, P.Length), true); return; }
            // Only a click: it picks what is under the indicator, as it would anywhere else.
            var u = Under(p); if (p.Y >= Top) { Selected = (u.o is Clip || u.o is AudioClip) ? u.o : null; SelectionChanged?.Invoke(); } if (_byDrag && Range is { } was && (T(p.X) < was.a || T(p.X) > was.b)) { Range = null; RangeChanged?.Invoke(); } InvalidateVisual(); return;
        } if (_moved && m is M.Mark or M.OKey) Scrub?.Invoke(Math.Min(m == M.Mark ? _mk!.T : _k!.T, P.Length), true);
        if (m == M.Range) { if (Range is { } g && g.b - g.a < 0.02) Range = null; if (Range is { } n) Scrub?.Invoke(n.a, true); RangeChanged?.Invoke(); InvalidateVisual(); return; }
        if (!_moved && (m is M.None or M.Pick or M.Move or M.AMove) && _byDrag && Range is { } old && (T(p.X) < old.a || T(p.X) > old.b)) { Range = null; RangeChanged?.Invoke(); } if (m == M.Pick) { InvalidateVisual(); return; }
        if (m == M.Move && _insert >= 0 && _c is not null) { int from = P.Clips.IndexOf(_c), to = _insert; _insert = -1; if (to != from && to != from + 1) { if (from + 1 < P.Clips.Count) P.Clips[from + 1].Over = 0; P.Clips.RemoveAt(from); if (to > from) to--; P.InsertFilling(to, _c); } else _moved = false; }
        _insert = -1; if (_a is not null && _moved) { if (_a.FadeIn + _a.FadeOut > _a.Length) { _a.FadeIn = Math.Min(_a.FadeIn, _a.Length / 2); _a.FadeOut = Math.Min(_a.FadeOut, _a.Length / 2); } }
        if (_moved && m != M.None) { _wave = default; if (m is M.L or M.R or M.Stretch or M.StretchL) Position = Math.Min(_start0, P.Length); Refresh(); Committed?.Invoke(); } else InvalidateVisual();
    }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { var p = e.GetPosition(this); var (o, _) = Under(p); if (o is not null and not Fx and not Project && !(Many && _many.Contains(o))) { Selected = o; SelectionChanged?.Invoke(); InvalidateVisual(); } Menu?.Invoke(p.Y >= RulerH && p.Y < Top ? o ?? P : o, T(p.X)); e.Handled = true; }
    /// <summary>The clip whose fx button the mouse is on.</summary>
    public Clip? OnFx { get; private set; } public event Action<Clip?, Rect>? FxHover; protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); LightTrack(-1); if (_m == M.None) Hot(false); if (_wave.Item1 is not null) { _wave = default; InvalidateVisual(); } if (OnFx is null) return; OnFx = null; FxHover?.Invoke(null, default); }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {   // The wheel zooms around the red line, Shift + wheel scrolls.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Scroll -= e.Delta; else { ZoomBy(Math.Pow(1.0018, e.Delta)); e.Handled = true; return; }
        Sync(); InvalidateVisual(); _head.InvalidateVisual(); e.Handled = true;
    }

    // ---------------------------------------------------------------- dropping files
    sealed record Coming(string Path, double Len, int W, int H); readonly List<Coming> _drop = []; string _dropKey = "";
    /// <summary>While a clip hangs over the timeline, everything after it makes room, the way it will once it is dropped.</summary>
    double Shift(int i) { if (_dropX < 0 || _dropAudio || _insert < 0 || i < _insert || _drop.Count == 0) return 0; double len = _drop.Sum(c => c.Len); if (_insert < P.Clips.Count && P.Clips[_insert].Gap) len = i == _insert ? 0 : Math.Max(0, len - P.Clips[_insert].Length); return len * Pps; }
    async void Measure(string[] files, bool audio)
    {
        var key = string.Join("|", files); if (key == _dropKey) return; _dropKey = key; _drop.Clear(); foreach (var f in files.Where(f => audio ? Paths.IsAudio(f) : Paths.IsVideo(f)).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)) try { var m = await MediaInfo.Probe(f); if (_dropKey != key) return; _drop.Add(new(f, m.Duration, m.Width, m.Height)); InvalidateVisual(); } catch { }
    }
    static readonly Brush ComingB = Ui.Fix("#D01F5C86"); static readonly Pen ComingP = Pn("#6FD3FF", 2);
    void DrawDrop(DrawingContext d)
    {
        double x = _dropAudio ? _dropX : _insert >= 0 ? X(P.StartOf(_insert)) : X(0); if (_drop.Count == 0) { d.DrawRectangle(DropB, null, new Rect(x, MusicY, 160, MusicH)); return; }
        foreach (var c in _drop)
        {
            double y = _dropAudio ? MusicY : Top, h = _dropAudio ? MusicH : VideoH + LaneY(Lanes); var r = new Rect(x, y, Math.Max(6, c.Len * Pps), h); d.DrawRoundedRectangle(ComingB, null, r, 4, 4); d.PushClip(new RectangleGeometry(r));
            if (!_dropAudio) { double th = VideoH - HeadH - 2, tw = th * (c.H > 0 ? (double)c.W / c.H : 16 / 9.0); for (double q = Math.Max(r.Left, r.Left + Math.Floor(-r.Left / tw) * tw); q < Math.Min(r.Right, ActualWidth); q += tw) if (Thumb(c.Path, Math.Clamp(Math.Round((q - r.Left + tw / 2) / Pps), 0, Math.Max(0, Math.Floor(c.Len - 0.2)))) is { } b) d.DrawImage(b, new Rect(q, r.Top + HeadH + 1, tw, th)); }
            d.DrawText(Tx(Caps.Up(System.IO.Path.GetFileNameWithoutExtension(c.Path)) + "   " + Ui.Time(c.Len), 11, White, Bold, Math.Max(20, r.Width - 12)), new Point(Math.Max(0, r.Left) + 6, r.Top + 2.5)); d.Pop(); d.DrawRoundedRectangle(null, ComingP, r, 4, 4); x = r.Right;
        }
    }
    /// <summary>For testing: hold a file over the timeline.</summary>
    public void FakeDrag(string? file, double t) { if (file is null) { EndDrop(); return; } _dropAudio = Paths.IsAudio(file); Measure([file], _dropAudio); _dropX = X(t); _insert = !_dropAudio && P.Clips.Count > 0 ? InsertAt(_dropX) : -1; InvalidateVisual(); }
    void EndDrop() { _dropX = -1; _insert = -1; _dropKey = ""; _drop.Clear(); InvalidateVisual(); }
    public static string[] Files(IDataObject d) => d.GetData(DataFormats.FileDrop) as string[] ?? [];
    protected override void OnDragOver(DragEventArgs e)
    {
        var f = Files(e.Data); bool v = f.Any(Paths.IsVideo), a = f.Any(Paths.IsAudio); e.Effects = v || a ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; var p = e.GetPosition(this);
        _dropAudio = !v && a; Measure(f, _dropAudio); _dropX = p.X; _insert = v && P.Clips.Count > 0 ? InsertAt(p.X) : -1; InvalidateVisual();
    }
    protected override void OnDragLeave(DragEventArgs e) => EndDrop();
    protected override void OnDrop(DragEventArgs e) { var p = e.GetPosition(this); int i = _insert; EndDrop(); double t = T(p.X); if (i >= 0) t = P.StartOf(i); Dropped?.Invoke(Files(e.Data), t, true); e.Handled = true; }
}
