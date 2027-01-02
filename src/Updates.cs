using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;

namespace Snapback;

public sealed class UpdateFile { public string Path { get; set; } = ""; public string Sha { get; set; } = ""; public long Size { get; set; } public string Url { get; set; } = ""; }
public sealed class UpdateInfo { public string Version { get; set; } = ""; public List<string> Notes { get; set; } = []; public UpdateFile Setup { get; set; } = new(); public List<UpdateFile> Files { get; set; } = []; }

/// <summary>
/// New versions come from the project's GitHub releases. Only files that changed are downloaded, each one is checked against its fingerprint, and
/// they are put in place when Snapback closes. When something big changed, the full installer runs instead. Nothing about the user is sent.
/// </summary>
public static class Updates
{
    public static readonly Version Mine = Trim(Assembly.GetExecutingAssembly().GetName().Version ?? new(0, 0, 0));
    static readonly string Repo = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateRepo")?.Value ?? "";
    /// <summary>Tests can stand in for GitHub, but only from this PC.</summary>
    static readonly string? Local = Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1" && Environment.GetEnvironmentVariable("SNAPBACK_UPDATE") is { } u && u.StartsWith("http://127.0.0.1:") ? u.TrimEnd('/') : null;
    static string Feed => Local is not null ? Local + "/update.json" : $"https://github.com/{Repo}/releases/latest/download/update.json";
    static bool Ours(string url) => url.StartsWith(Local is not null ? Local + "/" : $"https://github.com/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase);
    public static bool On => Local is not null || !Trial.On && Repo.Contains('/');
    static readonly HttpClient Web = Make(); static HttpClient Make() { var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Snapback"); return h; }

    public enum S { Idle, Checking, Current, Found, Loading, Ready, Failed }
    public static S State { get; private set; } public static UpdateInfo? Found { get; private set; } public static double Progress { get; private set; } public static string Problem { get; private set; } = ""; public static event Action? Changed;
    static readonly string Root = AppContext.BaseDirectory.TrimEnd('\\'), Stage = Paths.In("update"); static List<UpdateFile>? _swap; static string? _setup; static bool _restart;
    static void Set(S s) { State = s; Changed?.Invoke(); }
    static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>What still says "old" was in use while the last update was put in place.</summary>
    public static void Tidy() { try { foreach (var f in Directory.EnumerateFiles(Root, "*.old-snapback", SearchOption.AllDirectories)) try { File.Delete(f); } catch { } if (Directory.Exists(Stage)) Directory.Delete(Stage, true); } catch (Exception e) { Log.Write("update tidy: " + e.Message); } }

    public static async Task Check()
    {
        if (!On || State is S.Checking or S.Loading or S.Ready) return; Set(S.Checking);
        try
        {
            using var stop = new CancellationTokenSource(20000); var i = Json.Parse<UpdateInfo>(await Web.GetStringAsync(Feed, stop.Token)) ?? throw new InvalidDataException("empty"); if (!Version.TryParse(i.Version, out var v)) throw new InvalidDataException("version");
            if (Trim(v) <= Mine) { Set(S.Current); return; } Found = i; Set(S.Found);
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { Set(S.Current); }
        catch (Exception e) { Log.Write("update check: " + e.Message); Problem = "Couldn't check for updates. Try again when you're online."; Set(S.Failed); }
    }
    static string Safe(string rel) { var f = Path.GetFullPath(Path.Combine(Root, rel)); if (Path.IsPathRooted(rel) || !f.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("path " + rel); return f; }
    static string Sha(string f) { using var s = File.OpenRead(f); return Convert.ToHexString(SHA256.HashData(s)); }
    public static async Task Download()
    {
        if (Found is not { } i || State is S.Loading or S.Ready) return; Progress = 0; Set(S.Loading);
        try
        {
            if (Directory.Exists(Stage)) Directory.Delete(Stage, true); Directory.CreateDirectory(Stage);
            var need = await Task.Run(() => i.Files.Where(f => { var p = Safe(f.Path); return !File.Exists(p) || new FileInfo(p).Length != f.Size || !Sha(p).Equals(f.Sha, StringComparison.OrdinalIgnoreCase); }).ToList());
            bool full = i.Files.Count == 0 || need.Any(f => f.Url.Length == 0); var get = full ? [i.Setup] : need; long total = Math.Max(1, get.Sum(f => f.Size)), done = 0;
            for (int n = 0; n < get.Count; n++)
            {
                var f = get[n]; if (!Ours(f.Url)) throw new InvalidDataException("address " + f.Url); var to = Path.Combine(Stage, full ? "SnapbackSetup.exe" : n + ".bin"); using var r = await Web.GetAsync(f.Url, HttpCompletionOption.ResponseHeadersRead); r.EnsureSuccessStatusCode();
                await using (var a = await r.Content.ReadAsStreamAsync()) await using (var b = File.Create(to)) { var buf = new byte[1 << 17]; int k; long last = 0; while ((k = await a.ReadAsync(buf)) > 0) { await b.WriteAsync(buf.AsMemory(0, k)); done += k; if (Environment.TickCount64 - last > 100) { last = Environment.TickCount64; Progress = (double)done / total; Changed?.Invoke(); } } }
                if (new FileInfo(to).Length != f.Size || !(await Task.Run(() => Sha(to))).Equals(f.Sha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("the download of " + f.Path + " was damaged");
            }
            if (full) _setup = Path.Combine(Stage, "SnapbackSetup.exe"); else _swap = need; Progress = 1; Set(S.Ready);
        }
        catch (Exception e) { Log.Write("update: " + e); Problem = "The update didn't download properly, so nothing was changed. Try again."; Set(S.Failed); }
    }
    public static void Restart() => _restart = true;
    public static void Stay() => _restart = false;
    /// <summary>Called as Snapback closes. A file in use can be renamed but not replaced, so the old one steps aside first. If anything fails, everything goes back.</summary>
    public static void Finish()
    {
        if (State != S.Ready) return;
        try
        {
            if (_setup is not null) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_setup) { UseShellExecute = false, ArgumentList = { "/update", "/dir=" + Path.GetDirectoryName(Root), "/wait=" + Environment.ProcessId, _restart ? "/open" : "/quiet", Local is not null ? "/nolinks" : "/update" } }); return; }
            var moved = new List<(string to, string old)>(); var made = new List<string>();
            try { for (int n = 0; n < _swap!.Count; n++) { var to = Safe(_swap[n].Path); Directory.CreateDirectory(Path.GetDirectoryName(to)!); if (File.Exists(to)) { var old = to + ".old-snapback"; if (File.Exists(old)) File.Delete(old); File.Move(to, old); moved.Add((to, old)); } File.Copy(Path.Combine(Stage, n + ".bin"), to); made.Add(to); } }
            catch { foreach (var m in made) try { File.Delete(m); } catch { } foreach (var (to, old) in moved) try { File.Move(old, to, true); } catch (Exception e) { Log.Write("update undo: " + e.Message); } throw; }
            Setup.Version(Found!.Version); if (_restart) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false });
        }
        catch (Exception e) { Log.Write("update finish: " + e); }
    }
}
