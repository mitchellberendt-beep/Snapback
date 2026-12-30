using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Snapback;

/// <summary>A native child window that mpv draws into directly, for the least possible latency.</summary>
public sealed class VideoHost : HwndHost
{
    delegate IntPtr WndProcD(IntPtr h, int m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASS { public uint style; public IntPtr proc; public int a, b; public IntPtr inst, icon, cursor, bg; public string? menu; public string name; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern ushort RegisterClassW(ref WNDCLASS c);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32")] static extern IntPtr DefWindowProcW(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32")] static extern IntPtr LoadCursorW(IntPtr i, IntPtr n);
    [DllImport("user32")] static extern IntPtr SetCursor(IntPtr c);
    [DllImport("gdi32")] static extern IntPtr GetStockObject(int i);
    static readonly WndProcD Def = DefWindowProcW;
    static bool _reg;

    public event Action? Uncovered;
    public event Action<IntPtr>? Ready;
    public event Action? LeftDown, DoubleClick, RightClick;
    public event Action<Point>? MouseMoved, Press, Release; public event Action<Point, int>? Wheel;
    /// <summary>When set, the mouse works on the picture itself (the crop box). Points are in screen pixels from the top left.</summary>
    public bool Grab; public Func<Point, int>? CursorFor;
    [DllImport("user32")] static extern IntPtr SetCapture(IntPtr h); [DllImport("user32")] static extern bool ReleaseCapture(); [DllImport("user32")] static extern bool ScreenToClient(IntPtr h, ref PT p); [DllImport("user32")] static extern bool GetCursorPos(out PT p); [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
    static Point At(IntPtr l) => new((short)(l.ToInt64() & 0xFFFF), (short)((l.ToInt64() >> 16) & 0xFFFF));
    /// <summary>Ctrl + wheel on the picture, and dragging it about while it is zoomed in. A press that does not move is still a click.</summary>
    public event Action<Point, int>? CtrlWheel; public event Action<double, double>? Dragged; public Func<bool> CanDrag = () => false; bool _drag, _went; Point _from;
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out RECT r); [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; } public (double w, double h) Pixels { get { GetClientRect(_hwnd, out var r); return (r.r, r.b); } } public IntPtr Hwnd => _hwnd;
    public bool HideCursor;
    IntPtr _hwnd; IntPtr _lastPos;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        if (!_reg)
        {
            var c = new WNDCLASS { style = 8, proc = Marshal.GetFunctionPointerForDelegate(Def), bg = GetStockObject(4), cursor = LoadCursorW(0, 32512), name = "SnapbackVideo" };
            RegisterClassW(ref c); _reg = true;
        }
        // WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS
        _hwnd = CreateWindowExW(0, "SnapbackVideo", "", 0x40000000 | 0x10000000 | 0x02000000 | 0x04000000, 0, 0, 16, 16, parent.Handle, 0, 0, 0);
        Dispatcher.BeginInvoke(() => Ready?.Invoke(_hwnd));
        return new HandleRef(this, _hwnd);
    }
    protected override void DestroyWindowCore(HandleRef h) => DestroyWindow(h.Handle);
    public void BringToFront() { if (_hwnd != 0) SetWindowPos(_hwnd, 0, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }

    protected override IntPtr WndProc(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (m)
        {
            case 0x000F: Uncovered?.Invoke(); break;                     // Windows wants the picture again, such as after minimising
            case 0x0014: if (Uncovered is not null) { handled = true; return 1; } break; // and must not wipe it black first
            case 0x0201 when !Grab && CanDrag(): SetCapture(h); _drag = true; _went = false; _from = At(l); break;
            case 0x0200 when _drag: { var q = At(l); if (!_went && Math.Abs(q.X - _from.X) < 5 && Math.Abs(q.Y - _from.Y) < 5) break; _went = true; var d = q - _from; _from = q; if (d.X != 0 || d.Y != 0) Dragged?.Invoke(d.X, d.Y); break; }
            case 0x0202 when _drag: _drag = false; ReleaseCapture(); if (!_went) LeftDown?.Invoke(); break;
            case 0x0215: _drag = false; break;
            case 0x020A when !Grab && (w.ToInt64() & 8) != 0: { var q = new PT { x = (short)(l.ToInt64() & 0xFFFF), y = (short)((l.ToInt64() >> 16) & 0xFFFF) }; ScreenToClient(h, ref q); CtrlWheel?.Invoke(new Point(q.x, q.y), (short)((w.ToInt64() >> 16) & 0xFFFF)); handled = true; return 0; }
            case 0x0201: if (Grab) { SetCapture(h); Press?.Invoke(At(l)); handled = true; return 0; } LeftDown?.Invoke(); break;
            case 0x0202: if (Grab) { ReleaseCapture(); Release?.Invoke(At(l)); handled = true; return 0; } break;
            case 0x020A: if (Grab) { GetCursorPos(out var wp); ScreenToClient(h, ref wp); Wheel?.Invoke(new Point(wp.x, wp.y), (short)((w.ToInt64() >> 16) & 0xFFFF)); handled = true; return 0; } break;
            case 0x0203: if (Grab) goto case 0x0201; DoubleClick?.Invoke(); break;
            case 0x0205: RightClick?.Invoke(); break;
            case 0x0200: if (l != _lastPos) { _lastPos = l; MouseMoved?.Invoke(new Point((short)(l.ToInt64() & 0xFFFF), (short)((l.ToInt64() >> 16) & 0xFFFF))); } break;
            case 0x0020: if (Grab && CursorFor is { } cf && (l.ToInt64() & 0xFFFF) == 1) { GetCursorPos(out var cp); ScreenToClient(h, ref cp); SetCursor(LoadCursorW(0, cf(new Point(cp.x, cp.y)))); handled = true; return 1; } if (!HideCursor && !Grab && (l.ToInt64() & 0xFFFF) == 1 && (_drag || CanDrag())) { SetCursor(LoadCursorW(0, 32646)); handled = true; return 1; } if (HideCursor) { SetCursor(0); handled = true; return 1; } break;
        }
        return base.WndProc(h, m, w, l, ref handled);
    }
}
