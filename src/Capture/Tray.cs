using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Snapback.Capture;

/// <summary>
/// The signs that something is being captured: on the taskbar button and in the corner by the clock. A filled red dot means recording.
/// A filled disc with an arrow ring drawn inside it means replay is on. They differ in shape as well as colour.
/// </summary>
public sealed class Tray
{
    readonly Window _w; readonly Deck _d; readonly nint _h; string _now = "", _look = ""; nint _icon; bool _in; readonly uint _born = RegisterWindowMessageW("TaskbarCreated"); public string State => _now; public event Action<string>? Chosen;
    public Tray(Window w, Deck d) { _w = w; _d = d; _h = new WindowInteropHelper(w).EnsureHandle(); HwndSource.FromHwnd(_h)!.AddHook(Hook); _w.IsVisibleChanged += (_, _) => { if (!_gone) Update(); }; Update(); } bool _gone;
    public static void Mark(DrawingContext c, bool rec, double x, double y, double s, string? color = null)
    {
        var k = Signs.Parse(color ?? Signs.Of(rec)); var ink = new SolidColorBrush(k); ink.Freeze(); var back = Signs.Behind(k); var o = new Point(x, y);
        if (rec) { c.DrawEllipse(back, null, o, s, s); c.DrawEllipse(ink, null, o, s * 0.8, s * 0.8); return; }
        // A soft glow in the same color around the disc. The smallest icons use all their room for the shape.
        if (s > 8.5) { double d = s * (s > 20 ? Room : 0.8); Color At(byte a) => Color.FromArgb(a, k.R, k.G, k.B); var glow = new RadialGradientBrush(new GradientStopCollection { new(At(215), 0), new(At(215), d / s), new(At(95), d / s + (1 - d / s) * 0.4), new(At(28), d / s + (1 - d / s) * 0.75), new(At(0), 1) }); glow.Freeze(); c.DrawEllipse(glow, null, o, s, s); s = d; } c.DrawEllipse(ink, null, o, s, s); ink = (SolidColorBrush)back;
        // Three quarters of a ring with a big arrowhead at the top left, open in the middle, so it can't be taken for the dot.
        double r = s * 0.52, w = s * 0.24; var g = new StreamGeometry(); using (var q = g.Open()) { q.BeginFigure(new(x, y - r), false, false); q.ArcTo(new(x - r, y), new(r, r), 0, true, SweepDirection.Clockwise, true, false); } c.DrawGeometry(null, new Pen(ink, w), g);
        var a = new StreamGeometry(); using (var q = a.Open()) { q.BeginFigure(new(x - s * 0.5, y - r), true, true); q.LineTo(new(x + s * 0.08, y - r - s * 0.34), true, false); q.LineTo(new(x + s * 0.08, y - r + s * 0.34), true, false); } c.DrawGeometry(ink, null, a);
    }
    /// <summary>How much of a picture inside Snapback the sign itself takes. The rest is for the glow.</summary>
    const double Room = 0.72;
    static RenderTargetBitmap Paint(int n, Action<DrawingContext> a) { var v = new DrawingVisual(); using (var c = v.RenderOpen()) a(c); var b = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b; }
    /// <summary>Snapback's own icon with the sign in its corner.</summary>
    public static BitmapSource Whole(bool? rec, int n, bool warn = false) { var d = BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); var f = d.Frames.OrderBy(x => x.PixelWidth < n ? 1000 : x.PixelWidth).First(); return Paint(n, c => { c.DrawImage(f, new Rect(0, 0, n, n)); if (rec is { } r) Mark(c, r, n * 0.63, n * 0.63, n * 0.37); if (warn) Bang(c, n * 0.27, n * 0.27, n * 0.27); }); }
    /// <summary>A yellow disc with an exclamation mark: a game's sound isn't recorded.</summary>
    static void Bang(DrawingContext c, double x, double y, double s) { c.DrawEllipse(Ui.Fix("#141006"), null, new Point(x, y), s, s); c.DrawEllipse(Ui.Fix("#FFC21A"), null, new Point(x, y), s * 0.86, s * 0.86); var k = Ui.Fix("#141006"); c.DrawRectangle(k, null, new Rect(x - s * 0.13, y - s * 0.56, s * 0.26, s * 0.66)); c.DrawEllipse(k, null, new Point(x, y + s * 0.42), s * 0.16, s * 0.16); }
    public static BitmapSource Small(bool rec, bool warn = false, string? color = null, int n = 32) => Paint(n, c => { double m = n / 2.0, s = m - n / 32.0; if (n >= 48 && (rec || warn)) s *= Room; if (warn && !rec) Bang(c, m, m, s); else Mark(c, rec, m, m, s, color); });
    /// <summary>The size Windows draws icons at by the clock, so it doesn't have to shrink them.</summary>
    static int Fit => Math.Clamp(GetSystemMetrics(49), 16, 64); [DllImport("user32")] static extern int GetSystemMetrics(int i);
    public void Update()
    {
        // A hidden window always has an icon here, or there would be no way back to it.
        bool warn = _d.Missing is not null; string now = _d.Recording ? "rec" : _d.Replay ? "replay" : _w.IsVisible || !_w.IsLoaded ? "" : "idle"; string look = now + (warn ? "!" : "") + (now == "" ? "" : Signs.Of(now == "rec")); if (look != _look || _icon == 0 && now != "") { _look = look; _now = now; if (_icon != 0) { DestroyIcon(_icon); _icon = 0; } _w.TaskbarItemInfo ??= new(); _w.TaskbarItemInfo.Overlay = now is "" or "idle" ? null : Small(now == "rec", warn); if (now != "") _icon = Make(Whole(now == "idle" ? null : now == "rec", Fit, warn)); }
        _w.TaskbarItemInfo ??= new(); string tip = now == "rec" ? Trial.Title + " is recording" : now == "replay" ? _d.Running ? Trial.Title + ": instant replay is on" : Trial.Title + ": instant replay is waiting" : now == "idle" ? Trial.Title : ""; if (_d.Missing is { } m && now != "") tip = (tip + ". " + m.Name + "'s sound may not be recorded") is var all && all.Length > 127 ? all[..127] : all; _w.TaskbarItemInfo.Description = tip; var d = new DATA { size = Marshal.SizeOf<DATA>(), hwnd = _h, id = 9, flags = 1 | 2 | 4, callback = 0x8002, icon = _icon, tip = tip, info = "", title = "" }; if (now == "") { if (_in) Shell_NotifyIconW(2, ref d); _in = false; return; } if (!Shell_NotifyIconW(_in ? 1u : 0u, ref d) && _in) Shell_NotifyIconW(0, ref d); _in = true;
    }
    /// <summary>Where Windows keeps the icon. Empty when it has none.</summary>
    public string Place() { var i = new SPOT { size = Marshal.SizeOf<SPOT>(), hwnd = _h, id = 9 }; return Shell_NotifyIconGetRect(ref i, out var r) >= 0 ? $"{r.l},{r.t} {r.r - r.l}x{r.b - r.t}" : ""; } [StructLayout(LayoutKind.Sequential)] struct SPOT { public int size; public nint hwnd; public uint id; public Guid guid; } [StructLayout(LayoutKind.Sequential)] struct BOX { public int l, t, r, b; } [DllImport("shell32")] static extern int Shell_NotifyIconGetRect(ref SPOT i, out BOX r);
    public void Remove() { _gone = true; if (!_in) return; var d = new DATA { size = Marshal.SizeOf<DATA>(), hwnd = _h, id = 9, tip = "", info = "", title = "" }; Shell_NotifyIconW(2, ref d); _in = false; }
    static nint Make(BitmapSource b) { int n = b.PixelWidth; var px = new byte[n * n * 4]; new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0).CopyPixels(px, n * 4, 0); var mask = new byte[n * n / 8]; nint c = CreateBitmap(n, n, 1, 32, px), m = CreateBitmap(n, n, 1, 1, mask); var i = new INFO { icon = true, mask = m, color = c }; nint r = CreateIconIndirect(ref i); DeleteObject(c); DeleteObject(m); return r; }
    public List<object> Menu()
    {
        var l = new List<object> { Ui.Item("", "Open " + Trial.Title, null, () => Chosen?.Invoke("open")), new System.Windows.Controls.Separator() }; if (_d.Replay) for (int i = 0; i < 3; i++) { int k = i; l.Add(Ui.Item("\uE74E", "Save the last " + Page.Span(_d.S.Secs[k]), Shortcuts.Shown(_d.S.Keys[k]), () => _ = _d.Save(k))); } l.Add(Ui.Item(_d.Recording ? "\uE71A" : "\uE7C8", _d.Recording ? "Stop recording" : "Start recording", Shortcuts.Shown(_d.S.Keys[3]), () => _ = _d.Record())); if (_d.Replay) l.Add(Ui.Item("\uE71A", "Turn instant replay off", null, () => _d.SetReplay(false))); l.Add(new System.Windows.Controls.Separator()); l.Add(Ui.Item("\uE7E8", "Quit Snapback", null, () => Chosen?.Invoke("quit"))); return l;
    }
    nint Hook(nint h, int msg, nint w, nint l, ref bool handled) { if (msg == _born) { _in = false; Update(); } else if (msg == 0x8002) { int e = (int)l & 0xFFFF; if (e == 0x202) Chosen?.Invoke("open"); else if (e == 0x205) { SetForegroundWindow(_h); Ui.Popup(Menu()); } handled = true; } return 0; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DATA { public int size; public nint hwnd; public uint id, flags, callback; public nint icon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string tip; public uint state, mask; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string info; public uint version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string title; public uint infoFlags; public Guid guid; public nint balloon; }
    [StructLayout(LayoutKind.Sequential)] struct INFO { public bool icon; public int x, y; public nint mask, color; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint msg, ref DATA d); [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string s); [DllImport("user32")] static extern bool DestroyIcon(nint i); [DllImport("user32")] static extern nint CreateIconIndirect(ref INFO i); [DllImport("gdi32")] static extern nint CreateBitmap(int w, int h, uint p, uint b, byte[] d); [DllImport("gdi32")] static extern bool DeleteObject(nint o); [DllImport("user32")] static extern bool SetForegroundWindow(nint h);
}
