using System.IO;
using System.Windows;
using Snapback.Capture;

namespace Snapback;

/// <summary>Ties replay and recording to the main window: the tab, the shortcuts, the icons, and what happens when a clip is ready.</summary>
public partial class MainWindow
{
    Deck? _deck; Shortcuts? _short; Tray? _tray; Page? _cap; bool _quit;
    internal Capture.Setup? CaptureSetup => _deck?.S;
    FrameworkElement CapturePage() => _cap ??= new Page(this, _deck!, _short!, () => StartTour("capture"));
    void StartCapture()
    {
        if (_deck is not null) return; Store.Dir = Path.GetDirectoryName(Paths.In("x"))!; Store.Log = Log.Write; Engine.Ff = FF.Ffmpeg ?? Engine.Ff; _deck = new Deck(() => (S.MicId, S.MicId.Length == 0 ? Recorder.Default() ?? "" : S.MicName), ClipFolder); _short = new(this, _deck); _tray = new(this, _deck); _tray.Chosen += what => { if (what == "quit") Quit(); else Surface(); };
        _deck.Changed += () => Dispatcher.BeginInvoke(() => { _short.Apply(); _tray.Update(); CapDot.Visibility = _deck.Recording || _deck.Replay ? Visibility.Visible : Visibility.Collapsed; Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => MoveTab(false)); CapDot.Fill = Ui.Fix(_deck.Recording ? "#F0483C" : "#4FA3FF"); CapDot.ToolTip = _deck.Recording ? "Recording" : "Instant replay is on"; });
        _deck.Said += (t, bad) => Dispatcher.BeginInvoke(() => { Say(t, bad); if (bad && !IsActive && _deck.S.Tell) Toast.Show(this, "Snapback", t, Surface); }); _deck.Saved += (f, tracks, game, rec) => Dispatcher.BeginInvoke(() => Landed(f, tracks, game, rec));
    }
    /// <summary>A game with its own folder among the clips gets them there. Everything else goes straight into the clips folder.</summary>
    string ClipFolder(string game) { var root = S.LibraryRoot; if (game == "") return root; foreach (var c in Path.GetInvalidFileNameChars()) game = game.Replace(c, ' '); var d = Path.Combine(root, game.Trim()); return Directory.Exists(d) ? d : root; }
    void Landed(string file, List<string> tracks, string game, bool rec)
    {
        var r = Library.I.Get(file); r.Labels = new() { [0] = "Full Mix" }; for (int i = 0; i < tracks.Count; i++) r.Labels[i + 1] = tracks[i]; if (game != "" && Games.Ranked().Select(x => x.Name).FirstOrDefault(g => g.Equals(game, StringComparison.OrdinalIgnoreCase)) is { } g) Games.Set(file, g); Library.I.Touch(); string what = rec ? "Recording saved" : "Replay saved", name = Path.GetFileName(file); Say($"{what}: {name}"); if (_deck!.S.Tell && !IsActive) Toast.Show(this, what, name + "\nClick to watch it.", () => { Surface(); ShowClip(file); });
    }
    void ShowClip(string f) { if (!File.Exists(f)) return; TabView.IsChecked = true; Open(f); }
    void Surface() { Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; if (ShowActivated) Activate(); }
    void Quit() { _quit = true; Close(); _quit = false; }
    /// <summary>True when closing should wait or only hide the window.</summary>
    bool HoldOpen()
    {
        if (_deck is not { } d) return false; if (!_quit && !_leaving && d.S.Tray && (d.Replay || d.Recording)) { Hide(); Log.Write("window hidden, still running by the clock"); if (!d.S.TrayTold) { d.S.TrayTold = true; d.S.Save(); Toast.Show(this, "Snapback is still running", (d.Recording ? "It is still recording." : "Instant replay is still on.") + " Right-click its icon by the clock to stop it or to quit.", Surface); } return true; }
        if (d.Recording || d.Saving) { IsEnabled = false; _ = Task.Run(async () => { await d.Finish(); for (int i = 0; i < 600 && d.Saving; i++) await Task.Delay(100); _ = Dispatcher.BeginInvoke(() => { IsEnabled = true; Quit(); }); }); return true; } return false;
    }
    void EndCapture() { _tray?.Remove(); _deck?.Dispose(); }
    bool _askedNow;
    /// <summary>Asked once: at the end of the first setup, or after the update that brought capture.</summary>
    void MaybeAskReplay() { if (_askedNow || _deck is not { S.Asked: false } d || S.TourDue || _tour is not null || !IsVisible || Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1") return; _askedNow = true; Page.Ask(this, d, _short!); }

    void GoCapture() { LeaveQueue(); TabCap.IsChecked = true; }
    List<Step> StepsCapture() =>
    [
        new("Capture", "Each app gets its own sound track", "Everything that makes sound shows up here: your game, Discord, music and your microphone. On separate tracks, you can turn one down or off later without touching the rest.", () => Where(_cap!.MixPart), null, null, GoCapture),
        new("Capture", "Check the track once", "Snapback suggests a track for each app. If it's right, click Confirm. If not, pick another track from the menu. It remembers your choice, also after the app restarts or updates.", () => Where(_cap!.MixPart), null, null, GoCapture, p => { var t = Ui.Text("No apps in the list? Start your game or Discord and let it make a sound.", true, 12.5); t.Margin = new Thickness(0, 10, 0, 0); p.Children.Add(t); }),
        new("Capture", "These are the tracks in your clip", "Drag them into the order you want. Right-click one to rename it, recolor it or combine it with another. Track 1 is always the Full Mix, which is what other players play.", () => Where(_cap!.TrackPart), null, null, GoCapture),
        new("Capture", "Set the levels", "The slider makes an app louder or quieter in the recording only. You still hear it as before. Green is fine, yellow is loud, and red is nearly too loud.", () => Where(_cap!.MixPart), null, null, GoCapture),
        new("Capture", "One limit", "Voice chat that is part of a game can't be separated from the game, because both come out of the same program. Use Discord or another separate app if you want voices on their own track.", () => Where(_cap!.NotePart), null, null, GoCapture),
        new("Capture", "Save what just happened", "Turn on instant replay here. Then a shortcut saves the last moments, in any of the three lengths above. Or press Start recording to record everything until you stop.", () => Where(_cap!.BarPart), null, null, () => { GoCapture(); _deck!.S.Taught = true; _deck.S.Save(); })
    ];
    /// <summary>Checks of the capture side. Only made-up pictures, programs and sounds are used for these.</summary>
    async Task TestCap(string[] a, Action<string> W)
    {
        var d = _deck!; string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); double P(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); Row R(string k) => d.Rows.First(r => r.Key.Equals(k, StringComparison.OrdinalIgnoreCase)); Capture.Layer L(string n) => d.Scene.Pics.First(l => l.Name == n);
        switch (a[1])
        {
            case "state": W($"replay={d.Replay} want={d.S.Replay} rec={d.Recording} run={d.Running} held={N(d.Held)} recsecs={N(d.RecSecs)} size={d.Size} game={d.Game} problem={d.Problem} tray={_tray!.State} say={Status.Text}"); foreach (var r in d.Rows) W($"  row {r.Key} | {r.Name} | {r.Kind} | track={r.Track} hint={r.Hint} sure={r.Mine?.Sure} gain={r.Gain} mute={r.Mute} level={N(20 * Math.Log10(Math.Max(1e-4, r.Level)))} clip={r.Clip > 0} {r.Problem} {r.Why}"); foreach (var l in d.Scene.Pics) W($"  layer {l.Name} {l.Kind} {N(l.X)},{N(l.Y)} {N(l.W)}x{N(l.H)} show={l.Show} live={Cams.Get(l)?.Live} {Cams.Get(l)?.W}x{Cams.Get(l)?.H} {Cams.Get(l)?.Problem}"); W("  tracks " + string.Join(", ", d.Scene.Sounds.Select(t => t.Name))); break;
            case "replay": d.SetReplay(a[2] == "1"); break; case "save": await d.Save(int.Parse(a[2])); W("saved " + Status.Text); break; case "rec": await d.Record(); break; case "secs": _cap!.SetLength(int.Parse(a[2]), int.Parse(a[3])); break; case "key": _short!.Do(int.Parse(a[2])); break; case "judge": W($"{a[2]}: {_short!.Judge(int.Parse(a[3]), a[2])}"); break;
            case "gain": d.SetGain(R(a[2]), P(a[3])); break; case "mute": d.SetMute(R(a[2]), a[3] == "1"); break; case "send": d.Send(R(a[2]), d.Scene.Sounds.Find(t => t.Name == a[3])?.Id ?? a[3]); break; case "agree": d.Agree(R(a[2])); break; case "track": d.AddTrack("", a[2], "#F27BB5"); break; case "combine": _cap!.Combine(d.Scene.Sounds.First(t => t.Name == a[2]), d.Scene.Sounds.First(t => t.Name == a[3])); break; case "order": _cap!.Shift(d.Scene.Sounds, int.Parse(a[2]), int.Parse(a[3])); d.Update(); break;
            case "addcam": _cap!.AddCam(Cam.Devices()[int.Parse(a[2])]); break; case "place": { var l = L(a[2]); (l.X, l.Y, l.W, l.H) = (P(a[3]), P(a[4]), P(a[5]), P(a[6])); if (a.Length > 7) l.Fill = a[7] == "fill"; d.Update(); break; } case "show": L(a[2]).Show = a[3] == "1"; d.Update(); break; case "device": L(a[2]).Device = a[3]; d.Update(); break; case "window": d.Scene.Display!.Mode = a[2] == "" ? "screen" : "window"; d.Scene.Display.Exe = a[2]; d.Update(); break; case "pointer": d.Scene.Display!.Pointer = a[2] == "1"; d.Update(); break;
            case "scene": if (a[2] == "new") d.S.Scenes.Add(Capture.Scene.Fresh(a[3])); else if (a[2] == "copy") d.S.Scenes.Add(d.Scene.Copy(a[3])); else d.Switch(int.Parse(a[2])); d.Update(); break; case "quality": d.S.Quality = new() { Preset = "Custom", Height = int.Parse(a[2]), Fps = int.Parse(a[3]), Codec = a[4], Level = int.Parse(a[5]) }; d.Update(); break; case "select": _cap!.Pic.Selected = L(a[2]); d.Update(); break;
            case "drag": { double w = _cap!.Pic.ActualWidth, h = _cap.Pic.ActualHeight; _cap.Pic.Down(new(P(a[2]) * w, P(a[3]) * h)); for (int i = 1; i <= 8; i++) _cap.Pic.Drag(new((P(a[2]) + (P(a[4]) - P(a[2])) * i / 8) * w, (P(a[3]) + (P(a[5]) - P(a[3])) * i / 8) * h), false); _cap.Pic.Up(); break; } case "ask": _ = Dispatcher.BeginInvoke(() => Page.Ask(this, d, _short!)); break; case "keyask": _ = Dispatcher.BeginInvoke(() => _short!.Ask(this, 0, () => { })); break; case "hide": Hide(); break; case "close": Close(); W($"visible={IsVisible} tray={_tray!.State}"); break; case "quit": Quit(); break; case "crash": new Thread(() => throw new InvalidOperationException("a crash made on purpose")).Start(); break; case "traymenu": Ui.Popup(_tray!.Menu()); break; case "toast": W($"sent={Toast.Show(this, a[2], a[3], Surface)}"); await Task.Delay(2500); W("windows says: " + Toast.Seen); break; case "where": W(_tray!.Place()); break; case "back": Show(); break;
            case "icons": { foreach (var (n, b) in new[] { ("rec", Tray.Whole(true, 64)), ("replay", Tray.Whole(false, 64)), ("plain", Tray.Whole(null, 64)), ("rec32", Tray.Whole(true, 32)), ("replay32", Tray.Whole(false, 32)), ("orec", Tray.Small(true)), ("oreplay", Tray.Small(false)) }) { var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var f = File.Create(Path.Combine(a[2], n + ".png")); en.Save(f); } W("icons ok"); break; }
            case "perf": { var me = System.Diagnostics.Process.GetCurrentProcess(); double c0 = me.TotalProcessorTime.TotalSeconds; await Task.Delay(5000); me.Refresh(); W($"cpu {N((me.TotalProcessorTime.TotalSeconds - c0) / 5 * 100)}% of a core, memory {me.WorkingSet64 / 1000000} MB"); break; }
        }
    }
}
