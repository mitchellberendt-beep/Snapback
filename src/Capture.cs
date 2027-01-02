using System.IO;
using System.Windows;
using Snapback.Capture;

namespace Snapback;

/// <summary>Ties replay and recording to the main window: the tab, the shortcuts, the icons, and what happens when a clip is ready.</summary>
public partial class MainWindow
{
    Deck? _deck; Shortcuts? _short; Tray? _tray; Page? _cap; bool _quit;
    internal Capture.Setup? CaptureSetup => _deck?.S; internal void SignsChanged() => _deck?.Refreshed();
    FrameworkElement CapturePage() => _cap ??= new Page(this, _deck!, _short!, () => StartTour("capture"));
    void StartCapture()
    {
        if (_deck is not null) return; Store.Dir = Path.GetDirectoryName(Paths.In("x"))!; Store.Log = Log.Write; Engine.Ff = FF.Ffmpeg ?? Engine.Ff; _deck = new Deck(() => (S.MicId, S.MicId.Length == 0 ? Recorder.Default() ?? "" : S.MicName), ClipFolder); _short = new(this, _deck); _tray = new(this, _deck); _tray.Chosen += what => { if (what == "quit") Quit(); else Surface(); };
        _deck.Changed += () => Dispatcher.BeginInvoke(() => { _short.Apply(); _tray.Update(); CapDot.Visibility = _deck.Recording || _deck.Replay || _deck.Missing is not null ? Visibility.Visible : Visibility.Collapsed; Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => MoveTab(false)); CapDot.Source = Tray.Small(_deck.Recording && _deck.Missing is null, _deck.Missing is not null, null, 64); CapDot.ToolTip = _deck.Missing is { } miss ? miss.Name + "'s sound may not be recorded" : _deck.Recording ? "Recording" : "Instant replay is on"; });
        _deck.Said += (t, bad) => Dispatcher.BeginInvoke(() => { Say(t, bad); if (bad && !IsActive && _deck.S.Tell) Toast.Show(this, "Snapback", t, Surface); }); _deck.Alarm += r => Dispatcher.BeginInvoke(() => { if (_deck.S.Tell && !IsActive && (_deck.Replay || _deck.Recording)) Toast.Show(this, $"You may not be recording {r.Name}'s sound", "Click to add it, or to turn this warning off for it.", () => { Surface(); OpenCapture(); }); }); _deck.Saved += (f, tracks, game, rec) => Dispatcher.BeginInvoke(() => Landed(f, tracks, game, rec));
    }
    /// <summary>A game with its own folder among the clips gets them there. Everything else goes straight into the clips folder.</summary>
    string ClipFolder(string game) { var root = S.LibraryRoot; if (game == "") return root; foreach (var c in Path.GetInvalidFileNameChars()) game = game.Replace(c, ' '); var d = Path.Combine(root, game.Trim()); return Directory.Exists(d) ? d : root; }
    void Landed(string file, List<string> tracks, string game, bool rec)
    {
        var r = Library.I.Get(file); r.Captured = DateTime.Now.Ticks; r.Title = game == "" ? null : game; r.Labels = new() { [0] = "Full Mix" }; for (int i = 0; i < tracks.Count; i++) r.Labels[i + 1] = tracks[i]; if (game != "" && Games.Ranked().Select(x => x.Name).FirstOrDefault(g => g.Equals(game, StringComparison.OrdinalIgnoreCase)) is { } g) Games.Set(file, g); Library.I.Touch(); _files.ShowTab(0); string what = rec ? "Recording saved" : "Replay saved", name = Path.GetFileName(file); Say($"{what}: {name}"); if (_deck!.S.Tell && !IsActive) Toast.Show(this, what, name + "\nClick to watch it.", () => { Surface(); ShowClip(file); });
    }
    void ShowClip(string f) { if (!File.Exists(f)) return; TabView.IsChecked = true; Open(f); }
    bool _quietStart; WindowState _wantState;
    /// <summary>Started with Windows: everything runs, but there is only an icon by the clock. The window is opened once without being drawn, because the rest of Snapback needs it.</summary>
    public void ShowQuietly() { var (st, act, bar) = (WindowState, ShowActivated, ShowInTaskbar); ShowActivated = ShowInTaskbar = false; WindowState = WindowState.Minimized; Show(); Hide(); _wantState = st; ShowInTaskbar = bar; ShowActivated = act; _quietStart = true; Log.Write("started quietly by the clock"); }
    void Questions() { if (!IsVisible) return; MaybeTour(); MaybeAskReplay(); MaybeAskPlayer(); }
    /// <summary>Asked once, unless Snapback already is the player.</summary>
    void MaybeAskPlayer()
    {
        if (S.AskedPlayer || Trial.Shy || _askedNow2 || S.TourDue || _tour is not null || _leaving || !IsVisible || NoAsk) return; _askedNow2 = true; bool have = Setup.IsPlayer(), yes = !have && Setup.AskPlayer(this); S.AskedPlayer = true; S.Save(); if (yes && !_leaving) Setup.Register(this);
    }
    bool _askedNow2; static bool NoAsk => Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1" && Environment.GetEnvironmentVariable("SNAPBACK_ASK") != "1";
    void Surface() { bool first = _quietStart; _quietStart = false; if (first) Soon("tour", Questions, 800); Show(); if (first) WindowState = _wantState; if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; if (ShowActivated) Activate(); }
    void Quit() { _quit = true; Close(); _quit = false; }
    /// <summary>True when closing should wait or only hide the window.</summary>
    bool HoldOpen()
    {
        if (_deck is not { } d) return false; if (!_quit && !_leaving && d.S.Tray && (d.Replay || d.Recording)) { Hide(); Log.Write("window hidden, still running by the clock"); if (!d.S.TrayTold) { d.S.TrayTold = true; d.S.Save(); Toast.Show(this, "Snapback is still running", (d.Recording ? "It is still recording." : "Instant replay is still on.") + " Right-click its icon by the clock to stop it or to quit.", Surface); } return true; }
        if (d.Recording || d.Saving) { IsEnabled = false; _ = Task.Run(async () => { await d.Finish(); for (int i = 0; i < 600 && d.Saving; i++) await Task.Delay(100); _ = Dispatcher.BeginInvoke(() => { IsEnabled = true; Quit(); }); }); return true; } return false;
    }
    void EndCapture() { _tray?.Remove(); _deck?.Dispose(); }
    bool _askedNow;
    /// <summary>Asked once: at the end of the first tour, or after the update that brought capture.</summary>
    void MaybeAskReplay()
    {
        if (_askedNow || _deck is not { S.AtStart: null } d || Off("capture") || S.TourDue || _tour is not null || !IsVisible || NoAsk) return; _askedNow = true;
        bool yes = Page.AskStart(this, d, _short!); if (_leaving) return; d.Start(yes); _short!.Apply(); if (yes && !d.Scene.Any) { OpenCapture(); Say("Pick what to record, then replay turns on."); }
    }
    // ---- the PC is shutting down
    bool _ending, _blocks; public bool Ending => _ending;
    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(nint h, string why); [System.Runtime.InteropServices.DllImport("user32")] static extern bool ShutdownBlockReasonDestroy(nint h);
    /// <summary>
    /// Windows asks whether it can shut down. Replay never holds it up. A recording, or a clip being saved, is finished first, and then Snapback closes by itself.
    /// </summary>
    public bool EndSession()
    {
        if (_ending) return true; bool rec = _deck is { Recording: true }; if (_blocks || rec || _deck is { Saving: true } || _trimBusy) { if (!_blocks) { _blocks = true; if (_deck is { } d) d.Ending = true; var h = new System.Windows.Interop.WindowInteropHelper(this).Handle; bool ok = ShutdownBlockReasonCreate(h, rec ? "Snapback is finishing your recording so it isn't damaged. This takes a moment." : "Snapback is finishing a clip. This takes a moment."); Log.Write($"shutdown waits for a {(rec ? "recording" : "clip")}, reason shown: {ok}"); _ = FinishFirst(h); } return false; }
        _ending = _leaving = true; Log.Write("nothing is being recorded, so the shutdown goes on"); try { if (_deck is { } d) d.Ending = true; StopRecording(); SaveProject(); S.Save(); Library.I.Flush(); } catch (Exception e) { Log.Write("shutdown: " + e.Message); } return true;
    }
    async Task FinishFirst(nint h)
    {
        try { if (_deck is { } d) await Task.Run(async () => { for (int i = 0; i < 1200 && (d.Recording || d.Saving); i++) { await d.Finish(); await Task.Delay(50); } }); for (int i = 0; i < 1200 && _trimBusy; i++) await Task.Delay(50); } catch (Exception e) { Log.Write("shutdown: " + e.Message); }
        _ending = _leaving = true; Log.Write("finished, so the shutdown can go on"); Close(); ShutdownBlockReasonDestroy(h);
    }

    public void OpenCapture() { if (Off("capture")) { Say("The Capture tab is hidden. Bring it back in the File menu, under Tabs."); return; } GoCapture(); }
    /// <summary>Ask for the first shortcut that isn't set, or show the tab when all are.</summary>
    public void ShortcutsNext() { int i = Array.IndexOf(_deck!.S.Keys, ""); _short!.Ask(this, Math.Max(0, i), () => { _short.Apply(); _deck.Update(); _cap?.All(); }); }
    public void CaptureOver() { if (_deck is not { Recording: false } d) { Say("Stop the recording first."); return; } d.SetReplay(false); d.S.Empty(); _short!.Apply(); d.Update(); d.Refresh(); OpenCapture(); _cap?.All(); }
    /// <summary>The capture shortcuts with a button each, for the list of all shortcuts.</summary>
    public void ShortcutRows(System.Windows.Controls.Panel p, Window w)
    {
        p.Children.Clear(); for (int k = 0; k < 4; k++) { int i = k; string key = _deck!.S.Keys[i]; var d = new System.Windows.Controls.DockPanel { Margin = new Thickness(0, 3, 18, 3) }; var b = Ui.Btn(key == "" ? "Set shortcut" : Shortcuts.Shown(key), () => _short!.Ask(w, i, () => { ShortcutRows(p, w); _cap?.All(); })); if (key == "") { b.Foreground = Ui.B("#F7CE6E"); b.Background = Ui.B("#26F0BC4B"); } System.Windows.Controls.DockPanel.SetDock(b, System.Windows.Controls.Dock.Right); d.Children.Add(b); var t = Ui.Text(Shortcuts.What[i]); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); p.Children.Add(d); }
    }
    void GoCapture() { LeaveQueue(); TabCap.IsChecked = true; }
    List<Step> StepsCapture() =>
    [
        new("Capture", "Pick what to record", "Click one to add it: your whole screen, only the game, or a webcam or capture card. Nothing is recorded until you start it.", () => Where(_cap!.StagePart), null, null, GoCapture),
        new("Capture", "Add your sounds", "Under Detected audio, everything that makes a sound shows up with a suggested track. Click Add, or pick another track first. Only what you add is recorded. Once you're set up, Hide folds the list away.", () => Where(_cap!.MixPart), null, null, GoCapture, p => { var t = Ui.Text("No apps in the list? Start your game or Discord and let it make a sound.", true, 12.5); t.Margin = new Thickness(0, 10, 0, 0); p.Children.Add(t); }),
        new("Capture", "Playing a new game?", "Check Detected audio whenever you play a new game. If a game in your picture makes sound that isn't recorded, a bright yellow bar shows up at the top. Add its sound there, leave it out, or click Not a game if it's wrong.", () => Where(_cap!.MixPart), null, null, GoCapture),
        new("Capture", "The top layer is in front", "Drag a layer up to put it in front. A capture card or webcam that is completely covered or hidden goes silent, and comes back when you can see it. Right-click anything to rename or recolor it. Does another program need your webcam or capture card? The power button turns off the device itself, and the layer keeps its place.", () => Where(_cap!.LayerPart), null, null, GoCapture),
        new("Capture", "Set the levels", "The slider makes an app louder or quieter in the recording only. You still hear it as before. Green is fine, yellow is loud, and red is nearly too loud.", () => Where(_cap!.MixPart), null, null, GoCapture),
        new("Capture", "Choose your shortcuts", "None are set to begin with. Click Set shortcut and press the keys you like, and you can save from inside a game. A yellow one still needs keys. The buttons always work.", () => Where(_cap!.SavePart), null, null, GoCapture),
        new("Capture", "Save what just happened", "Turn on instant replay here, or in Settings for each time Snapback starts. Then a shortcut saves the last moments, in any of the three lengths above. Or press Start recording to record everything until you stop. Your clips show up under Recently captured in View.", () => Where(_cap!.BarPart), null, null, () => { GoCapture(); _deck!.S.Taught = true; _deck.S.Save(); })
    ];
    /// <summary>Checks of the capture side. Only made-up pictures, programs and sounds are used for these.</summary>
    async Task TestCap(string[] a, Action<string> W)
    {
        var d = _deck!; string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); double P(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); Row R(string k) => d.Rows.First(r => r.Key.Equals(k, StringComparison.OrdinalIgnoreCase)); Capture.Layer L(string n) => d.Scene.Pics.First(l => l.Name == n);
        switch (a[1])
        {
            case "atstart": d.Start(a[2] == "1"); break; case "askstart": _ = Dispatcher.BeginInvoke(() => Page.AskStart(this, d, _short!)); break; case "askplayer": _ = Dispatcher.BeginInvoke(() => Setup.AskPlayer(this)); break; case "front": Finder.Fake = a[2]; break; case "notgame": d.NotGame(R(a[2])); break; case "fold": d.S.Folded = a[2] == "1"; _cap!.All(); break; case "others": d.S.Others = a[2] == "1"; _cap!.All(); break; case "logon": if (a.Length > 2) Setup.SetLogon(a[2] == "1"); W($"logon={Setup.AtLogon} player={Setup.IsPlayer()}"); break; case "missing": W($"missing={d.Missing?.Key} shown={d.Shown} game={d.Game} denied={string.Join(",", d.S.NotGames)} tray={_tray!.State} visible={IsVisible} state={WindowState}"); break; case "surface": Surface(); break; case "state": W($"replay={d.Replay} want={d.S.Replay} atstart={d.S.AtStart} waiting={d.Waiting} rec={d.Recording} run={d.Running} held={N(d.Held)} recsecs={N(d.RecSecs)} size={d.Size} game={d.Game} problem={d.Problem} tray={_tray!.State} say={Status.Text}"); foreach (var r in d.Rows) W($"  row {r.Key} | {r.Name} | {r.Kind} | track={r.Track} hint={r.Hint} on={r.On} hush={r.Hush} gain={r.Gain} mute={r.Mute} level={N(20 * Math.Log10(Math.Max(1e-4, r.Level)))} clip={r.Clip > 0} {r.Problem} {r.Why}"); foreach (var l in d.Scene.Pics) W($"  layer {l.Name} {l.Kind} {N(l.X)},{N(l.Y)} {N(l.W)}x{N(l.H)} show={l.Show} live={Cams.Get(l)?.Live} {Cams.Get(l)?.W}x{Cams.Get(l)?.H} {Cams.Get(l)?.Problem}"); W("  tracks " + string.Join(", ", d.Scene.Sounds.Select(t => t.Name))); break;
            case "replay": d.SetReplay(a[2] == "1"); break; case "save": await d.Save(int.Parse(a[2])); W("saved " + Status.Text); break; case "rec": await d.Record(); break; case "secs": _cap!.SetLength(int.Parse(a[2]), int.Parse(a[3])); break; case "key": _short!.Do(int.Parse(a[2])); break; case "judge": W($"{a[2]}: {_short!.Judge(int.Parse(a[3]), a[2])}"); break;
            case "gain": d.SetGain(R(a[2]), P(a[3])); break; case "mute": d.SetMute(R(a[2]), a[3] == "1"); break; case "send": d.Send(R(a[2]), d.Scene.Sounds.Find(t => t.Name == a[3])?.Id ?? a[3]); break; case "agree": d.Agree(R(a[2])); break; case "track": d.AddTrack("", a[2], "#F27BB5"); break; case "combine": _cap!.Combine(d.Scene.Sounds.First(t => t.Name == a[2]), d.Scene.Sounds.First(t => t.Name == a[3])); break; case "layer": _cap!.Shift(d.Scene.Pics, int.Parse(a[2]), int.Parse(a[3])); d.Update(); _cap.All(); break; case "order": _cap!.Shift(d.Scene.Sounds, int.Parse(a[2]), int.Parse(a[3])); d.Update(); break;
            case "screen": _cap!.AddScreen(a[2], ""); break; case "pick": _cap!.Start(a[2]); break; case "setkey": d.S.Keys[int.Parse(a[2])] = a[3]; d.S.Save(); _short!.Apply(); _cap!.All(); break; case "files": _files.ShowTab(int.Parse(a[2])); break; case "addcam": _cap!.AddCam(Cam.Devices()[int.Parse(a[2])]); break; case "place": { var l = L(a[2]); (l.X, l.Y, l.W, l.H) = (P(a[3]), P(a[4]), P(a[5]), P(a[6])); if (a.Length > 7) l.Fill = a[7] == "fill"; d.Update(); break; } case "power": _cap!.Press(L(a[2])); break; case "sound": L(a[2]).Sound = Audio.Inputs().First(i => i.name.Contains(a[3])).id; d.With(L(a[2])); d.Update(); break; case "busy": Cam.Busy = a[2]; break; case "off": W($"open={Cams.Open} off=[{string.Join(";", d.S.DevicesOff)}] sources={string.Join(",", d.Heard())} scene={d.S.At}"); foreach (var l in d.Scene.Pics) W($"  {l.Name} {l.Kind} {N(l.X)},{N(l.Y)} {N(l.W)}x{N(l.H)} color={l.Color} off={d.S.IsOff(l)} live={Cams.Get(l)?.Live} taken={Cams.Get(l)?.Taken} {Cams.Get(l)?.Problem}"); break; case "show": L(a[2]).Show = a[3] == "1"; d.Update(); break; case "device": L(a[2]).Device = a[3]; d.Update(); break; case "window": d.Scene.Display!.Mode = a[2] == "" ? "screen" : "window"; d.Scene.Display.Exe = a[2]; d.Update(); break; case "pointer": d.Scene.Display!.Pointer = a[2] == "1"; d.Update(); break;
            case "scene": if (a[2] == "new") d.S.Scenes.Add(Capture.Scene.Fresh(a[3])); else if (a[2] == "copy") d.S.Scenes.Add(d.Scene.Copy(a[3])); else d.Switch(int.Parse(a[2])); d.Update(); break; case "quality": d.S.Quality = new() { Preset = "Custom", Height = int.Parse(a[2]), Fps = int.Parse(a[3]), Codec = a[4], Level = int.Parse(a[5]) }; d.Update(); break; case "select": _cap!.Pic.Selected = L(a[2]); d.Update(); break;
            case "drag": { double w = _cap!.Pic.ActualWidth, h = _cap.Pic.ActualHeight; _cap.Pic.Down(new(P(a[2]) * w, P(a[3]) * h)); for (int i = 1; i <= 8; i++) _cap.Pic.Drag(new((P(a[2]) + (P(a[4]) - P(a[2])) * i / 8) * w, (P(a[3]) + (P(a[5]) - P(a[3])) * i / 8) * h), false); _cap.Pic.Up(); break; } case "ask": _ = Dispatcher.BeginInvoke(() => Page.Ask(this, d, _short!)); break; case "keyask": _ = Dispatcher.BeginInvoke(() => _short!.Ask(this, 0, () => { })); break; case "hide": Hide(); break; case "close": Close(); W($"visible={IsVisible} tray={_tray!.State}"); break; case "quit": Quit(); break; case "crash": new Thread(() => throw new InvalidOperationException("a crash made on purpose")).Start(); break; case "traymenu": Ui.Popup(_tray!.Menu()); break; case "toast": W($"sent={Toast.Show(this, a[2], a[3], Surface)}"); await Task.Delay(2500); W("windows says: " + Toast.Seen); break; case "where": W(_tray!.Place()); break; case "back": Show(); break;
            case "signs": { var v = new System.Windows.Media.DrawingVisual(); System.Windows.Media.RenderOptions.SetBitmapScalingMode(v, System.Windows.Media.BitmapScalingMode.NearestNeighbor); using (var c = v.RenderOpen()) { int row = 0; foreach (var bg in new[] { "#0D1526", "#F3F5F9" }) foreach (var (col, rec, whole) in new (string, bool, bool)[] { (Signs.Red, false, false), ("#FFD84A", false, false), ("#1466C8", false, false), (Signs.Red, true, false), (Signs.Red, false, true), ("#1466C8", false, true), (Signs.Red, true, true) }) { c.DrawRectangle(Ui.Fix(bg), null, new Rect(0, row * 130, 900, 130)); double x = 10; foreach (int z in new[] { 16, 24, 32 }) { var (o1, o2) = (d.S.ReplayColor, d.S.RecordColor); d.S.ReplayColor = d.S.RecordColor = col; var b = whole ? Tray.Whole(rec, z) : Tray.Small(rec, false, col, z); (d.S.ReplayColor, d.S.RecordColor) = (o1, o2); c.DrawImage(b, new Rect(x, row * 130 + 10, z, z)); x += z + 10; double big = z * (z == 16 ? 7 : z == 24 ? 5 : 3.5); c.DrawImage(b, new Rect(x, row * 130 + 8, big, big)); x += big + 20; } row++; } } var bm = new System.Windows.Media.Imaging.RenderTargetBitmap(600, 130 * 14, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); bm.Render(v); var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bm)); using var f = File.Create(a[2]); en.Save(f); W("signs ok"); break; }
            case "icons": { foreach (var (n, b) in (IEnumerable<(string, System.Windows.Media.Imaging.BitmapSource)>)[("rec", Tray.Whole(true, 64)), ("replay", Tray.Whole(false, 64)), ("plain", Tray.Whole(null, 64)), .. new[] { 16, 24, 32 }.SelectMany(z => new[] { ("rec" + z, Tray.Whole(true, z)), ("replay" + z, Tray.Whole(false, z)), ("warn" + z, Tray.Whole(false, z, true)), ("bar_rec" + z, Tray.Small(true, false, null, z)), ("bar_replay" + z, Tray.Small(false, false, null, z)), ("bar_warn" + z, Tray.Small(false, true, null, z)) }), ("orec", Tray.Small(true)), ("oreplay", Tray.Small(false))]) { var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var f = File.Create(Path.Combine(a[2], n + ".png")); en.Save(f); } W("icons ok"); break; }
            case "perf": { var me = System.Diagnostics.Process.GetCurrentProcess(); double c0 = me.TotalProcessorTime.TotalSeconds; await Task.Delay(5000); me.Refresh(); W($"cpu {N((me.TotalProcessorTime.TotalSeconds - c0) / 5 * 100)}% of a core, memory {me.WorkingSet64 / 1000000} MB"); break; }
        }
    }
}
