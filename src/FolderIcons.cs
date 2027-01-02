using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Snapback;

/// <summary>The icon Windows File Explorer shows for a folder, including any custom one set on it.</summary>
public static class FolderIcons
{
    static readonly BlockingCollection<(string path, TaskCompletionSource<ImageSource?> done)> _q = [];
    static FolderIcons()
    {
        // Windows shell calls want a single-threaded apartment, so they get a thread of their own.
        var t = new Thread(() => { foreach (var (p, d) in _q.GetConsumingEnumerable()) { ImageSource? r = null; try { r = Read(p, 96); } catch (Exception e) { Log.Write("folder icon: " + e.Message); } d.SetResult(r); } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA); t.Start();
    }
    public static Task<ImageSource?> Get(string path) { var d = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously); _q.Add((path, d)); return d.Task; }

    /// <summary>Whether the folder has an icon of its own that is really there.</summary>
    static bool Own(string path)
    {
        try
        {
            var f = System.IO.Path.Combine(path, "desktop.ini"); if (!System.IO.File.Exists(f)) return false; var l = System.IO.File.ReadAllLines(f).FirstOrDefault(x => x.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase) || x.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase)); if (l is null) return false;
            var v = l[(l.IndexOf('=') + 1)..].Trim(); int c = v.LastIndexOf(','); if (c > 0) v = v[..c]; v = Environment.ExpandEnvironmentVariables(v.Trim('"')); return System.IO.File.Exists(System.IO.Path.Combine(path, v));
        }
        catch { return false; }
    }
    /// <summary>The icon that comes with Snapback for a game, for folders without one of their own.</summary>
    public static ImageSource? Built(string name)
    {
        try { var s = Application.GetResourceStream(new Uri($"pack://application:,,,/Snapback;component/games/{Games.Id(name)}.ico")); using var st = s.Stream; var b = new System.Windows.Media.Imaging.IconBitmapDecoder(st, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.OrderBy(f => f.PixelWidth < 96 ? 10000 - f.PixelWidth : f.PixelWidth).First(); b.Freeze(); return b; }
        catch (System.IO.IOException) { return null; }
    }
    static readonly Dictionary<string, ImageSource?> _games = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The icon of a game: the one on its clips folder, or else the one that comes with Snapback. The folder is read in the background, and later is called if that changes anything.</summary>
    public static ImageSource? Game(string name, Action later)
    {
        if (name == "") return null; if (_games.TryGetValue(name, out var have)) return have; var main = Games.Match(name); var b = _games[name] = main is null ? null : Built(main); string id = Games.Id(main ?? name); if (Library.GameDirs().Find(d => Games.Id(System.IO.Path.GetFileName(d)) == id) is not { } dir || !Own(dir)) return b;
        _ = Load(); return b; async Task Load() { try { if (await Get(dir) is { } i) { _games[name] = i; later(); } } catch (Exception e) { Log.Write("game icon: " + e.Message); } }
    }
    static ImageSource? Read(string path, int size)
    {
        if (!Own(path) && Built(System.IO.Path.GetFileName(path.TrimEnd('\\'))) is { } mine) return mine;
        var id = typeof(IShellItemImageFactory).GUID; SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var f); IntPtr h = IntPtr.Zero;
        try
        {
            if (f.GetImage(new SIZE { cx = size, cy = size }, 0x4 /* icon only */, out h) != 0 || h == IntPtr.Zero) return null;
            var b = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b;
        }
        finally { if (h != IntPtr.Zero) DeleteObject(h); Marshal.ReleaseComObject(f); }
    }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
}
