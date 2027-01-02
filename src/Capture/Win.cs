using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace Snapback.Capture;

/// <summary>Finding programs and their windows by .exe, and the one clock everything is timed against.</summary>
public static class Win
{
    /// <summary>Windows' own running clock in units of 100 nanoseconds. Window frames and sound packets are both stamped with it.</summary>
    public static long Now => (long)((Int128)Stopwatch.GetTimestamp() * 10_000_000 / Stopwatch.Frequency);

    public record App(string Exe, nint Hwnd, string Title, int W, int H, int Pid) { string? _n; public string Name => _n ??= Names.Of(Exe, Finder.PathOf(Pid), Title); }
    /// <summary>Programs with a visible window, one entry each, by their largest window.</summary>
    public static List<App> Apps()
    {
        var l = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase); EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true; DwmGetWindowAttribute(h, 14, out int cloaked, 4); if (cloaked != 0) return true; GetWindowThreadProcessId(h, out int pid); if (pid == Environment.ProcessId || Exe(pid) is not { } exe || exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return true;
            GetClientRect(h, out var r); int w = r.R - r.L, t = r.B - r.T; if (w < 200 || t < 150) return true; var s = new StringBuilder(200); GetWindowText(h, s, 200); if (s.Length == 0) return true; if (!l.TryGetValue(exe, out var o) || (long)w * t > (long)o.W * o.H) l[exe] = new(exe, h, s.ToString().Trim(), w, t, pid); return true;
        }, 0); if (Finder.Only is { } only) foreach (var k in l.Keys.Where(k => !only.Contains(k)).ToList()) l.Remove(k); return l.Values.OrderBy(a => a.Exe, StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static App? Find(string exe) => Apps().Find(a => a.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
    static string? Exe(int pid) { nint p = OpenProcess(0x1000, false, pid); if (p == 0) return null; try { var b = new StringBuilder(600); int n = 600; return QueryFullProcessImageName(p, 0, b, ref n) ? Path.GetFileName(b.ToString()) : null; } finally { CloseHandle(p); } }
    /// <summary>The first process of a program. Its helpers, which often make the sound, are started by it.</summary>
    public static int Root(string exe)
    {
        var parent = new Dictionary<int, int>(); nint s = CreateToolhelp32Snapshot(2, 0); if (s == -1) return 0; try { var e = new Entry { Size = Marshal.SizeOf<Entry>() }; for (bool ok = Process32First(s, ref e); ok; ok = Process32Next(s, ref e)) if (e.Name.Equals(exe, StringComparison.OrdinalIgnoreCase)) parent[e.Pid] = e.Parent; } finally { CloseHandle(s); }
        return parent.Where(p => !parent.ContainsKey(p.Value)).OrderByDescending(p => parent.Values.Count(v => v == p.Key)).Select(p => p.Key).FirstOrDefault();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mon { public int Size; public Rect A, B; public int F; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
    /// <summary>The monitor most of a window is on, by the same name Board uses.</summary>
    public static string MonitorOf(nint h) { var m = new Mon { Size = Marshal.SizeOf<Mon>() }; return GetMonitorInfo(MonitorFromWindow(h, 2), ref m) ? m.Name : ""; }
    [DllImport("user32")] static extern nint MonitorFromWindow(nint h, int f); [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(nint m, ref Mon i); [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string n, int m, byte[] d);
    public delegate bool EnumProc(nint h, nint l); [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Entry { public int Size, Usage, Pid; public nint Heap; public int Module, Threads, Parent, Pri, Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; }
    [DllImport("user32")] static extern bool EnumWindows(EnumProc p, nint l); [DllImport("user32")] static extern bool IsWindowVisible(nint h); [DllImport("user32")] static extern bool IsIconic(nint h); [DllImport("user32")] public static extern bool IsWindow(nint h);
    [DllImport("user32")] static extern int GetWindowThreadProcessId(nint h, out int pid); [DllImport("user32")] static extern bool GetClientRect(nint h, out Rect r); [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int a, out int v, int n); [DllImport("dwmapi")] public static extern int DwmFlush();
    [DllImport("kernel32")] static extern nint OpenProcess(int a, bool i, int pid); [DllImport("kernel32")] static extern bool CloseHandle(nint h); [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(nint p, int f, StringBuilder b, ref int n);
    [DllImport("kernel32")] static extern nint CreateToolhelp32Snapshot(int f, int pid); [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool Process32First(nint s, ref Entry e); [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Process32Next(nint s, ref Entry e);
        [DllImport("user32")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int t, int f);
    [DllImport("winmm")] public static extern int timeBeginPeriod(int ms);
}
