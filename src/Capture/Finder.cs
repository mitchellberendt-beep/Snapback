using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
namespace Snapback.Capture;

public enum Sort { Game, Chat, Music, Other, LeaveOut }
/// <summary>A program that is making sound, or can. Its helpers are counted with it.</summary>
public sealed class SoundApp { public string Exe = "", Name = "", Path = ""; public HashSet<int> Roots = []; public float Level; public bool Active; public Sort Sort; public string Why = ""; }

/// <summary>Lists the programs Windows has a sound session for, and sorts them. It reads names and levels only; nothing is recorded here.</summary>
public static class Finder
{
    record P(int Pid, int Parent, string Exe);
    /// <summary>During automated checks, nothing but these programs is ever looked at, listened to or captured.</summary>
    public static HashSet<string>? Only;
    public static List<SoundApp> Look(Rules rules, string? game)
    {
        var ps = Procs(); var l = new Dictionary<string, SoundApp>(StringComparer.OrdinalIgnoreCase); int me = Environment.ProcessId; var e = (IMMDeviceEnumerator)new MMDeviceEnumerator(); if (e.EnumAudioEndpoints(0, 1, out var c) < 0) return []; c.GetCount(out uint n); var iid = typeof(IAudioSessionManager2).GUID;
        for (uint i = 0; i < n; i++)
        {
            if (c.Item(i, out var d) < 0 || d.Activate(ref iid, 23, 0, out var o) < 0) continue; if (((IAudioSessionManager2)o).GetSessionEnumerator(out var se) < 0) continue; se.GetCount(out int k);
            for (int j = 0; j < k; j++) { if (se.GetSession(j, out var s) < 0) continue; s.GetState(out int st); s.GetProcessId(out int pid); float v = 0; if (s is IAudioMeterInformation m) m.GetPeakValue(out v); bool sys = s.IsSystemSoundsSession() == 0; Marshal.ReleaseComObject(s); if (sys || st == 2 || pid == 0 || pid == me || !ps.TryGetValue(pid, out var p)) continue; var a = Add(l, p, ps); a.Level = Math.Max(a.Level, v); a.Active |= st == 1; }
            Marshal.ReleaseComObject(se); Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(d);
        }
        // The game is listened to from the start, even before its first sound.
        if (game is not null) foreach (var p in ps.Values.Where(p => p.Exe.Equals(game, StringComparison.OrdinalIgnoreCase))) Add(l, p, ps);
        if (Only is not null) foreach (var k in l.Keys.Where(k => !Only.Contains(k)).ToList()) l.Remove(k);
        foreach (var a in l.Values) { (a.Sort, a.Why) = rules.For(a.Exe, a.Path, game); if (a.Name == System.IO.Path.GetFileNameWithoutExtension(a.Exe) && a.Exe.Equals(game, StringComparison.OrdinalIgnoreCase) && Win.Find(a.Exe) is { } w) a.Name = w.Name; }
        // Windows gives a program's sound together with everything it started, so a launcher would bring the game along and it would be heard twice.
        foreach (var a in l.Values) if (a.Sort != Sort.LeaveOut) foreach (var b in l.Values) if (a != b && b.Roots.Any(r => Above(r, ps).Any(a.Roots.Contains))) { a.Sort = Sort.LeaveOut; a.Why = $"it started {b.Name}, whose sound would be doubled"; }
        return [.. l.Values.OrderBy(a => a.Sort).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];
    }
    static SoundApp Add(Dictionary<string, SoundApp> l, P p, Dictionary<int, P> ps)
    {
        // Browsers and Discord play sound from helpers. Go up while the parent is the same program, or the helper lives in the program's own folder.
        string path = PathOf(p.Pid); while (ps.TryGetValue(p.Parent, out var q) && q.Pid != p.Pid && (q.Exe.Equals(p.Exe, StringComparison.OrdinalIgnoreCase) || Helper(p.Exe) && Inside(path, PathOf(q.Pid)))) { p = q; path = PathOf(p.Pid); }
        if (!l.TryGetValue(p.Exe, out var a)) { l[p.Exe] = a = new() { Exe = p.Exe, Path = path, Name = Names.Of(p.Exe, path, "") }; } a.Roots.Add(p.Pid); return a;
    }
    static bool Helper(string exe) => exe.Contains("helper", StringComparison.OrdinalIgnoreCase) || exe.Contains("webview", StringComparison.OrdinalIgnoreCase) || exe.Contains("renderer", StringComparison.OrdinalIgnoreCase) || exe.Contains("cef", StringComparison.OrdinalIgnoreCase);
    static bool Inside(string path, string top) { var d = System.IO.Path.GetDirectoryName(top); return !string.IsNullOrEmpty(d) && path.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase); }
    static IEnumerable<int> Above(int pid, Dictionary<int, P> ps) { for (int i = 0; i < 30 && ps.TryGetValue(pid, out var p) && ps.ContainsKey(p.Parent) && p.Parent != pid; i++) yield return pid = p.Parent; }

    static readonly Dictionary<int, (DateTime at, string path)> _paths = [];
    public static string PathOf(int pid) { lock (_paths) { if (_paths.TryGetValue(pid, out var c) && DateTime.UtcNow - c.at < TimeSpan.FromSeconds(30)) return c.path; nint h = OpenProcess(0x1000, false, pid); string s = ""; if (h != 0) { var b = new StringBuilder(600); int n = 600; if (QueryFullProcessImageName(h, 0, b, ref n)) s = b.ToString(); CloseHandle(h); } _paths[pid] = (DateTime.UtcNow, s); return s; } }
    static Dictionary<int, P> Procs() { var d = new Dictionary<int, P>(); nint s = CreateToolhelp32Snapshot(2, 0); if (s == -1) return d; try { var e = new Entry { Size = Marshal.SizeOf<Entry>() }; for (bool ok = Process32First(s, ref e); ok; ok = Process32Next(s, ref e)) d[e.Pid] = new(e.Pid, e.Parent, e.Name); } finally { CloseHandle(s); } return d; }

    /// <summary>The game: a window from a game folder first, then one that fills its screen. The one in front wins a tie.</summary>
    public static Win.App? Game(Rules rules)
    {
        nint front = GetForegroundWindow(); Win.App? best = null; int top = 0; foreach (var w in Win.Apps()) { if (rules.Known(w.Exe) is not null) continue; GetWindowThreadProcessId(w.Hwnd, out int pid); int s = 0; if (Rules.GameFolder(PathOf(pid))) s += 4; if (Fills(w.Hwnd)) s += 3; if (s == 0) continue; if (w.Hwnd == front) s += 2; if (s > top) { top = s; best = w; } } return best;
    }
    static bool Fills(nint h) { var m = new Mi { Size = 40 }; return GetWindowRect(h, out var r) && GetMonitorInfo(MonitorFromWindow(h, 2), ref m) && r.L <= m.Mon.L && r.T <= m.Mon.T && r.R >= m.Mon.R && r.B >= m.Mon.B && (GetWindowLong(h, -16) & 0xC00000) != 0xC00000; }
    [StructLayout(LayoutKind.Sequential)] struct Mi { public int Size; public Win.Rect Mon, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Entry { public int Size, Usage, Pid; public nint Heap; public int Module, Threads, Parent, Pri, Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; }
    [DllImport("user32")] static extern nint GetForegroundWindow(); [DllImport("user32")] static extern bool GetWindowRect(nint h, out Win.Rect r); [DllImport("user32")] static extern nint MonitorFromWindow(nint h, int f); [DllImport("user32")] static extern bool GetMonitorInfo(nint m, ref Mi i); [DllImport("user32")] static extern int GetWindowLong(nint h, int i); [DllImport("user32")] static extern int GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("kernel32")] static extern nint OpenProcess(int a, bool i, int pid); [DllImport("kernel32")] static extern bool CloseHandle(nint h); [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(nint p, int f, StringBuilder b, ref int n);
    [DllImport("kernel32")] static extern nint CreateToolhelp32Snapshot(int f, int pid); [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool Process32First(nint s, ref Entry e); [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Process32Next(nint s, ref Entry e);
}

/// <summary>The short list of known programs. It is a plain text file, so it can be changed without changing the program.</summary>
public sealed class Rules
{
    readonly Dictionary<string, Sort> _known = new(StringComparer.OrdinalIgnoreCase); public static string File => System.IO.Path.Combine(Store.Dir, "known programs.txt");
    public Rules() { if (!System.IO.File.Exists(File)) System.IO.File.WriteAllText(File, Default); Sort s = Sort.Other; foreach (var x in System.IO.File.ReadAllLines(File)) { var t = x.Trim(); if (t == "" || t[0] == '#') continue; if (t[0] == '[') s = t.ToLowerInvariant() switch { "[voice chat]" => Sort.Chat, "[music and browser]" => Sort.Music, "[leave out]" => Sort.LeaveOut, _ => Sort.Other }; else _known[t] = s; } }
    public Sort? Known(string exe) => _known.TryGetValue(exe, out var s) ? s : null;
    public static bool GameFolder(string p) => p != "" && Folders.Any(f => p.Contains(f, StringComparison.OrdinalIgnoreCase));
    static readonly string[] Folders = [@"\steamapps\common\", @"\Epic Games\", @"\XboxGames\", @"\Riot Games\", @"\EA Games\", @"\Ubisoft Game Launcher\games\", @"\GOG Galaxy\Games\", @"\GOG Games\", @"\Battle.net Games\", @"\Call of Duty\", @"\Overwatch\", @"\Rockstar Games\"];
    public (Sort, string) For(string exe, string path, string? game) => exe.Equals(game, StringComparison.OrdinalIgnoreCase) ? (Sort.Game, "the chosen game") : Known(exe) is { } k ? (k, "on the known list") : GameFolder(path) ? (Sort.Other, "in a game folder, but not the chosen game") : (Sort.Other, "not on the list");
    const string Default = """
        # One .exe per line under a heading. Anything else goes to Other.
        [Voice chat]
        Discord.exe
        DiscordPTB.exe
        DiscordCanary.exe
        TeamSpeak.exe
        ts3client_win64.exe
        Mumble.exe
        Skype.exe
        Zoom.exe
        ms-teams.exe
        Guilded.exe
        Slack.exe
        Telegram.exe
        WhatsApp.exe
        Signal.exe
        XboxPcApp.exe
        XboxPcAppCE.exe
        GameBar.exe
        [Music and browser]
        Spotify.exe
        AppleMusic.exe
        iTunes.exe
        TIDAL.exe
        Deezer.exe
        Amazon Music.exe
        foobar2000.exe
        MusicBee.exe
        vlc.exe
        chrome.exe
        msedge.exe
        firefox.exe
        brave.exe
        opera.exe
        vivaldi.exe
        zen.exe
        arc.exe
        [Leave out]
        # Recorders and mixers, which play other programs' sound a second time
        obs64.exe
        obs32.exe
        Streamlabs OBS.exe
        audiodg.exe
        Snapback Capture Test.exe
        Snapback.exe
        SteelSeriesPrism.exe
        SteelSeriesSonar.exe
        SteelSeriesGG.exe
        SteelSeriesEngine.exe
        voicemeeter.exe
        voicemeeterpro.exe
        voicemeeter8x64.exe
        NVIDIA Broadcast.exe
        NVIDIA Overlay.exe
        WaveLink.exe
        wallpaper32.exe
        wallpaper64.exe
        # Launchers, which start games
        steam.exe
        EpicGamesLauncher.exe
        Battle.net.exe
        RiotClientServices.exe
        EADesktop.exe
        """;
}

/// <summary>Which tracks there are and where each program goes. Kept for each game.</summary>
public sealed class Plan
{
    public const int Most = 7 /* Snapback shows eight: the full mix and seven more */; public List<string> Tracks { get; set; } = ["Game", "Microphone", "Voice chat", "Music and browser", "Other"];
    /// <summary>What a track started as, so that sorting still finds it after it is renamed.</summary>
    public List<string> Kinds { get; set; } = ["Game", "Microphone", "Voice chat", "Music and browser", "Other"];
    public string? Kind(string k) { int i = Kinds.IndexOf(k); return i >= 0 ? Tracks[i] : Joined.TryGetValue(k, out var j) && Tracks.Contains(j) ? j : null; } /// <summary>Where a kind of sound went when its own track was combined into another.</summary>
    public Dictionary<string, string> Joined { get; set; } = [];
    public void Add(string n) { Tracks.Add(n); Kinds.Add(""); } public void Remove(int i) { Tracks.RemoveAt(i); Kinds.RemoveAt(i); }
    /// <summary>Only what the user changed: a program to a track, or to nothing to leave it out.</summary>
    public Dictionary<string, string> Moved { get; set; } = new(StringComparer.OrdinalIgnoreCase); public string? Device { get; set; } public string? DeviceTrack { get; set; }
    public string Of(SoundApp a) { if (Moved.TryGetValue(a.Exe, out var t) && (t == "" || Tracks.Contains(t))) return t; if (a.Sort == Sort.LeaveOut) return ""; string d = a.Sort switch { Sort.Game => "Game", Sort.Chat => "Voice chat", Sort.Music => "Music and browser", _ => "Other" }; return Kind(d) ?? Kind("Other") ?? ""; }
    /// <summary>Everything on one track goes to another, and the first one is gone.</summary>
    public void Combine(int from, int to, IEnumerable<SoundApp> apps) { string a = Tracks[from], b = Tracks[to]; foreach (var x in apps.Where(x => Of(x) == a).ToList()) Moved[x.Exe] = b; foreach (var k in Moved.Where(m => m.Value == a).Select(m => m.Key).ToList()) Moved[k] = b; if (DeviceTrack == a) DeviceTrack = b; if (Kinds[from] != "") Joined[Kinds[from]] = b; foreach (var k in Joined.Where(j => j.Value == a).Select(j => j.Key).ToList()) Joined[k] = b; Remove(from); }
    public void Rename(int i, string to) { var old = Tracks[i]; foreach (var k in Moved.Where(m => m.Value == old).Select(m => m.Key).ToList()) Moved[k] = to; if (DeviceTrack == old) DeviceTrack = to; foreach (var k in Joined.Where(j => j.Value == old).Select(j => j.Key).ToList()) Joined[k] = to; Tracks[i] = to; }
    static string Path => System.IO.Path.Combine(Store.Dir, "track plans.json");
    static Dictionary<string, Plan> All() { try { return new(JsonSerializer.Deserialize<Dictionary<string, Plan>>(System.IO.File.ReadAllText(Path)) ?? [], StringComparer.OrdinalIgnoreCase); } catch { return new(StringComparer.OrdinalIgnoreCase); } }
    public static Plan Load(string game) { if (!All().TryGetValue(game, out var p)) return new(); p.Moved = new(p.Moved, StringComparer.OrdinalIgnoreCase); return p; }
    public void Save(string game) { var a = All(); a[game] = this; Directory.CreateDirectory(Store.Dir); System.IO.File.WriteAllText(Path, JsonSerializer.Serialize(a, new JsonSerializerOptions { WriteIndented = true })); }
}
