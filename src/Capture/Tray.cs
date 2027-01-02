using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Snapback.Capture;

/// <summary>
/// The signs that something is being captured: on the taskbar button and in the corner by the clock. A filled red dot means recording.
/// A blue ring with an arrow-like gap means replay is on. They differ in shape as well as colour.
/// </summary>
public sealed class Tray
{
    readonly Window _w; readonly Deck _d; readonly nint _h; string _now = ""; nint _icon; bool _in; readonly uint _born = RegisterWindowMessageW("TaskbarCreated"); public string State => _now; public event Action<string>? Chosen;
    public Tray(Window w, Deck d) { _w = w; _d = d; _h = new WindowInteropHelper(w).EnsureHandle(); HwndSource.FromHwnd(_h)!.AddHook(Hook); Update(); }
    public static void Mark(DrawingContext c, bool rec, double x, double y, double s)
    {
        c.DrawEllipse(Brushes.White, null, new Point(x, y), s, s); if (rec) { c.DrawEllipse(Ui.Fix("#E02B20"), null, new Point(x, y), s * 0.84, s * 0.84); return; }
        c.DrawEllipse(Ui.Fix("#1466C8"), null, new Point(x, y), s * 0.84, s * 0.84); double r = s * 0.46; var g = new StreamGeometry(); using (var k = g.Open()) { k.BeginFigure(new(x - r * 0.2, y - r), false, false); k.ArcTo(new(x - r, y - r * 0.05), new(r, r), 0, true, SweepDirection.Clockwise, true, false); } c.DrawGeometry(null, new Pen(Brushes.White, s * 0.2), g);
        var a = new StreamGeometry(); using (var k = a.Open()) { k.BeginFigure(new(x - r * 1.05, y - r * 0.98), true, true); k.LineTo(new(x + r * 0.05, y - r * 1.6), true, false); k.LineTo(new(x + r * 0.05, y - r * 0.35), true, false); } c.DrawGeometry(Brushes.White, null, a);
    }
    static RenderTargetBitmap Paint(int n, Action<DrawingContext> a) { var v = new DrawingVisual(); using (var c = v.RenderOpen()) a(c); var b = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b; }
    /// <summary>Snapback's own icon with the sign in its corner.</summary>
    public static BitmapSource Whole(bool? rec, int n) { var d = BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); var f = d.Frames.OrderBy(x => x.PixelWidth < n ? 1000 : x.PixelWidth).First(); return Paint(n, c => { c.DrawImage(f, new Rect(0, 0, n, n)); if (rec is { } r) Mark(c, r, n * 0.68, n * 0.68, n * 0.32); }); }
    public static BitmapSource Small(bool rec) => Paint(32, c => Mark(c, rec, 16, 16, 15));
    public void Update()
    {
        string now = _d.Recording ? "rec" : _d.Replay ? "replay" : ""; if (now != _now || _icon == 0 && now != "") { _now = now; if (_icon != 0) { DestroyIcon(_icon); _icon = 0; } _w.TaskbarItemInfo ??= new(); _w.TaskbarItemInfo.Overlay = now == "" ? null : Small(now == "rec"); if (now != "") _icon = Make(Whole(now == "rec", 32)); }
        _w.TaskbarItemInfo ??= new(); string tip = now == "rec" ? Trial.Title + " is recording" : now == "replay" ? _d.Running ? Trial.Title + ": instant replay is on" : Trial.Title + ": instant replay is waiting" : ""; _w.TaskbarItemInfo.Description = tip; var d = new DATA { size = Marshal.SizeOf<DATA>(), hwnd = _h, id = 9, flags = 1 | 2 | 4, callback = 0x8002, icon = _icon, tip = tip, info = "", title = "" }; if (now == "") { if (_in) Shell_NotifyIconW(2, ref d); _in = false; return; } if (!Shell_NotifyIconW(_in ? 1u : 0u, ref d) && _in) Shell_NotifyIconW(0, ref d); _in = true;
    }
    /// <summary>Where Windows keeps the icon. Empty when it has none.</summary>
    public string Place() { var i = new SPOT { size = Marshal.SizeOf<SPOT>(), hwnd = _h, id = 9 }; return Shell_NotifyIconGetRect(ref i, out var r) >= 0 ? $"{r.l},{r.t} {r.r - r.l}x{r.b - r.t}" : ""; } [StructLayout(LayoutKind.Sequential)] struct SPOT { public int size; public nint hwnd; public uint id; public Guid guid; } [StructLayout(LayoutKind.Sequential)] struct BOX { public int l, t, r, b; } [DllImport("shell32")] static extern int Shell_NotifyIconGetRect(ref SPOT i, out BOX r);
    public void Remove() { if (!_in) return; var d = new DATA { size = Marshal.SizeOf<DATA>(), hwnd = _h, id = 9, tip = "", info = "", title = "" }; Shell_NotifyIconW(2, ref d); _in = false; }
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
