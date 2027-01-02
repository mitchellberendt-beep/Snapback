using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Snapback.Capture;

/// <summary>The live picture in the Capture tab. Webcams and capture cards can be dragged and resized right on it.</summary>
public sealed class Show : FrameworkElement
{
    WriteableBitmap? _b; Layer? _sel; int _grab = -1; Point _from; (double x, double y, double w, double h) _was; readonly Deck _d; public event Action<Layer?>? Picked; public event Action<bool>? Moved; static readonly Brush Black = Ui.Fix("#05070B"), Knob = Ui.Fix("#FFFFFF"); string _text = "";
    public Layer? Selected { get => _sel; set { _sel = value; InvalidateVisual(); } } public string Text { set { if (_text == value) return; _text = value; InvalidateVisual(); } } public bool Has => _b is not null; double _shape = 16 / 9.0;
    public Show(Deck d) { _d = d; ClipToBounds = true; Focusable = true; FocusVisualStyle = null; }
    /// <summary>A new picture, from the capture thread.</summary>
    public void Put(byte[] px, int w, int h) { var c = (byte[])px.Clone(); Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () => { if (_b is null || _b.PixelWidth != w || _b.PixelHeight != h) { _b = new(w, h, 96, 96, PixelFormats.Bgr32, null); double s = w / (double)h; if (Math.Abs(s - _shape) > 0.01) { _shape = s; InvalidateMeasure(); } InvalidateVisual(); } _b.WritePixels(new Int32Rect(0, 0, w, h), c, w * 4, 0); }); }
    public void Clear() { _b = null; InvalidateVisual(); }
    protected override Size MeasureOverride(Size a) { double w = double.IsInfinity(a.Width) ? 960 : a.Width, h = w / _shape; double most = double.IsInfinity(a.Height) ? MaxHeight : Math.Min(a.Height, MaxHeight); return h > most ? new(w, most) : new(w, h); }
    Rect Pic { get { double w = ActualWidth, h = w / _shape; if (h > ActualHeight) { h = ActualHeight; w = h * _shape; } return new((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h); } }
    Rect Box(Layer l) { var p = Pic; return new(p.X + l.X * p.Width, p.Y + l.Y * p.Height, l.W * p.Width, l.H * p.Height); }
    static Point[] Spots(Rect r) => [r.TopLeft, new(r.X + r.Width / 2, r.Y), r.TopRight, new(r.Right, r.Y + r.Height / 2), r.BottomRight, new(r.X + r.Width / 2, r.Bottom), r.BottomLeft, new(r.X, r.Y + r.Height / 2)];
    protected override void OnRender(DrawingContext d)
    {
        var p = Pic; d.DrawRoundedRectangle(Black, null, new Rect(0, 0, ActualWidth, ActualHeight), 8, 8); if (_b is not null) d.DrawImage(_b, p); if (_text != "") { var t = new FormattedText(_text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Caps.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 14, Knob, 1.25) { MaxTextWidth = Math.Max(50, ActualWidth - 60), TextAlignment = TextAlignment.Center }; if (_b is not null) d.DrawRectangle(Ui.Fix("#A0000000"), null, new Rect(0, ActualHeight / 2 - t.Height / 2 - 12, ActualWidth, t.Height + 24)); d.DrawText(t, new Point(30, ActualHeight / 2 - t.Height / 2)); }
        if (_sel is { Kind: "camera", Show: true } s) { var r = Box(s); var c = Ui.B(s.Color); d.DrawRectangle(null, new Pen(c, 2), r); foreach (var k in Spots(r)) d.DrawRoundedRectangle(Knob, new Pen(Ui.Fix("#20262F"), 1), new Rect(k.X - 5, k.Y - 5, 10, 10), 2, 2); }
    }
    int Hit(Point p) { if (_sel is not { Kind: "camera", Show: true } s) return -1; var k = Spots(Box(s)); for (int i = 0; i < 8; i++) if ((k[i] - p).Length < 11) return i; return Box(s).Contains(p) ? 8 : -1; }
    public void Down(Point p) { Focus(); int h = Hit(p); if (h < 8) { var top = h >= 0 ? _sel : _d.Scene.Pics.LastOrDefault(l => l.Show && l.Kind == "camera" && Box(l).Contains(p)) ?? _d.Scene.Display; if (top != _sel) { Selected = top; Picked?.Invoke(top); } h = Hit(p); } if (h < 0 || _sel is null) return; _grab = h; _from = p; _was = (_sel.X, _sel.Y, _sel.W, _sel.H); }
    public void Drag(Point p, bool keep)
    {
        if (_grab < 0 || _sel is not { } s) { Cursor = Hit(p) switch { 0 or 4 => Cursors.SizeNWSE, 2 or 6 => Cursors.SizeNESW, 1 or 5 => Cursors.SizeNS, 3 or 7 => Cursors.SizeWE, 8 => Cursors.SizeAll, _ => Cursors.Arrow }; return; }
        var r = Pic; double dx = (p.X - _from.X) / r.Width, dy = (p.Y - _from.Y) / r.Height, near = 8 / r.Width, nearY = 8 / r.Height; var (x, y, w, h) = _was; static double Stick(double v, double to, double n) => Math.Abs(v - to) < n ? to : v;
        if (_grab == 8) { x = Stick(Stick(Stick(x + dx, 0, near), 1 - w, near), (1 - w) / 2, near); y = Stick(Stick(Stick(y + dy, 0, nearY), 1 - h, nearY), (1 - h) / 2, nearY); x = Math.Clamp(x, 0.04 - w, 0.96); y = Math.Clamp(y, 0.04 - h, 0.96); }
        else
        {
            double a = x, b = y, c = x + w, e = y + h; if (_grab is 0 or 6 or 7) a = Math.Min(c - 0.04, Stick(a + dx, 0, near)); if (_grab is 2 or 3 or 4) c = Math.Max(a + 0.04, Stick(c + dx, 1, near)); if (_grab is 0 or 1 or 2) b = Math.Min(e - 0.04, Stick(b + dy, 0, nearY)); if (_grab is 4 or 5 or 6) e = Math.Max(b + 0.04, Stick(e + dy, 1, nearY));
            if (keep && _grab % 2 == 0) { double k = (c - a) / w; if (_grab is 0 or 2) b = e - h * k; else e = b + h * k; } (x, y, w, h) = (a, b, c - a, e - b);
        }
        (s.X, s.Y, s.W, s.H) = (x, y, w, h); InvalidateVisual(); Moved?.Invoke(false);
    }
    public void Up() { if (_grab < 0) return; _grab = -1; Moved?.Invoke(true); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Down(e.GetPosition(this)); if (_grab >= 0) CaptureMouse(); e.Handled = true; } protected override void OnMouseMove(MouseEventArgs e) => Drag(e.GetPosition(this), Keyboard.Modifiers == ModifierKeys.Shift); protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); Up(); }
    /// <summary>The arrow keys move the chosen webcam a little.</summary>
    protected override void OnKeyDown(KeyEventArgs e) { if (_sel is not { Kind: "camera" } s || e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return; double k = Keyboard.Modifiers == ModifierKeys.Shift ? 0.02 : 0.002; if (e.Key == Key.Left) s.X -= k; else if (e.Key == Key.Right) s.X += k; else if (e.Key == Key.Up) s.Y -= k; else s.Y += k; InvalidateVisual(); Moved?.Invoke(true); e.Handled = true; }
}
