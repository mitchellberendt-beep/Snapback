using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Snapback;

public sealed class Settings
{
    string _clips = Trial.Folder("Clips", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)); /// <summary>Always with Windows' own slashes, however it was typed, so it can be compared with the folder on screen.</summary>
    public string LibraryRoot { get => _clips; set => _clips = value?.Replace('/', '\\') ?? ""; }
    public string RenderRoot { get; set; } = Trial.Folder("Exports", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Snapback"));
    public string ScreenshotFolder { get; set; } = Trial.Folder("Screenshots", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots"));
    public List<string> TrackLabels { get; set; } = ["Full Mix", "Track 2", "Track 3", "Track 4", "Track 5"];
    /// <summary>Game tag in a file name -> folder it belongs in. Learned from where you move clips.</summary>
    public Dictionary<string, string> GameFolders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When each game tag was last used, and the kind chosen for tags you made yourself.</summary>
    public Dictionary<string, long> TagUsed { get; set; } = new(StringComparer.OrdinalIgnoreCase); public Dictionary<string, string> TagKinds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Marks { get; set; } = ["Highlight", "Goofy", "Moment"]; public bool FunnyGone { get; set; }
    /// <summary>Order of the clip list: "new", "name" or "kind".</summary>
    public string SortBy { get; set; } = "new";
    /// <summary>Play a short preview inside a clip's picture, and open a small window beside a folder, when the mouse rests on it.</summary>
    public bool HoverPreview { get; set; } = true;
    /// <summary>Slowing a clip lowers its sound and speeding it up raises it, like a tape. Off keeps the pitch.</summary>
    public bool PitchFollows { get; set; } = true;
    /// <summary>What Vegas calls Disable resample: frames are repeated or skipped, never blended together.</summary>
    public bool NoResample { get; set; } = true;
    public string ProjectFolder { get; set; } = Trial.Folder("Projects", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Snapback Projects")); /// <summary>Where Add audio opens. Downloads, unless it was changed in Settings.</summary>
    public List<string> SoundsUsed { get; set; } = []; public string AudioFolder { get; set; } = Downloads; public bool AudioMoved { get; set; } static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    /// <summary>Which tracks show a waveform: "first", "all", "pick" or "off". The last one that was on comes back with L, L.</summary>
    public string WaveMode { get; set; } = "first"; public string WaveLast { get; set; } = "first"; public List<int> WavePick { get; set; } = [0];
    /// <summary>How new projects are named: "plain", "date" or "game".</summary>
    public string NameStyle { get; set; } = "plain";
    /// <summary>Effects by when they were last added, newest first.</summary>
    public List<string> FxUsed { get; set; } = [];
    /// <summary>Offer to make a folder the default the first time a clip is opened from it.</summary>
    public bool OfferFolders { get; set; } = true; public List<string> OfferedFolders { get; set; } = [];
    /// <summary>True the very first time someone opens Snapback.</summary>
    /// <summary>The tour is waiting. Only set for someone who has never opened Snapback before.</summary>
    public bool TourDue { get; set; } /// <summary>The question about the default video player was asked.</summary>
    public bool AskedPlayer { get; set; } public bool CheckUpdates { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore] public static bool FirstRun { get; private set; }
    public double Volume { get; set; } = 1;
    /// <summary>The microphone for voice recording. Empty means the one Windows uses. The name is kept to say which one is missing.</summary>
    public string MicId { get; set; } = ""; public string MicName { get; set; } = ""; public bool MicMutes { get; set; }
    /// <summary>The tabs that are switched off, out of "view", "edit" and "capture", with commas. One always stays on.</summary>
    public string HideTab { get; set; } = "";
    public bool Loop { get; set; }
    public bool ExplorerVisible { get; set; } = true;
    /// <summary>How much of the window the list on the left takes.</summary>
    public double SideShare { get; set; } = 1 / 3.0;
    /// <summary>Shares of the Edit tab: the panel's part of the width beside the list, and the timeline's part of the height.</summary>
    public double PropShare { get; set; } = 0.25; public double TimeShare { get; set; } = 0.34; public double StripHeight { get; set; } = 66; public double PopWidth { get; set; } = 620; public double PopHeight { get; set; } = 660;
    public bool CopyAfterExport { get; set; } = true;
    public bool Animations { get; set; } = true; /// <summary>Animations are wanted here, and Windows hasn't been told to leave them out.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Moves => Animations && System.Windows.SystemParameters.ClientAreaAnimation;
    /// <summary>The colour theme. Empty is the standard look, "custom" uses the two colours below.</summary>
    public string Theme { get; set; } = ""; public string ThemeBg { get; set; } = "#0A0E17"; public string ThemeAccent { get; set; } = "#4FB3D9";
    public bool RecentGames { get; set; }
    /// <summary>Show where TikTok's own buttons and captions will cover the picture.</summary>
    public bool SafeZone { get; set; } = true;
    /// <summary>How the TikTok preview in View frames a clip.</summary>
    public double ViewFill { get; set; } = 1; public double ViewPan { get; set; } = 0.5; public double ViewVY { get; set; } = 0.5; public double ViewBlurAmount { get; set; } = 0.5; public bool ViewBlur { get; set; } = true;
    /// <summary>Render settings saved as the default, by format.</summary>
    public Dictionary<string, RenderSet> RenderSets { get; set; } = [];
    /// <summary>What Custom render was last used for.</summary>
    public string CustomFormat { get; set; } = "video";
    public double DiscordMB { get; set; } = 10; /// <summary>How real Discord renders compare with the quick measurement.</summary>
    public double DiscordPace { get; set; } = 1.3;
    /// <summary>The list on the left stays open in a window of the normal size until somebody hides it. Only for new users; everyone else keeps what they are used to.</summary>
    public bool ListStays { get; set; }
    public double[]? Bounds { get; set; }
    public bool Maximized { get; set; }

    static readonly string File_ = Paths.In("settings.json");
    public static Settings Current { get; private set; } = Load();
    // An update only ever adds or converts settings. It never puts one back to its default: what somebody chose stays.
    static Settings Load() { var have = Json.Read<Settings>(File_); FirstRun = have is null; var s = have ?? new() { TourDue = true, ListStays = true }; if (!s.FunnyGone) { s.Marks.RemoveAll(m => m == "Funny"); s.FunnyGone = true; } if (!s.AudioMoved) { if (s.AudioFolder == Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)) s.AudioFolder = Downloads; s.AudioMoved = true; } s.TagUsed = new(s.TagUsed, StringComparer.OrdinalIgnoreCase); s.TagKinds = new(s.TagKinds, StringComparer.OrdinalIgnoreCase); s.GameFolders = new(s.GameFolders, StringComparer.OrdinalIgnoreCase); return s; }
    public void Save() => Json.Write(File_, this);
}

public static class Json
{
    static readonly JsonSerializerOptions O = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string Str<T>(T v) => JsonSerializer.Serialize(v, O);
    public static T? Parse<T>(string s) => JsonSerializer.Deserialize<T>(s, O);
    public static T? Read<T>(string f) where T : class
    {
        foreach (var p in new[] { f, f + ".bak" })
            for (int i = 0; File.Exists(p); i++)
                try { if (Parse<T>(File.ReadAllText(p)) is { } v) return v; throw new JsonException("it is empty"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 10) { Thread.Sleep(50); } // something else has it open for a moment
                catch (Exception e) { Log.Write($"reading {p}: {e.Message}"); Aside(p); break; }
        return null;
    }
    /// <summary>Files that couldn't be read, each with the copy that was kept of it.</summary>
    public static readonly List<string> Kept = [];
    /// <summary>Keep a copy of a file that can't be read, before anything new is written in its place.</summary>
    public static void Aside(string f)
    {
        try
        {
            var have = new DirectoryInfo(Path.GetDirectoryName(f)!).GetFiles(Path.GetFileName(f) + ".*.damaged"); var b = File.ReadAllBytes(f); if (have.Any(x => x.Length == b.Length && File.ReadAllBytes(x.FullName).AsSpan().SequenceEqual(b))) return;
            var to = $"{f}.{DateTime.Now:yyyy-MM-dd HH.mm.ss}.damaged"; File.WriteAllBytes(to, b); lock (Kept) Kept.Add(to); Log.Write("kept a copy: " + to);
        }
        catch (Exception e) { Log.Write($"keeping a copy of {f}: {e.Message}"); }
    }
    /// <summary>Write to a temporary file first, so a crash can never leave a half-written one.</summary>
    public static void Write<T>(string f, T v)
    {
        try { File.WriteAllText(f + ".tmp", Str(v)); if (File.Exists(f)) File.Replace(f + ".tmp", f, f + ".bak"); else File.Move(f + ".tmp", f); }
        catch (Exception e) { Log.Write($"saving {f}: {e.Message}"); }
    }
}

public sealed class ClipRecord
{
    public string Id { get; set; } = "";
    public long Created { get; set; }
    public string Path { get; set; } = "";
    /// <summary>Every name this clip has had, oldest first.</summary>
    public List<string> Names { get; set; } = [];
    public string? Game { get; set; }
    /// <summary>The game you tagged it with. Wins over the one OBS recorded.</summary>
    /// <summary>The game you picked. Null leaves it to the folder, and empty means you took the tag off.</summary>
    public string? Tag { get; set; }
    /// <summary>What sort of clip it is, such as Highlight or Goofy. Any number of them.</summary>
    public List<string> Marks { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public string? Played => Tag is "" ? null : Tag ?? Game;
    public bool Favorite { get; set; }
    public Dictionary<int, string>? Labels { get; set; }
    /// <summary>When Snapback captured it, and the title of the game that was open then. Zero for clips from anywhere else.</summary>
    public long Captured { get; set; } public string? Title { get; set; }
    /// <summary>How long it is, in seconds, once that was looked up.</summary>
    public double Seconds { get; set; } /// <summary>The size of the file when its length was looked up. A trimmed file has another size, so it is looked up again.</summary>
    public long SecondsOf { get; set; }
}

/// <summary>
/// Remembers clips by their Windows file ID rather than by name, so a clip keeps its game,
/// favorite star and labels after being renamed or moved, whether here or in File Explorer.
/// </summary>
public sealed class Library
{
    public static readonly Library I = new();
    readonly Dictionary<string, ClipRecord> _byId = new();
    readonly Dictionary<string, ClipRecord> _byPath = new(StringComparer.OrdinalIgnoreCase);
    readonly object _l = new();
    readonly string _file = Paths.In("library.json");
    Timer? _save; FileSystemWatcher? _watch;
    public event Action? Changed;

    Library() { foreach (var r in Json.Read<List<ClipRecord>>(_file) ?? []) { _byId[r.Id] = r; _byPath[r.Path] = r; } }

    [StructLayout(LayoutKind.Sequential)] struct INFO { public uint Attr; public long C, A, W; public uint Vol, SH, SL, Links, IH, IL; }
    [DllImport("kernel32", SetLastError = true)] static extern bool GetFileInformationByHandle(SafeFileHandle h, out INFO i);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint acc, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);

    static (string id, long created)? Identify(string path)
    {
        using var h = CreateFileW(path, 0x80, 7, 0, 3, 0x02000000, 0); // read attributes only, sharing everything
        if (h.IsInvalid || !GetFileInformationByHandle(h, out var i)) return null;
        return ($"{i.Vol:X8}-{i.IH:X8}{i.IL:X8}", File.GetCreationTimeUtc(path).Ticks);
    }

    public ClipRecord Get(string path)
    {
        var id = Identify(path); var name = Path.GetFileName(path);
        lock (_l)
        {
            ClipRecord? r = null;
            if (id is { } k)
            {
                if (_byId.TryGetValue(k.id, out r) && r.Created != k.created) { _byId.Remove(k.id); if (_byPath.GetValueOrDefault(r.Path) == r) _byPath.Remove(r.Path); r = null; } // ID was reused by a new file
                if (r is null) { r = new ClipRecord { Id = k.id, Created = k.created, Path = path }; _byId[k.id] = r; QueueSave(); }
            }
            else r = _byPath.GetValueOrDefault(path) ?? new ClipRecord { Path = path };
            if (!r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) { _byPath.Remove(r.Path); r.Path = path; QueueSave(); }
            _byPath[path] = r;
            if (r.Names.Count == 0 || r.Names[^1] != name) { r.Names.Add(name); QueueSave(); }
            if (r.Game is null && r.Names.Select(TagOf).FirstOrDefault(t => t is not null) is { } g) { r.Game = g; QueueSave(); }
            return r;
        }
    }
    /// <summary>What is already known about a clip, without touching the drive.</summary>
    public ClipRecord? Peek(string path) { lock (_l) return _byPath.GetValueOrDefault(path); }
    public void Touch() { QueueSave(); Changed?.Invoke(); }
    /// <summary>Remember how long a clip is, without making every list look again.</summary>
    public void Lasts(ClipRecord r, double s, long size) { r.Seconds = s; r.SecondsOf = size; QueueSave(); }
    void QueueSave() { (_save ??= new Timer(_ => Flush())).Change(800, Timeout.Infinite); }
    public void Flush() { List<ClipRecord> l; lock (_l) l = _byId.Values.ToList(); lock (_file) Json.Write(_file, l); }
    public List<ClipRecord> All() { lock (_l) return _byId.Values.ToList(); }
    // ---- what Snapback captured itself
    static readonly Regex Made = new(@"^(.+) (\d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d)(?: \(\d+\)|_\d+)?\.\w+$", RegexOptions.Compiled);
    /// <summary>Clips from before this was written down are known by the name Snapback gave them.</summary>
    static DateTime? CaughtAt(ClipRecord r)
    {
        if (r.Captured > 0) return new DateTime(r.Captured); if (r.Labels is null || r.Names.Count == 0 || Made.Match(r.Names[0]) is not { Success: true } m || !DateTime.TryParseExact(m.Groups[2].Value, "yyyy-MM-dd HH.mm.ss", null, System.Globalization.DateTimeStyles.None, out var t)) return null;
        r.Captured = t.Ticks; if (m.Groups[1].Value is not ("Replay" or "Recording")) r.Title ??= m.Groups[1].Value; return t;
    }
    public const int RecentDays = 30, RecentLeast = 20;
    /// <summary>Everything captured in the last month, newest first, wherever it is now. After a longer break, the newest few stay.</summary>
    public List<(ClipRecord r, DateTime at)> Captures()
    {
        var all = All().Select(r => (r, at: CaughtAt(r))).Where(x => x.at is not null).Select(x => (x.r, at: x.at!.Value)).OrderByDescending(x => x.at); var l = new List<(ClipRecord, DateTime)>(); var old = DateTime.Today.AddDays(-RecentDays);
        foreach (var x in all) { if (x.at < old && l.Count >= RecentLeast) break; if (File.Exists(x.r.Path) || Follow(x.r)) l.Add(x); } return l;
    }
    [DllImport("kernel32", SetLastError = true)] static extern SafeFileHandle OpenFileById(SafeFileHandle volume, ref FILEID id, uint access, uint share, IntPtr sec, uint flags); [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder s, uint n, uint flags);
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct FILEID { [FieldOffset(0)] public uint size; [FieldOffset(4)] public int type; [FieldOffset(8)] public long id; }
    readonly HashSet<string> _lost = [];
    /// <summary>A clip that was moved in File Explorer is found again through the number Windows gave it, as long as it stayed on the same drive.</summary>
    bool Follow(ClipRecord r)
    {
        var p = r.Id.Split('-'); if (p.Length != 2 || !long.TryParse(p[1], System.Globalization.NumberStyles.HexNumber, null, out long id) || Path.GetPathRoot(r.Path) is not { Length: > 0 } root) return false; lock (_lost) if (_lost.Contains(r.Id)) return false;
        string? at = null; try
        {
            using var v = CreateFileW(root, 0x80, 7, 0, 3, 0x02000000, 0); if (v.IsInvalid) return false; var f = new FILEID { size = 24, id = id }; using var h = OpenFileById(v, ref f, 0x80, 7, 0, 0x02000000);
            if (!h.IsInvalid) { var s = new StringBuilder(1024); if (GetFinalPathNameByHandleW(h, s, 1024, 0) is > 0 and < 1024) at = s.ToString().Replace(@"\\?\", ""); }
        }
        catch (Exception e) { Log.Write("follow: " + e.Message); }
        if (at is null || at.Contains("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) || !Paths.IsVideo(at) || Identify(at) is not { } k || k.id != r.Id || k.created != r.Created) { lock (_lost) _lost.Add(r.Id); return false; } Get(at); return true;
    }
    public List<ClipRecord> Favorites() { lock (_l) return _byId.Values.Where(r => r.Favorite && File.Exists(r.Path)).OrderByDescending(r => r.Created).ToList(); }

    static readonly Regex Tag = new(@"^(.+?)__", RegexOptions.Compiled);
    /// <summary>"Rematch__Replay 2026-12-29 13-59-04_45s.mp4" -> "Rematch"</summary>
    public static string? TagOf(string name) { var m = Tag.Match(name); return m.Success && !m.Groups[1].Value.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? m.Groups[1].Value : null; }

    static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    static string Initials(string s) => new string(Regex.Matches(s, @"[A-Z]|(?<=[\s_-])[a-z]|\d+").SelectMany(m => m.Value).ToArray()).ToLowerInvariant();
    public static List<string> GameDirs()
    {
        try { return Directory.GetDirectories(Settings.Current.LibraryRoot).Where(d => (File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) == 0).OrderBy(d => d).ToList(); } catch { return []; }
    }
    /// <summary>The folder a clip most likely belongs in. Exists is false when it would be a new folder.</summary>
    public static (string dir, bool exists)? FolderFor(ClipRecord r, List<string>? dirs = null)
    {
        if (r.Played is not { } g) return null;
        var s = Settings.Current;
        if (s.GameFolders.TryGetValue(g, out var known) && Directory.Exists(known)) return (known, true);
        dirs ??= GameDirs(); var n = Norm(g); if (n.Length == 0) return null;
        string? Pick(Func<string, bool> f) => dirs.FirstOrDefault(d => f(Path.GetFileName(d)));
        var hit = Pick(d => Norm(d) == n) ?? Pick(d => Norm(d).Length >= 4 && (n.StartsWith(Norm(d)) || Norm(d).StartsWith(n)))
               ?? Pick(d => Initials(g) is { Length: >= 3 } i && (i == Norm(d) || i.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') == Norm(d)))
               ?? Pick(d => Norm(d).Length >= 5 && n.Contains(Norm(d)));
        return hit is not null ? (hit, true) : (Path.Combine(s.LibraryRoot, Paths.SafeName(g)), false);
    }
    static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };
    public static IEnumerable<FileInfo> Videos(string dir) => new DirectoryInfo(dir).EnumerateFiles("*", Deep).Where(f => Paths.IsVideo(f.Name));
    /// <summary>When the newest clip in a folder was recorded. Folders outside the library only say when they last changed, so a whole drive is never searched.</summary>
    public static DateTime Newest(DirectoryInfo d) { try { return Under(d.FullName) ? Videos(d.FullName).Select(f => f.LastWriteTime).DefaultIfEmpty(DateTime.MinValue).Max() : d.LastWriteTime; } catch { return DateTime.MinValue; } }
    public static bool Under(string path, string? root = null) { root = (root ?? Settings.Current.LibraryRoot).TrimEnd('\\') + "\\"; return (path.TrimEnd('\\') + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase); }
    /// <summary>A file in the exports folder. When the clips folder is inside it, or is the same folder, its clips stay clips.</summary>
    public static bool IsRender(string p) { var s = Settings.Current; return (Paths.IsVideo(p) || Paths.IsAudio(p)) && !p.EndsWith(".tmp.wav", StringComparison.OrdinalIgnoreCase) && s.RenderRoot.Length > 0 && Under(p, s.RenderRoot) && !(Under(p) && s.LibraryRoot.TrimEnd('\\').Length >= s.RenderRoot.TrimEnd('\\').Length); }
    /// <summary>Everything rendered so far, newest first, or by name.</summary>
    public static List<FileInfo> Renders() { var d = new DirectoryInfo(Settings.Current.RenderRoot); if (!d.Exists) return []; var l = d.EnumerateFiles("*", Deep).Where(f => IsRender(f.FullName)); return (Settings.Current.SortBy == "name" ? l.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase) : l.OrderByDescending(f => f.LastWriteTime)).ToList(); }
    public static bool IsIn(string path, string dir) => string.Equals(Path.GetDirectoryName(path)?.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public string Rename(string path, string newName)
    {
        Get(path);
        var ext = Path.GetExtension(path); newName = Paths.SafeName(newName);
        if (newName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) newName = newName[..^ext.Length];
        if (newName.Length == 0) throw new IOException("Please type a name.");
        var to = Path.Combine(Path.GetDirectoryName(path)!, newName + ext);
        if (to == path) return path;
        if (File.Exists(to) && !to.Equals(path, StringComparison.OrdinalIgnoreCase)) throw new IOException("There is already a clip with that name in this folder.");
        File.Move(path, to); return After(path, to);
    }
    public string Move(string path, string dir, bool learn = true)
    {
        var r = Get(path); if (IsIn(path, dir)) return path;
        Directory.CreateDirectory(dir);
        var to = Paths.Unique(Path.Combine(dir, Path.GetFileName(path)));
        File.Move(path, to);
        if (learn && r.Tag is null && r.Game is { } g && IsIn(dir, Settings.Current.LibraryRoot)) { Settings.Current.GameFolders[g] = dir; Settings.Current.Save(); }
        return After(path, to);
    }
    /// <summary>Put a finished file in the place of a clip. The clip itself is set aside under another name first, and comes back if anything goes wrong. What was known about it goes to the new file. Returns where the old one is.</summary>
    public string Replace(string path, string with)
    {
        var r = Get(path); using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } // throws when something else has it open
        var fi = new FileInfo(path); var (made, wrote) = (fi.CreationTimeUtc, fi.LastWriteTimeUtc); var old = Paths.Unique(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + " (before trim)" + Path.GetExtension(path)));
        File.Move(path, old); try { File.Move(with, path); } catch { File.Move(old, path); throw; }
        try { File.SetCreationTimeUtc(path, made); File.SetLastWriteTimeUtc(path, wrote); } catch (Exception e) { Log.Write("trim times: " + e.Message); }
        MediaInfo.Forget(path); lock (_l)
        {
            _byPath.Remove(old); _byId.Remove(r.Id); if (Identify(path) is { } k) { r.Id = k.id; r.Created = k.created; _byId[k.id] = r; } r.Path = path; r.Seconds = 0; _byPath[path] = r; var oldName = Path.GetFileName(old); r.Names.RemoveAll(n => n == oldName);
        }
        QueueSave(); return old;
    }
    string After(string from, string to)
    {
        MediaInfo.Moved(from, to);
        lock (_l) if (_byPath.Remove(from, out var r))
            {   // Moving to another drive makes a new file ID, so carry the history over explicitly.
                if (Identify(to) is { } k && k.id != r.Id) { _byId.Remove(r.Id); r.Id = k.id; r.Created = k.created; _byId[k.id] = r; }
                r.Path = to; _byPath[to] = r;
            }
        Get(to); QueueSave(); Moved?.Invoke(from, to); Changed?.Invoke(); return to;
    }
    public event Action<string, string>? Moved;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct OP { public IntPtr hwnd; public uint func; public string from; public string? to; public ushort flags; public bool aborted; public IntPtr map; public string? title; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref OP o);
    /// <summary>Send to the Recycle Bin. Windows itself warns if a file is too big to recycle.</summary>
    public bool Recycle(string path, IntPtr hwnd)
    { if (Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1" && Under(path, Path.GetTempPath())) { File.Delete(path); Changed?.Invoke(); return true; }
        var o = new OP { hwnd = hwnd, func = 3, from = path + "\0", flags = 0x40 | 0x10 | 0x4000 };
        SHFileOperationW(ref o); bool gone = !File.Exists(path); if (gone) Changed?.Invoke(); return gone;
    }

    /// <summary>Look over the whole library in the background and keep watching, so games are known before you rename anything.</summary>
    public void StartWatching()
    {
        var root = Settings.Current.LibraryRoot;
        Task.Run(() =>
        {
            try { foreach (var f in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })) if (Paths.IsVideo(f)) Get(f); }
            catch (Exception e) { Log.Write("scan: " + e.Message); }
            Changed?.Invoke();
        });
        try
        {
            _watch?.Dispose(); _watch = new FileSystemWatcher(root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            void Hit(string p) { if (Paths.IsVideo(p) && File.Exists(p)) try { Get(p); } catch { } Changed?.Invoke(); }
            _watch.Created += (_, e) => Hit(e.FullPath); _watch.Renamed += (_, e) => Hit(e.FullPath); _watch.Deleted += (_, _) => Changed?.Invoke();
            _watch.EnableRaisingEvents = true;
        }
        catch (Exception e) { Log.Write("watch: " + e.Message); }
    }
}
