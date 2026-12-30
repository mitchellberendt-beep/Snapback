using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>Hover for a row of controls: the one under the mouse pops up, opens a little gap and pushes the others aside, gliding from one to the next. Drawing only, so nothing is laid out again.</summary>
public sealed class HoverRow
{
    public static readonly DependencyProperty GlowProperty = DependencyProperty.RegisterAttached("Glow", typeof(Brush), typeof(HoverRow), new PropertyMetadata(Freeze("#1CFFFFFF")));
    public static Brush GetGlow(DependencyObject o) => (Brush)o.GetValue(GlowProperty); public static void SetGlow(DependencyObject o, Brush b) => o.SetValue(GlowProperty, b);
    static Brush Freeze(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    static readonly Brush Lit = Freeze("#5A5CC4F0");
    static bool InView => (Application.Current?.MainWindow as MainWindow)?.Editing == false;

    readonly Panel _p; readonly double _zoom, _gap; readonly List<double> _now = [], _speed = []; double _ax; Point? _mouse; Point _anchor; bool _run; TimeSpan _last;
    public HoverRow(Panel p, double zoom, double gap)
    {
        _p = p; _zoom = Math.Min(zoom, 0.025); _gap = Math.Min(gap, 1.5); // just a slight bump
        p.Background = Brushes.Transparent;
        p.PreviewMouseMove += (_, e) => { if (Mouse.LeftButton == MouseButtonState.Released) At(e.GetPosition(p)); }; p.MouseLeave += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Released) At(null); }; p.PreviewMouseLeftButtonUp += (_, e) => { if (!p.IsMouseOver) At(null); };
        p.IsVisibleChanged += (_, _) => { if (!p.IsVisible) At(null); };
    }
    /// <summary>Where the mouse is over the row, or null once it has left.</summary>
    public void At(Point? m) { if (m is not null && !Settings.Current.Animations) return; _mouse = m; if (m is { } q) _anchor = q; if (!_run && (m is not null || _now.Any(v => v > 0))) { _run = true; _last = default; CompositionTarget.Rendering += Tick; } }
    /// <summary>Draw new children, such as rebuilt track buttons, where the old ones were.</summary>
    public void Refresh() { if (_now.Any(v => v > 0)) { _p.UpdateLayout(); Place(); } }

    void Tick(object? s, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime; if (t == _last) return; double dt = _last == default ? 16 : Math.Min(50, (t - _last).TotalMilliseconds), w0 = 1 / 46.0, fall = Math.Exp(-w0 * dt); _last = t; int n = _p.Children.Count; while (_now.Count < n) _now.Add(0); while (_speed.Count < _now.Count) _speed.Add(0); bool busy = false;
        // Where the row grows from glides after the mouse as well, so coming back in never makes it jump.
        _ax = _now.Any(v => v > 0) ? _ax + (_anchor.X - _ax) * (1 - Math.Exp(-dt / 60)) : _anchor.X; if (_now.Any(v => v > 0) && Math.Abs(_ax - _anchor.X) > 0.5) busy = true;
        for (int i = 0; i < n; i++)
        {
            double to = 0; if (_mouse is { } m && Pops(_p.Children[i]) is { } c && Slot(c) is var r && m.Y >= r.Top - 8 && m.Y <= r.Bottom + 8) { double w = Math.Max(20, r.Width * 1.35), d = Math.Clamp(1 - Math.Abs(m.X - r.X - r.Width / 2) / w, 0, 1); to = d * d * (3 - 2 * d); }
            // Eases in as well as out, instead of starting at full speed.
            double off = _now[i] - to, push = (_speed[i] + w0 * off) * dt, v = Math.Max(0, to + (off + push) * fall); _speed[i] = (_speed[i] - w0 * push) * fall; if (Math.Abs(v - to) < 0.003 && Math.Abs(_speed[i]) < 0.0004) { v = to; _speed[i] = 0; } else busy = true; _now[i] = v;
        }
        Place(); if (!busy) { _run = false; CompositionTarget.Rendering -= Tick; }
    }
    static Rect Slot(FrameworkElement c) { var r = LayoutInformation.GetLayoutSlot(c); var m = c.Margin; return new Rect(r.X + m.Left, r.Y + m.Top, Math.Max(0, r.Width - m.Left - m.Right), Math.Max(0, r.Height - m.Top - m.Bottom)); }
    static FrameworkElement? Pops(UIElement u) => u is FrameworkElement { IsVisible: true } f && (f is ButtonBase || f is Panel) && f.IsEnabled ? f : null;
    void Place()
    {
        // Growth is laid out from the mouse outwards, so what is under the mouse never slides away from it.
        foreach (var line in _p.Children.OfType<FrameworkElement>().Select((c, i) => (c, i, r: Slot(c))).Where(x => x.c.IsVisible).GroupBy(x => Math.Round(x.r.Top / 14)))
        {
            double before = 0, shift = 0; var l = line.ToList(); double Grow((FrameworkElement c, int i, Rect r) x) { double v = x.i < _now.Count ? _now[x.i] : 0; return (x.r.Width * _zoom + _gap) * v; }
            foreach (var x in l) shift += Grow(x) * Math.Clamp((_ax - x.r.X) / Math.Max(1, x.r.Width), 0, 1);
            foreach (var x in l)
            {
                double v = x.i < _now.Count ? _now[x.i] : 0, g = Grow(x), dx = before + g / 2 - shift; before += g;
                if (x.c.RenderTransform is not MatrixTransform { IsFrozen: false } mt) { x.c.RenderTransform = mt = new MatrixTransform(); x.c.RenderTransformOrigin = new Point(0.5, 0.5); Light(x.c); }
                double z = 1 + _zoom * v; mt.Matrix = new Matrix(z, 0, 0, z, dx, -0.5 * v);
            }
        }
    }
    static void Light(DependencyObject o) { if (o is ButtonBase b) SetGlow(b, Lit); if (o is Panel p) foreach (UIElement c in p.Children) Light(c); }

    /// <summary>A small pop for clips and folders in the lists on the left, while watching.</summary>
    public static void Pop(Style item, bool row)
    {
        void Go(object s, bool on)
        {
            if (on && (!InView || !Settings.Current.Animations) || s is not ListBoxItem it) return;
            if (!row) { Zoom(it, on ? 1.012 : 1, 0); Panel.SetZIndex(it, on ? 1 : 0); return; }
            if (Find(it) is not { } g || g.Children.Count < 2) return; Zoom((FrameworkElement)g.Children[0], on ? 1.02 : 1, 0); Zoom((FrameworkElement)g.Children[1], 1, on ? 1 : 0);
        }
        item.Setters.Add(new EventSetter(UIElement.MouseEnterEvent, new MouseEventHandler((s, _) => Go(s, true)))); item.Setters.Add(new EventSetter(UIElement.MouseLeaveEvent, new MouseEventHandler((s, _) => Go(s, false))));
    }
    static Grid? Find(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if ((c as Grid ?? Find(c)) is { } g) return g; } return null; }
    static void Zoom(FrameworkElement e, double z, double x)
    {
        if (e.RenderTransform is not TransformGroup { IsFrozen: false } g) { e.RenderTransform = g = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } }; e.RenderTransformOrigin = new Point(0.5, 0.5); }
        g.Children[0].BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(z, 220)); g.Children[0].BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(z, 220)); g.Children[1].BeginAnimation(TranslateTransform.XProperty, Motion.To(x, 220));
    }
}
