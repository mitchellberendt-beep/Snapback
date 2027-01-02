namespace Snapback.Capture;
/// <summary>Where the capture side keeps its own small files. Snapback sets it once at the start.</summary>
public static class Store { public static string Dir = AppContext.BaseDirectory; public static Action<string> Log = _ => { }; }
