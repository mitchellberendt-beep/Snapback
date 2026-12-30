using System.IO;
using System.IO.Pipes;
using System.Windows;

namespace Snapback;

public partial class App : Application
{
    static readonly string Name = "Snapback-" + (Environment.GetEnvironmentVariable("SNAPBACK_DATA") is null ? "main" : "test");
    Mutex? _mx;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Log.Write("error: " + x.Exception); x.Handled = true; (MainWindow as MainWindow)?.Say("Something went wrong: " + x.Exception.Message, true); };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write("task: " + x.Exception); x.SetObserved(); };
        _mx = new Mutex(true, Name, out bool first);
        if (!first)
        {   // Already open: hand the clip to that window instead of starting a second player.
            try { using var c = new NamedPipeClientStream(".", Name, PipeDirection.Out); c.Connect(1500); using var w = new StreamWriter(c); w.WriteLine(e.Args.Length > 0 ? Path.GetFullPath(e.Args[0]) : ""); w.Flush(); Shutdown(); return; } catch { }
        }
        var win = new MainWindow(e.Args.FirstOrDefault(File.Exists) is { } f ? Path.GetFullPath(f) : null); MainWindow = win; win.Show();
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
    protected override void OnExit(ExitEventArgs e) { FF.KillAll(); _mx?.Dispose(); if (MainWindow is not null || Updates.State == Updates.S.Ready) Updates.Finish(); base.OnExit(e); }
}
