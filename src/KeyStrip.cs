using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>The keyframe timeline under the crop box. The wheel zooms it right down to single frames.</summary>
public sealed class KeyStrip : FrameworkElement
{
    /// <summary>Show these keys. Dragging changes the list itself.</summary>
    public void Use<K>(List<K> l) where K : Pin { Keys = l; _sort = () => l.Sort((a, b) => a.T.CompareTo(b.T)); _drop = f => l.RemoveAll(k => f(k)); }
    Action _sort = () => { }; Action<Func<Pin, bool>> _drop = _ => { };
    public IReadOnlyList<Pin> Keys = []; public double From, To, Fps = 60, Position; public Func<double, double> ToTime = t => t, ToKey = t => t; public Pin? Selected; public double Pps = 40, Scroll;
    public event Action<double, bool>? Scrub; public event Action? Changed, Picked; public event Action<Pin>? Menu; public event Action<double>? Add;
    Pin? _drag; bool _scrub, _moved; Point _down; double _w0;
    public KeyStrip() { Height = 66; MinHeight = 56; ClipToBounds = true; }
    public double X(double t) => (t - From) * Pps - Scroll + 14; double T(double x) => Math.Clamp((x - 14 + Scroll) / Pps + From, From, To); double Snap(double t) => Math.Clamp(Math.Round((t - From) * Fps) / Fps + From, From, To);
    public void Fit() { if (ActualWidth < 60 || To <= From) return; Pps = (ActualWidth - 28) / (To - From); Scroll = 0; InvalidateVisual(); }
    double Mid => 24 + (ActualHeight - 24) / 2;
    void Hold() { double most = Math.Max(0, (To - From) * Pps - ActualWidth + 28); Scroll = Math.Clamp(Scroll, 0, most); InvalidateVisual(); }
    /// <summary>Around the red line, which stays where it is, or comes to the middle if it was out of sight.</summary>
    public void Zoom(double f) { double x = X(Position), t = Math.Clamp(Position, From, Math.Max(From, To)); if (x < 0 || x > ActualWidth) x = ActualWidth / 2; Pps = Math.Clamp(Pps * f, Math.Max(0.01, (ActualWidth - 28) / Math.Max(0.01, To - From)), Fps * 60); Scroll = (t - From) * Pps + 14 - x; Hold(); }
    public void Follow() { double x = X(Position); if (x < 10 || x > ActualWidth - 10) { Scroll = Math.Max(0, (Position - From) * Pps - ActualWidth * 0.3); Hold(); } }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); if (_w0 < 60 || Math.Abs(Pps - (_w0 - 28) / Math.Max(0.01, To - From)) < 0.01) Fit(); else Hold(); _w0 = ActualWidth; }
    static readonly Brush Bg = Ui.B("#1A202C"), Rul = Ui.B("#2B3445"), Row = Ui.B("#273041"), Dim = Ui.B("#B7C1D4"), Amber = Ui.B("#E0A458"), White = Ui.B("#FFFFFF"), Red = Ui.B("#F05B4F"), Seg = Ui.B("#5A48B8"); static readonly Pen Tick = P("#51607C", 1), Fine = P("#364258", 1), RedP = P("#F05B4F", 1.5), Line = P("#8FB4FF", 2); static Pen P(string c, double w) { var p = new Pen(Ui.B(c), w); if (p.CanFreeze) p.Freeze(); return p; }
    FormattedText Tx(string s, double z, Brush b) => new(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Caps.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), z, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    protected override void OnRender(DrawingContext d)
    {
        double W = ActualWidth, H = ActualHeight, mid = Mid, half = Math.Clamp((H - 24) / 2 - 8, 9, 34); d.DrawRectangle(Bg, null, new Rect(0, 0, W, H)); d.DrawRectangle(Rul, null, new Rect(0, 0, W, 24)); if (To <= From) return; double x0 = X(From), x1 = X(To); d.DrawRoundedRectangle(Row, null, new Rect(Math.Max(-4, x0), mid - half, Math.Max(2, Math.Min(W + 8, x1 - Math.Max(-4, x0))), half * 2), 4, 4);
        double px = Pps / Fps; if (px >= 5) for (long f = (long)Math.Max(0, Math.Floor((T(0) - From) * Fps)); f <= (To - From) * Fps + 0.5; f++) { double x = X(From + f / Fps); if (x > W) break; d.DrawLine(Fine, new Point(x, 24), new Point(x, H)); if (px >= 26) { var n = Tx("f" + f % (long)Math.Round(Fps), 9, Dim); d.DrawText(n, new Point(x - n.Width / 2, 12)); } }
        double[] steps = [0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600]; double st = steps.FirstOrDefault(s => s * Pps >= 70, 1200); for (double t = Math.Floor((T(0) - From) / st) * st; ; t += st) { double x = Math.Round(X(From + t)) + 0.5; if (x > W || t > To - From + 1e-6) break; d.DrawLine(Tick, new Point(x, px >= 26 ? 0 : 12), new Point(x, H)); d.DrawText(Tx(Ui.Time(t + 1e-6, st < 1), 10, Dim), new Point(x + 3, px >= 26 ? -1 : 4)); }
        for (int i = 0; i + 1 < Keys.Count; i++) { double a = X(ToTime(Keys[i].T)), b = X(ToTime(Keys[i + 1].T)); if (b < 0 || a > W || Keys[i].Same(Keys[i + 1])) continue; if (Keys[i].Ease == Ease.Hold) { d.DrawLine(Tick, new Point(Math.Max(a, 0), mid), new Point(Math.Min(b, W), mid)); continue; } d.DrawRoundedRectangle(Seg, null, new Rect(Math.Max(a, -4), mid - 6, Math.Max(1, Math.Min(b, W + 4) - Math.Max(a, -4)), 12), 3, 3); }
        foreach (var k in Keys) { double x = X(ToTime(k.T)); if (x > -10 && x < W + 10) Timeline.Dia(d, x, mid, k == Selected ? 9.5 : 8, k == Selected ? White : Amber); }
        if (Keys.Count == 0) { var t = Tx("No keys yet. Move the box to crop the whole length, or press Add key here first.", 11.5, Dim); d.DrawText(t, new Point(24, mid - 8)); }
        double p = Math.Round(X(Position)) + 0.5; d.DrawLine(RedP, new Point(p, 0), new Point(p, H)); d.DrawGeometry(Red, null, Geometry.Parse($"M{Mpv.N(p - 5)},0 L{Mpv.N(p + 5)},0 L{Mpv.N(p + 5)},6 L{Mpv.N(p)},12 L{Mpv.N(p - 5)},6 Z"));
    }
    Pin? Hit(Point p) => p.Y < 26 ? null : Keys.Where(k => Math.Abs(X(ToTime(k.T)) - p.X) < 10).MinBy(k => Math.Abs(X(ToTime(k.T)) - p.X));
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Down(e.GetPosition(this), e.ClickCount); }
    public void Down(Point p, int clicks = 1)
    {
        _down = p; _moved = false; _drag = Hit(p); if (_drag is not null) { Selected = _drag; Picked?.Invoke(); Scrub?.Invoke(ToTime(_drag.T), true); InvalidateVisual(); return; }
        if (clicks == 2 && p.Y >= 26) { Add?.Invoke(Snap(T(p.X))); return; } Selected = null; Picked?.Invoke(); _scrub = true; Scrub?.Invoke(Snap(T(p.X)), false);
    }
    protected override void OnMouseMove(MouseEventArgs e) { var p = e.GetPosition(this); if (e.LeftButton != MouseButtonState.Pressed) { Cursor = Hit(p) is null ? Cursors.Arrow : Cursors.Hand; return; } Drag(p); }
    public void Drag(Point p) { if (_scrub) { Scrub?.Invoke(Snap(T(p.X)), false); return; } if (_drag is null || !_moved && Math.Abs(p.X - _down.X) < 3) return; _moved = true; _drag.T = ToKey(Snap(T(p.X))); _sort(); Scrub?.Invoke(ToTime(_drag.T), false); InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); Up(e.GetPosition(this)); }
    public void Up(Point p) { if (_scrub) Scrub?.Invoke(Snap(T(p.X)), true); else if (_moved && _drag is not null) { _drop(k => k != _drag && Math.Abs(ToTime(k.T) - ToTime(_drag.T)) < 0.4 / Fps); Changed?.Invoke(); } _scrub = false; _drag = null; }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (Hit(e.GetPosition(this)) is { } k) { Selected = k; Picked?.Invoke(); InvalidateVisual(); Menu?.Invoke(k); } e.Handled = true; }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { Scroll -= e.Delta; Hold(); } else Zoom(Math.Pow(1.0022, e.Delta)); e.Handled = true; }
}
