using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
namespace Snapback.Capture;

public enum Sort { Game, Chat, Music, Other, LeaveOut }
/// <summary>A program that is making sound, or can. Its helpers are counted with it.</summary>
public sealed class SoundApp { public string Exe = "", Name = "", Path = ""; public HashSet<int> Roots = []; public float Level; public bool Active; public Sort Sort; public string Why = ""; /// <summary>Its sound would come twice, because it started another program that is listened to.</summary>
    public bool Doubled; }

/// <summary>Lists the programs Windows has a sound session for, and sorts them. It reads names and levels only; nothing is recorded here.</summary>
public static class Finder
{
    record P(int Pid, int Parent, string Exe);
    /// <summary>During automated checks, nothing but these programs is ever looked at, listened to or captured.</summary>
    public static HashSet<string>? Only = Cam.Testing ? [.. (Environment.GetEnvironmentVariable("SNAPBACK_ONLY") ?? "").Split(',')] : null; static readonly List<(string exe, IAudioMeterInformation m)> _meters = [];
    /// <summary>How loud each program is at this moment. Only the numbers Windows keeps are read. Call it from the thread that calls Look.</summary>
    public static Dictionary<string, float> Levels() { var d = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase); foreach (var (x, m) in _meters) if (m.GetPeakValue(out float v) >= 0) d[x] = Math.Max(d.GetValueOrDefault(x), v); return d; }
    /// <summary>The same for one program.</summary>
    public static float LevelOf(string exe) { float v = 0; foreach (var (x, m) in _meters) if (x.Equals(exe, StringComparison.OrdinalIgnoreCase) && m.GetPeakValue(out float p) >= 0) v = Math.Max(v, p); return v; }
    public static void Quiet() { foreach (var (_, m) in _meters) Marshal.ReleaseComObject(m); _meters.Clear(); }
    public static List<SoundApp> Look(Rules rules, string? game)
    {
        Quiet(); var ps = Procs(); var l = new Dictionary<string, SoundApp>(StringComparer.OrdinalIgnoreCase); int me = Environment.ProcessId; var e = (IMMDeviceEnumerator)SoundDevices.New(); if (e.EnumAudioEndpoints(0, 1, out var c) < 0) return []; c.GetCount(out uint n); var iid = typeof(IAudioSessionManager2).GUID;
        for (uint i = 0; i < n; i++)
        {
            if (c.Item(i, out var d) < 0 || d.Activate(ref iid, 23, 0, out var o) < 0) continue; if (((IAudioSessionManager2)o).GetSessionEnumerator(out var se) < 0) continue; se.GetCount(out int k);
            for (int j = 0; j < k; j++) { if (se.GetSession(j, out var s) < 0) continue; s.GetState(out int st); s.GetProcessId(out int pid); float v = 0; if (s is IAudioMeterInformation m) m.GetPeakValue(out v); bool sys = s.IsSystemSoundsSession() == 0; if (sys || st == 2 || pid == 0 || pid == me || !ps.TryGetValue(pid, out var p)) { Marshal.ReleaseComObject(s); continue; } var a = Add(l, p, ps); if (s is IAudioMeterInformation mi && (Only is null || Only.Contains(a.Exe))) _meters.Add((a.Exe, mi)); else Marshal.ReleaseComObject(s); a.Level = Math.Max(a.Level, v); a.Active |= st == 1; }
            Marshal.ReleaseComObject(se); Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(d);
        }
        // The game is listened to from the start, even before its first sound.
        if (game is not null) foreach (var p in ps.Values.Where(p => p.Exe.Equals(game, StringComparison.OrdinalIgnoreCase))) Add(l, p, ps);
        if (Only is not null) foreach (var k in l.Keys.Where(k => !Only.Contains(k)).ToList()) l.Remove(k);
        foreach (var a in l.Values) { (a.Sort, a.Why) = rules.For(a.Exe, a.Path, game); if (a.Name == System.IO.Path.GetFileNameWithoutExtension(a.Exe) && a.Exe.Equals(game, StringComparison.OrdinalIgnoreCase) && Win.Find(a.Exe) is { } w) a.Name = w.Name; }
        // Windows gives a program's sound together with everything it started, so a launcher would bring the game along and it would be heard twice.
        foreach (var a in l.Values) if (a.Sort != Sort.LeaveOut) foreach (var b in l.Values) if (a != b && b.Roots.Any(r => Above(r, ps).Any(a.Roots.Contains))) { a.Sort = Sort.LeaveOut; a.Doubled = true; a.Why = $"it started {b.Name}, whose sound would be doubled"; }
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
        nint front = GetForegroundWindow(); Win.App? best = null; int top = 0; foreach (var w in Win.Apps()) { if (rules.Known(w.Exe) is not null || rules.NoGame(w.Exe)) continue; GetWindowThreadProcessId(w.Hwnd, out int pid); int s = 0; if (Rules.GameFolder(PathOf(pid))) s += 4; if (Fills(w.Hwnd)) s += 3; if (s == 0) continue; if (w.Hwnd == front) s += 2; if (s > top) { top = s; best = w; } } return best;
    }
    /// <summary>Checks can't bring a window to the front, so they name the program that is meant to be there.</summary>
    public static string? Fake; public static bool Front(string exe) { if (Cam.Testing) return exe.Equals(Fake, StringComparison.OrdinalIgnoreCase); GetWindowThreadProcessId(GetForegroundWindow(), out int pid); return pid != 0 && System.IO.Path.GetFileName(PathOf(pid)).Equals(exe, StringComparison.OrdinalIgnoreCase); }
    /// <summary>More than a guess: it is in a game folder, it is a game Snapback knows by name, or Windows itself has it down as a game.</summary>
    public static bool Surely(string path, string name) => Rules.GameFolder(path) || Games.Match(name) is not null || Windows(path);
    static DateTime _listed; static HashSet<string> _list = []; static bool Windows(string path)
    {
        if (path == "") return false; if (DateTime.UtcNow - _listed > TimeSpan.FromMinutes(1)) { _listed = DateTime.UtcNow; var l = new HashSet<string>(StringComparer.OrdinalIgnoreCase); try { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"); foreach (var n in k?.GetSubKeyNames() ?? []) { using var c = k!.OpenSubKey(n); if (c?.GetValue("MatchedExeFullPath") is string p) l.Add(p); } } catch { } _list = l; } return _list.Contains(path);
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
    /// <summary>Programs the person said are not a game.</summary>
    public Func<string, bool> Denied = _ => false; public bool NoGame(string exe) => Denied(exe) || Never.Contains(exe);
    /// <summary>Programs that often fill the screen or sit in a game folder and make sound, but are never the game.</summary>
    static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase) { "Plex.exe", "Plex HTPC.exe", "PlexHTPC.exe", "Jellyfin.exe", "JellyfinMediaPlayer.exe", "Jellyfin Media Player.exe", "Kodi.exe", "Stremio.exe", "stremio-shell-ng.exe", "Netflix.exe", "Hulu.exe", "PrimeVideo.exe", "DisneyPlus.exe", "mpv.exe", "mpvnet.exe", "mpc-hc64.exe", "mpc-hc.exe", "mpc-be64.exe", "PotPlayerMini64.exe", "PotPlayer.exe", "wmplayer.exe", "Microsoft.Media.Player.exe", "Video.UI.exe", "QuickTimePlayer.exe", "POWERPNT.EXE", "Photos.exe", "Microsoft.Photos.exe", "Adobe Premiere Pro.exe", "AfterFX.exe", "Resolve.exe", "vegas200.exe", "vegas210.exe", "vegas220.exe", "CapCut.exe", "Audacity.exe", "Ableton Live 12 Suite.exe", "FL64.exe", "reaper.exe", "blender.exe", "Code.exe", "devenv.exe", "mstsc.exe", "vmconnect.exe", "vmware.exe", "VirtualBoxVM.exe", "parsecd.exe", "AnyDesk.exe", "TeamViewer.exe", "Moonlight.exe", "explorer.exe", "ApplicationFrameHost.exe", "SearchHost.exe", "ShellExperienceHost.exe", "LockApp.exe", "WindowsTerminal.exe", "msedgewebview2.exe", "steamwebhelper.exe", "GameOverlayUI.exe", "Medal.exe", "Overwolf.exe", "livelywpf.exe", "Lively.exe", "RainmeterSkin.exe", "ScreenSaver.scr" };
    static readonly HashSet<string> Web = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "opera_gx.exe", "vivaldi.exe", "zen.exe", "arc.exe", "librewolf.exe", "thorium.exe", "waterfox.exe" };
    /// <summary>Something people record on a track of its own: games, voice chat and music players. Browsers, launchers and the rest are not.</summary>
    public bool Usual(SoundApp a) => a.Sort is Sort.Game or Sort.Chat || a.Sort == Sort.Music && !Web.Contains(a.Exe) || a.Sort == Sort.Other && !NoGame(a.Exe) && GameFolder(a.Path);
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

