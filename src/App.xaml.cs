using System.IO;
using System.IO.Pipes;
using System.Windows;

namespace Snapback;

public partial class App : Application
{
    static readonly string Name = "Snapback-" + (Trial.On ? "trial" : Environment.GetEnvironmentVariable("SNAPBACK_DATA") is null ? "main" : "test");
    Mutex? _mx;
    /// <summary>
    /// WPF asks Windows for its text input manager, and lets go of it again, for every single message. Twice in testing Windows handed back something
    /// unusable and Snapback closed. Keeping one for as long as Snapback runs means it is never taken down and built again.
    /// </summary>
    static object? _text; [System.Runtime.InteropServices.DllImport("msctf")] static extern int TF_CreateThreadMgr([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.IUnknown)] out object? o);

    protected override void OnStartup(StartupEventArgs e)
    {
        Watch.Start(); try { _ = TF_CreateThreadMgr(out _text); } catch (Exception x) { Log.Write("text input: " + x.Message); }
        Theme.Start(Settings.Current); base.OnStartup(e); Theme.Mode();
        DispatcherUnhandledException += (_, x) => { Log.Write("error: " + x.Exception); x.Handled = true; (MainWindow as MainWindow)?.Say("Something went wrong: " + x.Exception.Message, true); };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write("task: " + x.Exception); x.SetObserved(); };
        _mx = new Mutex(true, Name, out bool first);
        if (!first)
        {   // Already open: hand the clip to that window instead of starting a second player.
            try { using var c = new NamedPipeClientStream(".", Name, PipeDirection.Out); c.Connect(1500); using var w = new StreamWriter(c); w.WriteLine(e.Args.Length > 0 ? Path.GetFullPath(e.Args[0]) : ""); w.Flush(); Watch.Why("already open, handed over to that window"); Shutdown(); return; } catch { }
        }
        var win = new MainWindow(e.Args.FirstOrDefault(File.Exists) is { } f ? Path.GetFullPath(f) : null); MainWindow = win; Watch.Listen(win); win.Show();
        _ = Task.Run(async () =>
        {
            while (true)
                try
                {
                    using var s = new NamedPipeServerStream(Name, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await s.WaitForConnectionAsync(); using var r = new StreamReader(s); var line = await r.ReadLineAsync() ?? "";
                    _ = Dispatcher.BeginInvoke(() => win.FromOutside(line));
                }
                catch (Exception x) { Log.Write("pipe: " + x.Message); await Task.Delay(500); }
        });
    }
    protected override void OnExit(ExitEventArgs e) { Watch.Why("normal exit"); FF.KillAll(); _mx?.Dispose(); if (MainWindow is not null || Updates.State == Updates.S.Ready) Updates.Finish(); base.OnExit(e); }
}
