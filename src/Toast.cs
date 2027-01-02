using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Snapback;

/// <summary>A normal Windows notification. Clicking it runs an action.</summary>
public static class Toast
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DATA
    {
        public int size; public IntPtr hwnd; public uint id, flags, callback; public IntPtr icon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string tip; public uint state, mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string info; public uint version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string title; public uint infoFlags; public Guid guid; public IntPtr balloonIcon;
    }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint msg, ref DATA d);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern uint ExtractIconExW(string file, int index, out IntPtr large, out IntPtr small, uint n);
    /// <summary>What Windows last said about the message.</summary>
    public static string Seen { get; private set; } = ""; static bool _hooked, _shown; static Action? _click; static IntPtr _big, _small; static int _turn;

    public static bool Show(Window w, string title, string text, Action click)
    {
        var h = new WindowInteropHelper(w).Handle; if (h == 0) return false; _click = click;
        if (!_hooked) { _hooked = true; HwndSource.FromHwnd(h)!.AddHook(Hook); ExtractIconExW(Environment.ProcessPath!, 0, out _big, out _small, 1); w.Closed += (_, _) => Remove(h); }
        Remove(h); var d = New(h); d.flags = 1 | 2 | 4 | 0x10; d.callback = 0x8001; d.icon = _small; d.tip = Trial.Title; d.title = title.Length > 63 ? title[..63] : title; d.info = text.Length > 255 ? text[..255] : text; d.infoFlags = 4 | 0x20; d.balloonIcon = _big;
        _shown = Shell_NotifyIconW(0, ref d); int turn = ++_turn; _ = Task.Delay(20000).ContinueWith(_ => w.Dispatcher.BeginInvoke(() => { if (turn == _turn) Remove(h); })); return _shown;
    }
    static DATA New(IntPtr h) => new() { size = Marshal.SizeOf<DATA>(), hwnd = h, id = 7, tip = "", info = "", title = "" };
    static void Remove(IntPtr h) { if (!_shown) return; _shown = false; var d = New(h); Shell_NotifyIconW(2, ref d); }
    static IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) { if (msg == 0x8001) Seen = (int)lp switch { 0x402 => "shown", 0x404 => "gone by itself", 0x403 => "taken away", 0x405 => "clicked", _ => Seen }; if (msg == 0x8001 && ((int)lp == 0x405 || (int)lp == 0x202)) { Remove(h); _click?.Invoke(); handled = true; } return 0; }
}
