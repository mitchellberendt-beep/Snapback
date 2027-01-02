using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Snapback;

/// <summary>
/// A copy with a file called trial.txt beside the program is a trial copy. It keeps its settings, clips and everything else in its own folder, never
/// checks for updates and never changes how Windows opens files, so it can run beside the installed Snapback.
/// </summary>
public static class Trial
{
    public static bool On { get; private set; } public static string Root { get; private set; } = ""; public static string Title => On ? "Snapback Trial" : "Snapback";
    /// <summary>The trial as somebody new sees it: empty every time, with the steps about Windows shown, though their buttons change nothing.</summary>
    public static bool New { get; private set; } public static bool Shy => On && !New; public const string Nothing = "Trial: this changes nothing in Windows."; static string Base = ""; const string NewName = "New user", Mark = "made by the new user start.txt";
    /// <summary>Whether another copy from this trial's folder is open, and if so, whether it has a window.</summary>
    public static bool? Open(bool same = true)
    {
        foreach (var p in Process.GetProcessesByName("Snapback")) try { if (p.Id != Environment.ProcessId && p.MainModule?.FileName is { } f && f.StartsWith(Base.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && (same || !f.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))) return p.MainWindowHandle != 0; } catch { } return null;
    }
    /// <summary>Begin empty. Only ever touches the one folder this start made itself, and a folder with anything saved in it is renamed, not deleted.</summary>
    static void Fresh()
    {
        if (Directory.Exists(Root))
        {
            bool mine = File.Exists(Path.Combine(Root, Mark)) && (File.GetAttributes(Root) & FileAttributes.ReparsePoint) == 0, kept = new[] { "Clips", "Exports", "Projects", "Screenshots", "Crash reports" }.Select(x => Path.Combine(Root, x)).Any(x => Directory.Exists(x) && Directory.EnumerateFileSystemEntries(x).Any());
            if (mine && !kept) Directory.Delete(Root, true); else { int n = 1; while (Directory.Exists($"{Root} {n}")) n++; Directory.Move(Root, $"{Root} {n}"); }
        }
        Directory.CreateDirectory(Root); File.WriteAllText(Path.Combine(Root, Mark), "\"Start Snapback as a new user\" made this folder and starts it over every time. If you saved anything in it, it is renamed instead, such as \"New user 1\".");
    }
    /// <summary>A folder of the trial copy, or the usual one.</summary>
    public static string Folder(string name, string usual) { if (!On) return usual; var d = Path.Combine(Root, name); try { Directory.CreateDirectory(d); } catch { } return d; }
#pragma warning disable CA2255 // it has to come before anything reads where the settings are
    [ModuleInitializer]
    internal static void Begin()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "trial.txt"))) return;
        On = true; Root = Base = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..")); if (Environment.GetCommandLineArgs().Contains("--new-user")) { New = true; Root = Path.Combine(Base, NewName); if (Open() is null) Fresh(); } Environment.SetEnvironmentVariable("SNAPBACK_DATA", Path.Combine(Root, "data"));
    }
#pragma warning restore CA2255
}

/// <summary>
/// Writes down when Snapback starts and why it ends. A run without an ending was stopped from outside or crashed, and the next start says so.
/// </summary>
public static class Watch
{
    static string _why = ""; static long _xAt;
    public static void Start()
    {
        try { foreach (var f in Directory.GetFiles(Paths.Data, "running*.txt")) { var id = Path.GetFileNameWithoutExtension(f)[7..]; if (!int.TryParse(id, out int p) || Alive(p)) continue; Log.Write($"The last run (process {id}) never wrote an ending. It crashed or was stopped from outside. Last sign of life: {File.GetLastWriteTime(f):s}"); Dump(p); File.Delete(f); } } catch (Exception e) { Log.Write("watch: " + e.Message); }
        Log.Write($"start: Snapback {Updates.Mine}{(Trial.On ? " trial" : "")}, process {Environment.ProcessId}"); Beat(); var t = new System.Threading.Timer(_ => Beat(), null, 10000, 10000); AppDomain.CurrentDomain.ProcessExit += (_, _) => { t.Dispose(); End("process exit" + (_why == "" ? "" : ", " + _why)); };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Write("crash, nobody caught this: " + x.ExceptionObject);
    }
    /// <summary>Windows keeps a crash report when a program crashes. One that is missing means the program was stopped from outside or ended in an ordinary way.</summary>
    static void Dump(int p)
    {
        var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps", $"Snapback.exe.{p}.dmp"); if (!File.Exists(d)) { Log.Write("Windows has no crash report for it, so it was most likely stopped from outside."); return; }
        if (!Trial.On) { Log.Write("Windows kept a crash report: " + d); return; } var to = Path.Combine(Trial.Folder("Crash reports", ""), $"{File.GetLastWriteTime(d):yyyy-MM-dd HH.mm.ss} process {p}.dmp"); File.Copy(d, to, true); Log.Write("Crash report: " + to);
    }
    static bool Alive(int p) { try { using var x = Process.GetProcessById(p); return x.ProcessName.Equals(Process.GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase); } catch { return false; } }
    static string Mine => Paths.In($"running{Environment.ProcessId}.txt"); static bool _ended; static readonly Lock L = new();
    static void Beat() { lock (L) if (!_ended) try { File.WriteAllText(Mine, $"{DateTime.Now:s}"); } catch { } }
    public static void Why(string s) { _why = s; Log.Write("closing: " + s); }
    public static void End(string s) { lock (L) { if (_ended) return; _ended = true; Log.Write($"end: {s}, code {Environment.ExitCode}"); try { File.Delete(Mine); } catch { } } }
    /// <summary>The close button, Alt+F4 and the taskbar come with a menu command first. A bare close message comes from another program.</summary>
    public static void Listen(Window w) => w.SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)!.AddHook((nint h, int msg, nint p, nint l, ref bool handled) =>
    {
        if (msg == 0x112 && ((int)p & 0xFFF0) == 0xF060) { _xAt = Environment.TickCount64; Log.Write("asked to close: close button, Alt+F4 or taskbar"); } else if (msg == 0x10 && Environment.TickCount64 - _xAt > 1000) Log.Write("asked to close: close message" + (InSendMessage() ? " from another program" : " from Snapback itself or posted")); else if (msg == 0x11) { Log.Write("asked to close: Windows is shutting down, restarting or signing out"); if (w is MainWindow m && !m.EndSession()) handled = true; } return 0;
    });
    [DllImport("user32")] static extern bool InSendMessage();
}
