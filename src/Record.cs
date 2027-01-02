using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Snapback;

/// <summary>Recording your voice in the Edit tab, and switching the View or Edit tab off.</summary>
public partial class MainWindow
{
    // ------------------------------------------------------------ voice
    Recorder? _mic; Button _micBtn = null!; double _micAt, _micEnd; bool _micOn, _micLag, _micPlays; (double a, double b)? _micLoop; long _micDraw;
    public bool Recording => _mic is not null; static string VoiceFolder => Path.Combine(S.ProjectFolder, "Voice recordings");

    void MakeMic()
    {
        _micBtn = new Button { Style = (Style)FindResource("Icon"), Content = "\uE720", FontSize = 21, VerticalAlignment = VerticalAlignment.Center }; _micBtn.Click += (_, _) => ToggleRecord(); _micBtn.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.Popup(MicItems()); }; EditTools.Children.Add(_micBtn); _tb["Mic"] = _micBtn; LightMic();
        // Pausing the video is also a way to say "that's enough". Reaching its end isn't, so nobody is cut off.
        Loaded += (_, _) => { if (Eng is not null) Watch(); else EditA.Ready += _ => Watch(); }; void Watch() => Eng!.StateChanged += () => { if (Recording && _micPlays && !Eng.Playing && Eng.Position < _micEnd - 0.05) Dispatcher.BeginInvoke(StopRecording); };
    }
    void LightMic()
    {
        bool on = Recording; _micBtn.Background = on ? Ui.B("#E5303F") : System.Windows.Media.Brushes.Transparent; _micBtn.Foreground = on ? System.Windows.Media.Brushes.White : Ui.R("Fg"); _micBtn.ToolTip = on ? "Stop recording  (R)" : "Record your voice at the red line  (R)\nRight-click to choose the microphone";
    }
    List<object> MicItems()
    {
        var l = new List<object> { Ui.Item("", "Windows default" + (Recorder.Default() is { } d ? $"  ({d})" : ""), null, () => PickMic("", ""), true, S.MicId.Length == 0) }; foreach (var (id, name) in Recorder.Devices()) l.Add(Ui.Item("", name, null, () => PickMic(id, name), true, S.MicId == id));
        l.Add(new Separator()); l.Add(Ui.Item("\uE838", "Show my recordings", null, () => OpenFolder(VoiceFolder), Directory.Exists(VoiceFolder))); return l;
    }
    void PickMic(string id, string name) { HideAsk(); (S.MicId, S.MicName) = (id, name); S.Save(); Say(id.Length == 0 ? "Recording with the Windows default microphone" : "Recording with " + name); }
    void ToggleRecord() { if (Recording) StopRecording(); else StartRecording(); }
    void StartRecording()
    {
        if (!Editing || Eng is null) return; // No clip is needed, and it can carry on from the very end.
        Settle(); HideAsk(); if (Eng.Playing) Eng.Pause(); _micAt = Eng.Position; _micEnd = _p.Length; _micOn = _micLag = _micPlays = false; _micLoop = Eng.LoopRange;
        _mic = new Recorder(S.MicId, Paths.Unique(Path.Combine(VoiceFolder, $"Voice {DateTime.Now:yyyy-MM-dd HH.mm.ss}.wav"))); Line.Take = _mic; Line.TakeAt = _micAt; Line.TakeLag = 0; Line.Refresh(); BuildHeads(); LightMic(); Refocus();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Line.ShowTake);
    }
    /// <summary>Every frame while recording: start playing whatever is on the timeline once the microphone is really on, and keep the waveform growing.</summary>
    void MicFrame()
    {
        if (_mic is not { } m) return; if (m.State == Recorder.At.Ended) { StopRecording(); return; } if (m.State == Recorder.At.Opening) return;
        if (!_micOn) { _micOn = true; if (Eng is not null && _micAt < _micEnd - 0.05) { Eng.LoopRange = null; if (S.MicMutes) Eng.Master = 0; Eng.Play(); _micPlays = Eng.Playing; } Say("Recording. Press R or the red button to stop."); }
        // The video needs a moment to get going. What was recorded before that is skipped, so the voice sits where it was said.
        if (_micPlays && !_micLag && Eng!.Position > _micAt + 0.12) { _micLag = true; Line.TakeLag = Math.Clamp(m.Now - (Eng.Position - _micAt), 0, 1.5); }
        if (Environment.TickCount64 - _micDraw < 30) return; _micDraw = Environment.TickCount64; Line.Pulse(Eng?.Playing == true);
    }
    /// <summary>Stop, and put what was said on the timeline as a normal piece of audio. Safe to call at any time.</summary>
    void StopRecording()
    {
        if (_mic is not { } m) return; _mic = null; m.Stop(); bool stayed = !_micPlays || Eng?.Playing != true; double film = _p.VideoLength, lag = Line.TakeLag, len = m.Length; Line.Take = null; if (Eng is not null) { if (_micPlays && Eng.Playing) Eng.Pause(); if (_micOn) { Eng.LoopRange = _micLoop; Eng.Master = _mute ? 0 : S.Volume; } } LightMic();
        if (lag > len - 0.1) lag = 0; bool kept = len - lag >= 0.1 && File.Exists(m.File);
        if (kept) { var a = new AudioClip { Path = m.File, In = lag, Out = len, SrcDuration = len, Start = _micAt }; _p.Audio.Add(a); Line.Selected = a; Commit(stayed ? _micAt : null); } // back to where it starts, ready to be played
        else { if (m.State == Recorder.At.Ended && File.Exists(m.File)) try { File.Delete(m.File); } catch { } Line.Refresh(); BuildHeads(); }
        double over = _p.Clips.Count > 0 ? Math.Min(len - lag, _micAt + len - lag - film) : 0; var part = kept ? " Everything up to then is on the timeline." : "";
        switch (m.Problem)
        {
            case Recorder.Trouble.None: if (!kept) Say("Nothing was recorded."); else if (m.Silent) Say("That recording is silent. Check that the microphone isn't muted.", true); else Say($"Recorded {Ui.Time(len - lag)}." + (over > 0.3 ? $" The last {Ui.Time(over, true)} is past the end of the video, so the picture is black there." : "")); break;
            case Recorder.Trouble.NoMic: MicAsk("No microphone was found. Plug one in and try again.", "Open sound settings", "ms-settings:sound"); break;
            case Recorder.Trouble.Missing: MicAsk($"{(S.MicName.Length > 0 ? S.MicName : "The chosen microphone")} isn't plugged in.", null, null); break;
            case Recorder.Trouble.Blocked: MicAsk("Windows is blocking the microphone. Allow desktop apps to use it, then try again.", "Open Windows settings", "ms-settings:privacy-microphone"); break;
            case Recorder.Trouble.Busy: Say("Another program is using that microphone. Close it and try again.", true); break;
            case Recorder.Trouble.Lost: Say("The microphone was disconnected." + part, true); break;
            case Recorder.Trouble.Disk: Say("The recording couldn't be saved to " + VoiceFolder + "." + part, true); break;
            default: Say("The microphone stopped working." + part, true); break;
        }
    }
    void MicAsk(string text, string? open, string? where)
    {
        var l = new List<(string, Action)>(); if (open is not null) l.Add((open, () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(where!) { UseShellExecute = true }); } catch (Exception e) { Say(e.Message, true); } })); l.Add(("Choose a microphone…", () => Ui.Popup(MicItems()))); l.Add(("Close", () => { })); Ask(text, [.. l]);
    }
    /// <summary>While recording, keys either stop it or wait, so nothing on the timeline changes by accident.</summary>
    bool MicKey(System.Windows.Input.Key k, bool ctrl)
    {
        if (!Recording) return false; if (ctrl && k == System.Windows.Input.Key.S) { StopRecording(); return false; } if (!ctrl && k is System.Windows.Input.Key.R or System.Windows.Input.Key.Escape or System.Windows.Input.Key.Space or System.Windows.Input.Key.K) StopRecording(); return k is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down);
    }

    // ------------------------------------------------------------ only View, or only Edit
    /// <summary>One setting names the tabs that are off. At least one of the three always stays. The tour shows them all. With only Capture on, View waits underneath and comes back when a clip is opened.</summary>
    bool Off(string tab) => _tour is null && S.HideTab.Split(',').Contains(tab); bool BothOff => Off("view") && Off("edit"); bool NoView => Off("view") && !BothOff; bool NoEdit => Off("edit");
    void InitModes()
    {
        foreach (var t in new[] { TabView, TabEdit, TabCap }) t.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.Popup(ModeItems()); }; BtnShowTab.Click += (_, _) => { if (S.HideTab.Contains(',')) Ui.Popup(ModeItems()); else SetModes(""); }; ApplyModes();
    }
    public static readonly (string id, string text)[] Modes = [("view", "View"), ("edit", "Edit"), ("capture", "Capture")];
    List<object> ModeItems()
    {
        var off = S.HideTab.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(); var l = new List<object>(); foreach (var (id, text) in Modes) { bool on = !off.Contains(id); l.Add(Ui.Item("", "Show " + text, null, () => SetModes(string.Join(",", on ? off.Append(id) : off.Where(o => o != id))), !on || off.Count < 2, on)); } return l;
    }
    void SetModes(string hide)
    {
        S.HideTab = hide; S.Save(); ApplyModes(); var gone = Modes.Where(m => Off(m.id)).Select(m => m.text).ToList(); Say(gone.Count == 0 ? "View, Edit and Capture are all on" : string.Join(" and ", gone) + (gone.Count == 1 ? " is off. The + button brings it back." : " are off. The + button brings them back."));
    }
    void ApplyModes()
    {
        var gone = Modes.Where(m => Off(m.id)).Select(m => m.text).ToList(); TabView.Visibility = Off("view") ? Visibility.Collapsed : Visibility.Visible; TabEdit.Visibility = Off("edit") ? Visibility.Collapsed : Visibility.Visible; TabCap.Visibility = Off("capture") ? Visibility.Collapsed : Visibility.Visible; BtnShowTab.Visibility = gone.Count > 0 ? Visibility.Visible : Visibility.Collapsed; BtnShowTab.Content = gone.Count == 1 ? "+ " + gone[0] : "+ Tabs"; BtnShowTab.ToolTip = gone.Count == 1 ? $"Turn the {gone[0]} tab back on" : "Choose which tabs to show";
        if (_capOn && Off("capture")) { LeaveQueue(); } else if (BothOff && !_queueOn) TabCap.IsChecked = true;
        if (!_queueOn && NoEdit && Editing) TabView.IsChecked = true; else if (!_queueOn && NoView && !Editing && !_final) ToEdit(); else if (_queueOn && NoEdit && Editing) SwitchUnder(false); else if (_queueOn && NoView && !Editing && !_final) SwitchUnder(true);
        TabBox.UpdateLayout(); MoveTab(false); if (Editing) { _tabSig = ""; BuildTabs(); }
    }
    /// <summary>Change what is underneath the Render Queue or Help page without leaving it.</summary>
    void SwitchUnder(bool edit) { var keep = _path; if (edit) _path = null; SwitchTab(edit); _path = keep; ViewStage.Visibility = EditStage.Visibility = Visibility.Hidden; }
    /// <summary>Send a tab that is switched off to the one that isn't. True if it did.</summary>
    bool Reroute()
    {
        if (TabView.IsChecked == true && NoView) { if (Editing) TabEdit.IsChecked = true; else { LeaveQueue(); ToEdit(); } return true; }
        if (TabEdit.IsChecked == true && NoEdit) { TabView.IsChecked = true; return true; } return false;
    }
    /// <summary>Ctrl+Tab goes round the tabs that are on.</summary>
    void NextTab() { var on = new[] { TabView, TabEdit, TabCap }.Where(t => t.Visibility == Visibility.Visible).ToList(); int i = on.IndexOf(_capOn ? TabCap : _queueOn ? TabCap : Editing ? TabEdit : TabView); on[(i + 1) % on.Count].IsChecked = true; }
    /// <summary>With View off, a clip that is opened goes to the timeline.</summary>
    void OpenInEdit(string path) { ToEdit(); if (Paths.IsVideo(path)) TakeIn(path); else AddToTimeline([path]); }
}
