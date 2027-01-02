using System.Diagnostics;
using System.IO;
using System.Text.Json;
namespace Snapback.Capture;

/// <summary>What is remembered about one program, microphone or device: where its sound goes and how loud it is recorded.</summary>
public sealed class Voice { public string Key { get; set; } = ""; public string Name { get; set; } = ""; public string Track { get; set; } = ""; public double Gain { get; set; } public bool Mute { get; set; } public bool Sure { get; set; } }

/// <summary>Everything the Capture tab remembers.</summary>
public sealed class Setup
{
    public bool Replay { get; set; } /// <summary>The question about replay was answered.</summary>
    public bool Asked { get; set; } /// <summary>Turn replay on each time Snapback starts. Null until that was asked.</summary>
    public bool? AtStart { get; set; } public bool Used { get; set; } public bool Taught { get; set; }
    public int[] Secs { get; set; } = [30, 60, 180]; /// <summary>Shortcuts for the three lengths and for recording.</summary>
    public string[] Keys { get; set; } = ["", "", "", ""]; /// <summary>2 since sound has to be added before it is recorded.</summary>
    public int Made { get; set; }
    public Quality Quality { get; set; } = new(); public bool Tell { get; set; } = true; public bool Tray { get; set; } = true; public bool TrayTold { get; set; }
    /// <summary>The colors of the signs for replay and recording. Empty is red.</summary>
    public string ReplayColor { get; set; } = ""; public string RecordColor { get; set; } = "";
    /// <summary>The list of detected sounds that aren't recorded is folded away.</summary>
    public bool Folded { get; set; } /// <summary>The programs in it that are rarely recorded are shown too.</summary>
    public bool Others { get; set; } /// <summary>Programs that were called "not a game", so nothing is said about them again.</summary>
    public List<string> NotGames { get; set; } = []; /// <summary>Webcams and capture cards that are turned off, in every scene. Snapback doesn't touch them, so other programs can.</summary>
    public List<string> DevicesOff { get; set; } = []; public bool IsOff(Layer l) => l.Kind == "camera" && DevicesOff.Contains(l.Device);
    public List<Scene> Scenes { get; set; } = [Scene.Fresh("My scene")]; public int At { get; set; } public List<Voice> Voices { get; set; } = []; public Parts? Unfinished { get; set; }
    static string File_ => Path.Combine(Store.Dir, "capture.json"); static readonly Lock L = new();
    public static Setup Load() { Setup? s = null; try { if (File.Exists(File_)) s = JsonSerializer.Deserialize<Setup>(File.ReadAllText(File_)); } catch (Exception e) { Store.Log("capture settings: " + e.Message); try { File.Copy(File_, $"{File_}.{DateTime.Now:yyyy-MM-dd HH.mm.ss}.damaged", true); } catch { } } s ??= new() { Made = 2 }; if (s.Made < 2) s.Older(); if (s.Scenes.Count == 0) s.Scenes.Add(Scene.Fresh("My scene")); s.At = Math.Clamp(s.At, 0, s.Scenes.Count - 1); if (s.Secs.Length != 3) s.Secs = [30, 60, 180]; if (s.Keys.Length != 4) s.Keys = new Setup().Keys; return s; }
    /// <summary>A setup from before sound had to be added keeps recording what it did: everything confirmed, the microphone and the devices.</summary>
    void Older() { Made = 2; if (!Voices.Exists(v => v.Key == "mic:")) Voices.Add(new() { Key = "mic:", Name = "Microphone", Track = "mic", Sure = true }); foreach (var v in Voices) { if (v.Key.Contains(':')) v.Sure = true; if (v.Key == "mic:" && v.Track == "") v.Track = "mic"; } foreach (var s in Scenes) { foreach (var v in Voices.Where(v => v.Sure && v.Track != "")) s.In.Add(v.Key); foreach (var l in s.Pics.Where(p => p.Kind == "camera" && p.Sound != "")) { var k = "dev:" + l.Device; if (!s.In.Contains(k)) s.In.Add(k); if (!Voices.Exists(v => v.Key == k)) Voices.Add(new() { Key = k, Name = l.Name, Track = "game", Sure = true }); } } }
    /// <summary>Scenes, sound and shortcuts go back to how they were before the first use.</summary>
    public void Empty() { Scenes = [Scene.Fresh("My scene")]; At = 0; Voices = []; NotGames = []; DevicesOff = []; Folded = Others = false; Keys = ["", "", "", ""]; Secs = [30, 60, 180]; Replay = Taught = false; Save(); }
    public void Save() { lock (L) try { Directory.CreateDirectory(Store.Dir); var t = File_ + ".new"; File.WriteAllText(t, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); File.Move(t, File_, true); } catch (Exception e) { Store.Log("capture settings: " + e.Message); } }
}

/// <summary>One line in the mixer.</summary>
public sealed class Row
{
    public string Key = "", Name = "", Exe = "", Path = "", Why = "", Hint = ""; /// <summary>"app", "mic", "device" or "pc".</summary>
    public string Kind = "app"; public Voice? Mine; public double Gain; public bool Mute; /// <summary>A track's id, "mix" for the Full Mix only, or "out".</summary>
    public string Track = "mix"; public bool Locked, Playing; /// <summary>A kind of program whose sound people usually record.</summary>
    public bool Usual = true; /// <summary>Its sound was added to this scene.</summary>
    public bool On; /// <summary>Why it is silent for now, although it was added: its layer is hidden or covered.</summary>
    public string Hush = ""; public bool Heard => On && Track != "out" && Hush == ""; public volatile float Level; public long Clip; public string Problem = ""; public Layer? Of; internal HashSet<int> Roots = []; public float Factor => Mute ? 0 : (float)Math.Pow(10, Gain / 20);
}

/// <summary>
/// Runs replay and recording for the whole program, whichever tab is open. It knows nothing about windows or buttons: it says when something changed.
/// </summary>
public sealed class Deck : IDisposable
{
    public const double MinGain = -30, MaxGain = 20; public static Deck I = null!;
    public readonly Setup S = Setup.Load(); public Scene Scene => S.Scenes[S.At]; readonly Func<(string id, string name)> _mic; readonly Func<string, string> _folder; readonly Rules _rules; readonly SemaphoreSlim _gate = new(1); volatile bool _end;
    Engine? _e; string _key = ""; Board? _look; bool _rec, _stopping; double _recAt; readonly AutoResetEvent _nudge = new(false); volatile List<SoundApp> _apps = []; volatile List<Row> _rows = []; public IReadOnlyList<Row> Rows => _rows; Source? _ear; string _earKey = "";
    /// <summary>Something worth redrawing changed. It comes from any thread.</summary>
    public event Action? Changed; public event Action<string, bool>? Said; /// <summary>A clip is ready: the file, its track names, the program it is from, and whether it was a recording.</summary>
    public event Action<string, List<string>, string, bool>? Saved; public Action<byte[], int, int>? Seen;
    public string Problem { get; private set; } = ""; public string Game { get; private set; } = ""; public bool Recording => _rec; public bool Starting { get; private set; } public bool Saving { get; private set; }
    /// <summary>Replay is switched on. It rests while a recording runs.</summary>
    public bool Replay => S.Replay && !_rec; public bool Running => _e is { Ready: true, Running: true }; public double Held => Replay ? Math.Min(_e?.HeldSecs ?? 0, Longest) : 0; public double RecSecs => _rec ? _e?.RecSecs ?? 0 : 0; public int Longest => S.Secs.Max(); public float MixLevel => _e?.Peaks[0] ?? 0; public long MixClip => _e?.MixClip ?? 0; public string Size => _e?.Size ?? "";
    bool _watched; /// <summary>Somebody is looking at the Capture tab, so show the picture and the levels.</summary>
    public bool Watched { get => _watched; set { if (_watched == value) return; _watched = value; _nudge.Set(); _ = Turn(); } }

    public Deck(Func<(string, string)> mic, Func<string, string> folder) { _mic = mic; _folder = folder; _rules = new() { Denied = x => S.NotGames.Contains(x, StringComparer.OrdinalIgnoreCase) }; I = this; if (S.AtStart is { } on) { S.Replay = on && Scene.Any; Waiting = on && !Scene.Any; } var t = new Thread(Ears) { IsBackground = true, Name = "Mixer" }; t.SetApartmentState(ApartmentState.MTA); t.Start(); _ = Task.Run(Begin); }
    async Task Begin() { if (S.Unfinished is { } p) { try { if (await Engine.Recover(p).ConfigureAwait(false) is { } f) { Saved?.Invoke(f, p.Tracks, "", true); Said?.Invoke("A recording that was cut off last time was saved: " + Path.GetFileName(f), false); } } catch (Exception e) { Store.Log("recover: " + e.Message); Said?.Invoke("A recording that was cut off last time couldn't be repaired. What is left of it is still in " + p.Folder, true); } S.Unfinished = null; S.Save(); } await Turn().ConfigureAwait(false); while (!_end) { await Task.Delay(1000).ConfigureAwait(false); await Check().ConfigureAwait(false); } }
    void Tell() => Changed?.Invoke();

    // ---------------------------------------------------------------- turning things on and off
    int _bad; DateTime _again;
    /// <summary>See that what should run does run.</summary>
    async Task Check()
    {
        if (_e is { Running: false } e && !_stopping)
        {
            if (_rec) { var p = e.Unfinished; string why = e.Problem; _rec = false; Drop(); if (p is not null) { Saving = true; Tell(); try { if (await Engine.Recover(p).ConfigureAwait(false) is { } f) Saved?.Invoke(f, p.Tracks, Game, true); S.Unfinished = null; S.Save(); } catch (Exception x) { Store.Log("recover: " + x.Message); } Saving = false; } Said?.Invoke("The recording stopped: " + why + " Everything up to then was saved.", true); }
            else { Problem = e.Problem; Store.Log("capture stopped: " + e.Problem); Drop(); } _again = DateTime.UtcNow.AddSeconds(Math.Min(30, 2 << Math.Min(4, _bad++))); Tell();
        }
        else if (_e is { Running: true }) { if (_e.HeldSecs > 20) _bad = 0; }
        if (S.Replay && Scene.Any && _e is null && DateTime.UtcNow > _again) await Turn().ConfigureAwait(false);
    }
    void Drop() { var e = _e; _e = null; _key = ""; e?.Dispose(); }
    string KeyNow() { var d = Scene.Display; var q = S.Quality; return string.Join("|", d is null ? "none" : d.Mode == "window" ? "w:" + d.Exe : "m:" + d.Monitor, q.Height, q.Fps, q.Codec, q.Level, q.MaxMbps, q.Preset, string.Join("/", Scene.Sounds.Select(t => t.Id + t.Name))); }
    /// <summary>The monitor or window the scene shows. An error says what is missing.</summary>
    (Display? d, Win.App? w) Find(Scene s)
    {
        if (s.Display is not { } l) return (null, null); if (l.Mode == "window") { var w = l.Exe == "" ? Finder.Game(_rules) : Win.Find(l.Exe); return w is null ? throw new IOException(l.Exe == "" ? "Waiting for a game to open." : $"Waiting for {l.Name0()} to open.") : (null, w); }
        var all = Board.All(); return (all.Find(x => x.Id == l.Monitor) ?? all.FirstOrDefault() ?? throw new IOException("No monitor was found."), null);
    }
    /// <summary>Bring what runs in line with what was asked for.</summary>
    async Task Turn()
    {
        await _gate.WaitAsync().ConfigureAwait(false); try
        {
            if (_end) return; Hold(); bool want = (S.Replay && !Ending || _rec) && Scene.Any; if (!want) { Drop(); Problem = S.Replay && !Scene.Any ? Nothing : ""; } else if (_e is null || !_rec && _key != KeyNow())
            {
                Drop(); Starting = true; Tell(); try
                {
                    string key = KeyNow(); var ids = Scene.Sounds.Select(t => t.Id).ToList(); var c = Coder.Find(S.Quality.Codec) ?? throw new IOException("This PC has no way of making video that Snapback can use."); if (S.Quality.Codec == "h264" && S.Quality.Height == 0 && Find(Scene).d is { W: > 4096 }) c = Coder.Find("hevc") ?? c; var (d, w) = Find(Scene); long ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
                    var e = new Engine(new Job { Tracks = [.. Scene.Sounds.Select(t => t.Name)], Quality = S.Quality, Coder = c, Screen = d, Window = w, Layers = [.. Scene.Pics], HoldSecs = _rec ? 3 : Longest, LimitBytes = Math.Min(3_000_000_000, ram / 6) }); e.Board.Seen = (b, x, y) => Seen?.Invoke(b, x, y); e.Board.Watched = _watched; _e = e; _key = key; _t = ids;
                    for (int i = 0; i < 200 && e.Running && !e.Ready; i++) { await Task.Delay(40).ConfigureAwait(false); _nudge.Set(); } if (!e.Ready) { string why = e.Problem; lock (e.Log) Store.Log("capture: " + why + " | " + string.Join(" | ", e.Log.TakeLast(6))); Drop(); throw new IOException(why == "" ? "It took too long to start." : why); } Problem = ""; _nudge.Set();
                }
                catch (Exception e) { Problem = e.Message; Drop(); _again = DateTime.UtcNow.AddSeconds(Problem.StartsWith("Waiting") ? 2 : Math.Min(30, 3 << Math.Min(3, _bad++))); if (!Problem.StartsWith("Waiting")) Store.Log("capture: " + e.Message); }
                Starting = false; Tell();
            }
            // With nothing running, the Capture tab still shows what would be recorded.
            bool look = _watched && _e is null && Scene.Pics.Count > 0; if (!look && _look is not null) { _look.Stop(); _look = null; } if (look && _look is null)
                try { Display? d = null; Win.App? w = null; try { (d, w) = Find(Scene); } catch (IOException e) { Problem = e.Message; } var b = new Board(d, w, Scene.Pics, 0, 30) { Watched = true, Seen = (p, x, y) => Seen?.Invoke(p, x, y) }; _look = b; _lookKey = KeyNow(); if (d is not null || w is not null) Problem = ""; new Thread(() => { b.Run(null); b.Dispose(); }) { IsBackground = true, Name = "Preview" }.Start(); } catch (Exception e) { Problem = e.Message; }
            if (_e is { } n) n.Board.Watched = _watched;
        }
        catch (Exception e) { Store.Log("capture: " + e); Problem = e.Message; } finally { _gate.Release(); Tell(); }
    }
    /// <summary>Open the devices the scene shows while somebody looks at it or it is being recorded, and let go of all others.</summary>
    public IEnumerable<string> Heard() => _e?.Sources.Select(s => s.Key) ?? [];
    void Hold() { lock (_hold) Cams.Keep(!_end && (_watched || S.Replay || _rec) ? [.. Scene.Pics.Where(l => !S.IsOff(l))] : []); } readonly Lock _hold = new();
    /// <summary>Turn a webcam or capture card itself on or off. Its layers keep their place, and what is running goes on. Off lets go of its picture and its sound at once.</summary>
    public void Device(string dev, bool on) { lock (_hold) { S.DevicesOff = [.. S.DevicesOff.Where(x => x != dev), .. on ? Array.Empty<string>() : [dev]]; } S.Save(); Hold(); Refresh(); Tell(); }
    string _lookKey = ""; List<string> _t = []; public const string Nothing = "Add something to record first.";
    /// <summary>The scene or a layer was changed. Places and names take effect at once. A different monitor, size or set of tracks starts replay over.</summary>
    public void Update(bool save = true)
    {
        if (Waiting && Scene.Any && !_rec) SetReplay(true); if (save) S.Save(); _e?.Board.Arrange(Scene.Pics); if (_look is { } l) { if (_lookKey != KeyNow()) { l.Stop(); _look = null; } else l.Arrange(Scene.Pics); } _nudge.Set(); int my = ++_turn; _ = Task.Run(async () => { await Task.Delay(400).ConfigureAwait(false); if (my == _turn) await Turn().ConfigureAwait(false); });
    }
    int _turn;
    /// <summary>During a recording the tracks and the size are fixed, so only scenes with the same ones can be switched to.</summary>
    public bool CanSwitch(Scene s) => !_rec || _e is null || s.Sounds.Select(t => t.Id).SequenceEqual(_t) && (s.Display is null) == (Scene.Display is null) && (s.Display is not { } d || d.Mode == Scene.Display!.Mode && d.Monitor == Scene.Display.Monitor && d.Exe == Scene.Display.Exe);
    public void Switch(int i) { if (i == S.At || i < 0 || i >= S.Scenes.Count) return; if (!CanSwitch(S.Scenes[i])) { Said?.Invoke("That scene has other tracks or another screen, so it can't be used in the middle of a recording.", true); return; } S.At = i; Update(); Tell(); }
    /// <summary>Replay was wanted from the start, but there is nothing to record yet. It comes on with the first thing that is added.</summary>
    public bool Waiting { get; private set; } /// <summary>The PC is shutting down, so replay doesn't come back after a recording.</summary>
    public bool Ending;
    public void Start(bool on) { S.AtStart = on; S.Save(); if (!on || S.Replay) return; if (Scene.Any) SetReplay(true); else Waiting = true; }
    public void SetReplay(bool on) { if (_rec) { Said?.Invoke("Instant replay can't be changed while recording.", true); return; } if (on && !Scene.Any) { Said?.Invoke(Nothing, true); Tell(); return; } Waiting = false; S.Replay = on; S.Asked = S.Used = true; _bad = 0; _again = default; S.Save(); Tell(); _ = Task.Run(Turn); }

    string Name(string what) { var n = $"{(Game == "" ? what : Game)} {DateTime.Now:yyyy-MM-dd HH.mm.ss}"; foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, ' '); return n.Trim(); }
    public async Task Save(int which)
    {
        if (_rec) { Said?.Invoke("Instant replay is paused while recording.", true); return; } if (!S.Replay) { Said?.Invoke("Instant replay is off, so there is nothing to save.", true); return; } if (_e is not { Ready: true } e || e.HeldSecs < 1) { Said?.Invoke(Problem != "" ? "Nothing to save yet. " + Problem : "Replay is still starting. Try again in a moment.", true); return; }
        Saving = true; Tell(); try { var g = Game; var f = await e.SaveReplay(_folder(g), Name("Replay"), S.Secs[which]).ConfigureAwait(false); Saved?.Invoke(f, e.Tracks, g, false); } catch (Exception x) { Store.Log("save: " + x); Said?.Invoke("The replay couldn't be saved: " + x.Message, true); } Saving = false; Tell();
    }
    public async Task Record()
    {
        if (_stopping || Starting && _rec) return; if (_rec) { await Finish().ConfigureAwait(false); return; } if (!Scene.Any) { Said?.Invoke(Nothing, true); return; } S.Used = true; _rec = true; Tell(); await Task.Run(Turn).ConfigureAwait(false); if (_e is not { Ready: true } e) { _rec = false; Said?.Invoke("The recording didn't start: " + Problem, true); Tell(); _ = Turn(); return; }
        try { var dir = _folder(Game); if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!) is { AvailableFreeSpace: < 2_000_000_000 }) throw new IOException("There is less than 2 GB free where your clips are kept."); e.Hold = 3; e.StartRecording(dir, Name("Recording")); S.Unfinished = e.Unfinished; S.Save(); _recAt = e.T0; } catch (Exception x) { _rec = false; Said?.Invoke("The recording didn't start: " + x.Message, true); e.Hold = Longest; _ = Turn(); } Tell();
    }
    /// <summary>Stop recording and put the file together. Replay comes back by itself if it was on.</summary>
    public async Task Finish()
    {
        if (!_rec || _stopping || _e is not { } e) return; _stopping = Saving = true; Tell(); try { var f = await e.StopRecording().ConfigureAwait(false); S.Unfinished = null; S.Save(); Saved?.Invoke(f, e.Tracks, Game, true); } catch (Exception x) { Store.Log("stop: " + x); Said?.Invoke("The recording couldn't be finished yet. It will be put together the next time Snapback starts. " + x.Message, true); }
        _rec = false; _stopping = Saving = false; if (S.Replay) { e.Hold = Longest; _bad = 0; } await Turn().ConfigureAwait(false);
    }
    public void Lengths() { S.Save(); if (_e is { } e && !_rec) e.Hold = Longest; Tell(); }

    // ---------------------------------------------------------------- the mixer
    /// <summary>The same program again, even if it moved or its file got another name.</summary>
    Voice? Known(string key, string name) => S.Voices.Find(v => v.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? S.Voices.Find(v => !v.Key.Contains(':') && !key.Contains(':') && v.Name.Length > 3 && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    public string Suggest(Sort s) => s switch { Sort.Game => "game", Sort.Chat => "chat", Sort.Music => "music", Sort.LeaveOut => "out", _ => "mix" }; bool Has(string t) => t is "mix" or "out" || Scene.Sounds.Exists(x => x.Id == t);
    /// <summary>Where a row goes. Only what was added counts, with one exception: once games have their own track, a new game goes there by itself.</summary>
    Row Fill(Row r, string hint)
    {
        r.Hint = hint; r.Mine = Known(r.Key, r.Name); if (r.Mine is { } v) { r.Gain = Math.Clamp(v.Gain, MinGain, MaxGain); r.Mute = v.Mute; if (v.Track != "") r.Hint = v.Track == "out" || !Has(v.Track) && !Scene.Usual.Any(u => u.id == v.Track) ? hint : v.Track; if (Scene.In.Contains(v.Key)) { r.On = true; r.Track = Has(v.Track) ? v.Track : "mix"; return r; } }
        r.Track = "out"; if (hint == "game" && r.Kind is "app" or "pc" && r.Mine?.Track is not "out" && Has("game") && Scene.Sounds.Exists(t => t.Id == "game") && hint == "game") { r.On = true; r.Track = "game"; } return r;
    }
    void Build()
    {
        var old = _rows.ToDictionary(r => r.Key); var l = new List<Row>(); if (Audio.PerApp) foreach (var a in _apps) { var r = Fill(new() { Key = a.Exe, Name = a.Name, Exe = a.Exe, Path = a.Path, Roots = a.Roots, Why = a.Why, Playing = a.Active, Usual = _rules.Usual(a) }, Suggest(a.Sort)); if (a.Doubled) { r.Track = "out"; r.On = false; r.Locked = true; } l.Add(r); }
        else l.Add(Fill(new() { Key = "pc:", Name = "PC sound", Kind = "pc", Playing = true, Why = "Windows can't give each program its own sound on this PC" }, "game"));
        foreach (var c in Scene.Pics.Where(p => p.Kind == "camera" && p.Sound != "")) { var r = Fill(new() { Key = "dev:" + c.Device, Name = c.Name, Kind = "device", Of = c, Playing = true }, "game"); r.Hush = S.IsOff(c) ? DeviceOff : !c.Show ? "Off while the layer is hidden" : Scene.Covered(c, Shape, _e?.Board.Ratio ?? _look?.Ratio ?? 16 / 9.0) is { } n ? $"Off while {n} covers it" : ""; l.Add(r); } var (id, name) = _mic(); l.Add(Fill(new() { Key = "mic:", Name = "Microphone", Kind = "mic", Path = id, Why = name, Playing = true }, "mic"));
        foreach (var r in l) if (old.TryGetValue(r.Key, out var o)) { r.Level = o.Level; r.Clip = o.Clip; } bool same = l.Count == _rows.Count && l.Zip(_rows).All(z => z.First.Key == z.Second.Key && z.First.Track == z.Second.Track && z.First.Name == z.Second.Name && z.First.Gain == z.Second.Gain && z.First.Mute == z.Second.Mute && z.First.Playing == z.Second.Playing && z.First.On == z.Second.On && z.First.Hush == z.Second.Hush && z.First.Hint == z.Second.Hint && z.First.Usual == z.Second.Usual && z.First.Mine?.Sure == z.Second.Mine?.Sure); _rows = l; if (!same) Tell();
    }
    /// <summary>The size of what a layer shows now, or nothing when it is see-through.</summary>
    public const string DeviceOff = "Device off"; string _hush = ""; /// <summary>A webcam that starts or stops can uncover what is behind it, and its sound follows.</summary>
    public void Look() { var h = string.Join("|", Scene.Pics.Where(p => p.Kind == "camera" && p.Sound != "").Select(c => c.Name + (S.IsOff(c) ? "off" : c.Show ? Scene.Covered(c, Shape, _e?.Board.Ratio ?? _look?.Ratio ?? 16 / 9.0) : "-"))); if (h == _hush) return; _hush = h; Refresh(); }
    static (double, double)? Shape(Layer l) => l.Kind == "display" ? (0, 0) : Cams.Get(l) is { Live: true } c ? (c.W, c.H) : null;
    /// <summary>A game in the picture that makes sound, while that sound isn't recorded. It stays until the sound is added, the game closes, or it is waved off.</summary>
    public Row? Missing { get; private set; } string _said = ""; /// <summary>A new one was found.</summary>
    public event Action<Row>? Alarm; string _loudOf = ""; int _loud; /// <summary>The loudest it was since the last look.</summary>
    float _peak; public bool Denied(string exe) => S.NotGames.Contains(exe, StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Only the game in front counts, only when the picture shows it, and only after it made sound for a while. What was added, taken out on purpose
    /// or called "not a game" never does. Something that only fills the screen has to go on much longer than a known game.
    /// </summary>
    void Listen(Win.App? w)
    {
        Shown = w is not null && Scene.Display is { Show: true } && Seen1(w);
        bool Quiet(Row r) => r.On || r.Locked || r.Mine is { Track: "out" } || Denied(r.Key); if (Missing is { } m) { var n = _rows.Find(r => r.Key == m.Key); if (n is null || Quiet(n) || Scene.Display is not { Show: true }) { Missing = null; Tell(); } else Missing = n; }
        var q = w is null || !Shown ? null : _rows.Find(r => r.Kind == "app" && r.Key.Equals(w.Exe, StringComparison.OrdinalIgnoreCase)); if (q is null || Quiet(q) || _rules.NoGame(q.Key) || _rules.Known(q.Key) is not null || !Finder.Front(q.Key)) { _loudOf = ""; _loud = 0; return; } if (_loudOf != q.Key) { _loudOf = q.Key; _loud = 0; _peak = 0; }
        if (_peak > 0.003f) _loud++; _peak = 0; if (Missing?.Key == q.Key || _loud < (Finder.Surely(q.Path, q.Name) ? 3 : 14)) return; Missing = q; Store.Log($"a game's sound isn't recorded: {q.Key}"); Tell(); Alarm?.Invoke(q);
    }
    /// <summary>The game is on what the scene shows, and not on another monitor.</summary>
    public bool Shown { get; private set; } bool Seen1(Win.App w) { if (Scene.Display is not { Mode: "screen" } l) return true; var all = Board.All(); var want = (all.Find(x => x.Id == l.Monitor) ?? all.FirstOrDefault())?.Id; var on = Win.MonitorOf(w.Hwnd); return want is null || on == "" || on.Equals(want, StringComparison.OrdinalIgnoreCase); }
    public void Refreshed() => Tell();
    public void NotGame(Row r) { if (!Denied(r.Key)) S.NotGames.Add(r.Key); Missing = null; Kept(); }
    IEnumerable<(string, int, float, Func<(IAudioClient?, int, string)>)> Wants()
    {
        foreach (var r in _rows)
        {
            if (!r.Heard) continue; int t = _t.IndexOf(r.Track); float g = r.Factor; switch (r.Kind) { case "app": foreach (int p in r.Roots) yield return ($"{r.Key}>{p}", t, g, () => Audio.Program(p)); break; case "mic": { var id = r.Path; yield return ("mic:>" + id, t, g, () => Audio.Mic(id)); break; } case "pc": yield return ("pc:>", t, g, () => Audio.Output(null)); break; default: { var id = SoundOf(r.Of!); if (id != "") yield return (r.Key + ">" + id, t, g, () => Audio.Mic(id)); break; } }
        }
    }
    /// <summary>The sound input that goes with a capture card, found by the words their names share.</summary>
    public static string SoundOf(Layer l)
    {
        if (l.Sound != "auto") return l.Sound; static HashSet<string> Words(string s) => [.. System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(), "[a-z0-9]{2,}").Select(m => m.Value).Except(["video", "audio", "capture", "device", "digital", "interface", "usb", "the", "source", "box"])]; var w = Words(l.Device);
        return Audio.Inputs().Select(d => (d.id, n: Words(d.name).Count(w.Contains))).Where(x => x.n > 0).OrderByDescending(x => x.n).Select(x => x.id).FirstOrDefault() ?? "";
    }
    /// <summary>Lists the programs, reads their levels, and keeps the recording fed.</summary>
    void Ears()
    {
        long look = 0; while (!_end)
        {
            bool on = _watched || _e is not null; if (!on) { Finder.Quiet(); _ear?.Stop(); _ear = null; _earKey = ""; if (Missing is not null) { Missing = null; Tell(); } _loud = 0; _nudge.WaitOne(2000); continue; } bool now = _nudge.WaitOne(_watched ? 33 : 400); try
            {
                Win.App? g = null; bool looked = false; if (Win.Now - look > 15_000_000) { look = Win.Now; looked = true; var w = Scene.Display is { Mode: "window", Exe: not "" } d ? Win.Find(d.Exe) : Finder.Game(_rules); g = w; Game = w?.Name ?? ""; _apps = Finder.Look(_rules, w?.Exe); now = true; } if (now) Build(); if (looked) { bool had = Shown; Listen(g); if (Game != _said || had != Shown) { _said = Game; Tell(); } } var e = _e; if (now && e is { T0: not 0 }) e.SetSources(Wants());
                if (_loudOf != "") _peak = Math.Max(_peak, Finder.LevelOf(_loudOf)); if (!_watched) continue; if (e is { Ready: true }) { _ear?.Stop(); _ear = null; _earKey = ""; var s = e.Sources; foreach (var r in _rows) { float v = 0; string why = ""; foreach (var f in s) if (f.Key.StartsWith(r.Key + ">")) { v = Math.Max(v, f.Peak); r.Clip = Math.Max(r.Clip, f.Clip); why = f.S.Problem; } r.Level = v; r.Problem = r.Kind == "app" ? "" : why; } var lv = _rows.Exists(r => r.Kind == "app" && !r.Heard) ? Finder.Levels() : null; if (lv is not null) foreach (var r in _rows) if (r.Kind == "app" && !r.Heard) Level(r, lv.GetValueOrDefault(r.Key)); }
                else
                {
                    var lv = Finder.Levels(); foreach (var r in _rows) if (r.Kind == "app") Level(r, lv.GetValueOrDefault(r.Key)); var m = _rows.FirstOrDefault(r => r.Kind == "mic"); string k = m is null || !m.Heard ? "" : m.Path + "!"; if (k != _earKey) { _ear?.Stop(); _ear = k == "" ? null : new(k, _earAt = Win.Now, () => Audio.Mic(k[..^1])); _earDone = 0; _earKey = k; }
                    if (_ear is { } q && m is not null) { long till = (long)((Win.Now - _earAt) * (Source.Hz / 1e7)) - Source.Hz / 20; var b = new float[960]; float pk = 0; if (till - _earDone > Source.Hz) _earDone = till - 480; while (till - _earDone >= 480) { q.Take(_earDone, 480, b); _earDone += 480; foreach (var x in b) pk = Math.Max(pk, Math.Abs(x)); } Level(m, pk); m.Problem = q.Problem; }
                }
            }
            catch (Exception x) { Store.Log("mixer: " + x.Message); Thread.Sleep(500); }
        }
        Finder.Quiet(); _ear?.Stop();
    }
    long _earAt, _earDone; static void Level(Row r, float v) { v *= r.Factor; if (v > 1) r.Clip = Win.Now; r.Level = v; }
    Voice Mine(Row r) { var v = Known(r.Key, r.Name); if (v is null) S.Voices.Add(v = new()); if (v.Key != "" && v.Key != r.Key) foreach (var s in S.Scenes) for (int i = 0; i < s.In.Count; i++) if (s.In[i] == v.Key) s.In[i] = r.Key; v.Key = r.Key; v.Name = r.Name; return v; }
    void Kept() { S.Save(); Build(); _nudge.Set(); Tell(); }
    /// <summary>Send a program's sound to a track, and remember that.</summary>
    public void Send(Row r, string track) { var v = Mine(r); v.Track = track; v.Sure = true; if (track != "out") S.NotGames.RemoveAll(x => x.Equals(r.Key, StringComparison.OrdinalIgnoreCase)); if (Missing?.Key == r.Key) Missing = null; if (track == "out") Scene.In.Remove(v.Key); else if (!Scene.In.Contains(v.Key)) Scene.In.Add(v.Key); Kept(); }
    /// <summary>The name of the track a row would go to, and its color.</summary>
    public string Offering(Row r) => Has(r.Hint) || Room ? r.Hint : "mix"; public (string name, string color) Offer(Row r) => Scene.Sounds.Find(t => t.Id == r.Hint) is { } t ? (t.Name, t.Color) : Room && Scene.Usual.FirstOrDefault(u => u.id == r.Hint) is { id: not null } u ? (u.name, u.color) : ("Full Mix", "#8A93A3"); bool Room => Scene.Sounds.Count < Scene.Most && !_rec;
    /// <summary>Add its sound the way it was suggested. The track is made if it isn't there yet.</summary>
    public void Agree(Row r) => Put(r, r.Hint);
    /// <summary>Add it to one of the usual tracks, which is made if it isn't there yet, or to one that exists.</summary>
    public void Put(Row r, string track) { if (!Has(track)) { if (Room && Scene.Usual.FirstOrDefault(u => u.id == track) is { id: not null } u) AddTrack(u.id, u.name, u.color); else track = "mix"; } Send(r, track); }
    /// <summary>A capture card was added. Its sound comes along.</summary>
    public void With(Layer l) { if (l.Sound != "") Put(new() { Key = "dev:" + l.Device, Name = l.Name, Kind = "device", Of = l }, "game"); }
    public Track AddTrack(string id, string name, string color) { var t = new Track { Name = name, Color = color }; if (id != "") t.Id = id; Scene.Sounds.Add(t); Update(); return t; }
    public void SetGain(Row r, double db, bool save = true) { var v = Mine(r); v.Gain = Math.Clamp(Math.Round(db, 1), MinGain, MaxGain); r.Gain = v.Gain; if (save) Kept(); else { Build(); _nudge.Set(); } } public void SetMute(Row r, bool on) { Mine(r).Mute = on; Kept(); }
    public void Refresh() { Build(); _nudge.Set(); }
    public void Dispose() { _end = true; _nudge.Set(); _look?.Stop(); Drop(); Cams.Keep([]); }
}
static class LayerNames { public static string Name0(this Layer l) => l.Mode == "window" && Win.Find(l.Exe) is { } w ? w.Name : Path.GetFileNameWithoutExtension(l.Exe); }
