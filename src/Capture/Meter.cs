using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
namespace Snapback.Capture;

/// <summary>A level meter: green, yellow near the top, red at the top, a line that holds the last peak, and a light that says the sound was cut off.</summary>
public sealed class Meter : FrameworkElement
{
    /// <summary>The same limits as in OBS: yellow from -20 dB, red from -9 dB.</summary>
    const double Low = -60, Mid = -20, Hot = -9; static readonly Brush G = Ui.Fix("#3CCB6C"), Y = Ui.Fix("#F2C53D"), R = Ui.Fix("#F0483C"), G0 = Ui.Fix("#303CCB6C"), Y0 = Ui.Fix("#30F2C53D"), R0 = Ui.Fix("#30F0483C"); double _now = Low, _hold = Low, _db = Low; long _holdAt, _was, _clip, _seen; bool _off;
    public double Shown => _now; public double Held => _hold; public bool Cut => _clip > _seen && Win.Now - _clip < 30_000_000;
    public Meter() { Height = 9; ToolTip = "Green is fine. Yellow is loud. Red is close to too loud. The light at the end comes on when the sound was too loud and got cut off. Click to clear it."; MouseLeftButtonUp += (_, _) => { _seen = Win.Now; InvalidateVisual(); }; Cursor = Cursors.Hand; }
    /// <summary>Called about 30 times a second. It falls more slowly than it rises, so it can be read.</summary>
    public void Set(float level, long clip, bool off = false)
    {
        long t = Win.Now; double dt = Math.Min(0.2, (t - _was) / 1e7); _was = t; _db = level <= 0.001f ? Low : Math.Clamp(20 * Math.Log10(level), Low, 0); double n = _db > _now ? _now + (_db - _now) * (1 - Math.Exp(-dt / 0.035)) : Math.Max(_db, _now - dt * 30), h = _hold; if (_db >= _hold) { h = _db; _holdAt = t; } else if (t - _holdAt > 15_000_000) h = Math.Max(n, _hold - dt * 24);
        if (Math.Abs(n - _now) < 0.05 && Math.Abs(h - _hold) < 0.05 && clip == _clip && off == _off && !(_clip > 0 && t - _clip < 35_000_000)) return; _now = n; _hold = h; _clip = clip; _off = off; InvalidateVisual();
    }
    protected override void OnRender(DrawingContext d)
    {
        double w = Math.Max(10, ActualWidth - 14), h = ActualHeight; double X(double v) => (v - Low) / -Low * w; d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, h)); d.PushOpacity(_off ? 0.35 : 1); void Part(double a, double b, Brush dim, Brush lit) { double x0 = X(a) + (a > Low ? 1 : 0), x1 = X(b), x = Math.Min(x1, X(_now)); d.DrawRoundedRectangle(dim, null, new Rect(x0, 1, x1 - x0, h - 2), 1.5, 1.5); if (x > x0) d.DrawRoundedRectangle(lit, null, new Rect(x0, 1, x - x0, h - 2), 1.5, 1.5); }
        Part(Low, Mid, G0, G); Part(Mid, Hot, Y0, Y); Part(Hot, 0, R0, R); if (_hold > Low + 0.5) d.DrawRectangle(_hold >= Hot ? R : _hold >= Mid ? Y : G, null, new Rect(Math.Max(0, X(_hold) - 2), 0, 2, h)); d.DrawEllipse(Cut ? R : R0, null, new Point(ActualWidth - 5, h / 2), 4, 4); d.Pop();
    }
}
