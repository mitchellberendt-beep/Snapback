using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Snapback;

/// <summary>A closer or wider look at the picture. Only what is on screen changes, never the clip or a render.</summary>
public sealed class PicZoom
{
    readonly VideoHost _host; readonly Func<(double w, double h)> _shape; readonly Action _apply;
    /// <summary>How large the picture is against its normal fit, and how far it is moved, as a part of its own size.</summary>
    public double Z { get; private set; } = 1; public double X { get; private set; } public double Y { get; private set; } public bool On => Z != 1; public Func<bool> Ready = () => true;
    public PicZoom(VideoHost host, Func<(double, double)> shape, Action apply)
    {
        _host = host; _shape = shape; _apply = apply; host.CtrlWheel += (p, d) => { if (Ready()) Turn(p, d); }; host.CanDrag = () => On && Ready() && Rect() is var r && (r.w > r.W + 1 || r.h > r.H + 1); host.Dragged += (dx, dy) => Move(dx, dy); host.SizeChanged += (_, _) => { if (On) Move(0, 0); };
    }
    (double w, double h, double W, double H) Rect(double? z = null) { var (W, H) = _host.Pixels; var (w, h) = _shape(); if (w <= 0 || h <= 0) (w, h) = (16, 9); double k = Math.Min(W / w, H / h) * (z ?? Z); return (w * k, h * k, W, H); }
    /// <summary>Zoom around the mouse: what is under it stays there. It catches on the normal size.</summary>
    public void Turn(Point p, double delta)
    {
        double z = Math.Clamp(Z * Math.Pow(1.0015, delta), 0.25, 16); if (Math.Abs(z - 1) < 0.05 || (Z - 1) * (z - 1) < 0) z = 1; if (z == Z) return; var a = Rect(); var b = Rect(z); if (a.W < 2 || a.H < 2) return;
        double qx = p.X - a.W / 2, qy = p.Y - a.H / 2, ox = qx - (qx - X * a.w) / a.w * b.w, oy = qy - (qy - Y * a.h) / a.h * b.h; Z = z; Put(ox, oy);
    }
    internal void Move(double dx, double dy) { var r = Rect(); Put(X * r.w + dx, Y * r.h + dy); }
    void Put(double ox, double oy) { var r = Rect(); if (r.w < 1 || r.h < 1) return; double mx = Math.Max(0, (r.w - r.W) / 2), my = Math.Max(0, (r.h - r.H) / 2); X = Math.Clamp(ox, -mx, mx) / r.w; Y = Math.Clamp(oy, -my, my) / r.h; _apply(); }
    public void Reset() { if (!On) return; Z = 1; X = Y = 0; _apply(); }
}

public partial class MainWindow
{
    PicZoom _zv = null!, _ze = null!;
    void InitZoom()
    {
        _zv = new PicZoom(Video, () => _v is null ? (0, 0) : (Num(_v.Get("dwidth")), Num(_v.Get("dheight"))), () => { if (_v is null) return; _v.Set("video-zoom", Mpv.N(Math.Log2(_zv.Z))); _v.Set("video-pan-x", Mpv.N(_zv.X)); _v.Set("video-pan-y", Mpv.N(_zv.Y)); ZoomBtns(); }) { Ready = () => _path is not null && !_mini };
        _ze = new PicZoom(EditA, () => Eng is null ? (0, 0) : Eng.Moment().Out, () => { if (Eng is null) return; Eng.Look = (_ze.Z, _ze.X, _ze.Y); Eng.Redraw(); ZoomBtns(); }) { Ready = () => Eng is not null && _p.Clips.Count > 0 && CropOf is null && !Comparing };
        BtnZoomV.Click += (_, _) => _zv.Reset(); BtnZoomE.Click += (_, _) => _ze.Reset();
        // Where Windows sends the wheel to the active window instead of the one under the mouse, it arrives here.
        PreviewMouseWheel += (_, e) => { if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return; var h = Editing ? EditA : Video; var p = e.GetPosition(h); if (h.IsVisible && p.X >= 0 && p.Y >= 0 && p.X < h.ActualWidth && p.Y < h.ActualHeight) { double k = h.Pixels.w / Math.Max(1, h.ActualWidth); var z = Editing ? _ze : _zv; if (z.Ready()) z.Turn(new Point(p.X * k, p.Y * k), e.Delta); e.Handled = true; } };
        LineBox.PreviewMouseWheel += (_, e) => { if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return; Line.ZoomAt(e.GetPosition(Line).X, e.Delta); e.Handled = true; };
    }
    static double Num(string? s) => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
    /// <summary>The way back to the normal size shows only while the picture is zoomed.</summary>
    void ZoomBtns()
    {
        void One(Button b, PicZoom z, bool can) { bool on = z.On && can; b.Content = $"Reset view  {z.Z * 100:0}%"; if (on == (b.Visibility == Visibility.Visible)) return; b.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (b == BtnZoomV) Space(); }
        One(BtnZoomV, _zv, true); One(BtnZoomE, _ze, CropOf is null && !Comparing);
    }
}
