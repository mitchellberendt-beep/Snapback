using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>The Edit tab.</summary>
public partial class MainWindow
{
    public EditEngine? Eng; Project _p = new(); History _h = new(); IntPtr _wA; DateTime _lastL; TextBlock _undoHint = new();
    string? CurrentEditPath => _p.Clips.Count > 0 && Eng is not null && _p.Clips[Math.Max(0, _p.IndexAt(Eng.Position))] is { Gap: false } c ? c.Path : null;

    void InitEdit()
    {
        void Up() { if (Eng is not null || _wA == 0) return; Eng = new EditEngine(EditA, _wA) { Master = S.Volume }; Eng.StateChanged += () => EditPlay.Content = Eng.Playing ? "\uE769" : "\uE768"; Eng.SetProject(_p); }
        EditA.Ready += h => { _wA = h; Up(); }; EditA.LeftDown += () => { Refocus(); if (Recording) { StopRecording(); return; } if (Eng?.CropTarget is null) Eng?.Toggle(); }; EditA.RightClick += () => Ui.Popup(EditMenu(Line.Selected, Eng?.Position ?? 0));
        Line.Bar = TimeScroll; Line.P = _p; Line.Scrub += Drag; Line.Peek += t => { if (Eng is null) return; if (Eng.Playing) Eng.Pause(); Eng.Rebuild(); Eng.Scrub(t, false); BuildProps(); };
        Line.Changing += () => { BuildProps(); Eng?.RefreshLook(); }; Line.Committed += () => { Commit(Line.Position); }; Line.SelectionChanged += () => { Strip.Selected = null; BuildProps(); }; Line.Menu += (o, t) => Ui.Popup(EditMenu(o, t)); Line.Dropped += (f, t, _) => AddToTimeline(f, t); Line.RangeChanged += RangeMoved;
        void Tool(string icon, string tip, Action a, Dock side = Dock.Left) { var b = new Button { Style = (Style)FindResource("Icon"), Content = icon, FontSize = 21, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center }; b.Click += (_, _) => a(); DockPanel.SetDock(b, side); EditTools.Children.Add(b); if (tip.StartsWith("Fit")) _tb["Fit"] = b; }
        void Word(string icon, string text, string tip, Action a, Dock side = Dock.Left) { var s = new StackPanel { Orientation = Orientation.Horizontal }; s.Children.Add(new TextBlock { Text = icon, FontFamily = Ui.Icons, FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }); s.Children.Add(new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }); var b = new Button { Style = (Style)FindResource("Flat"), Content = s, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center }; b.Click += (_, _) => a(); DockPanel.SetDock(b, side); EditTools.Children.Add(b); _tb[text] = b; }
        void Big(string icon, string text, string tip, Action a, string from, string to) { var b = new Button { Style = (Style)FindResource("Flat"), Content = Ui.Tool(icon, text, from, to, 36, 15), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(7, 5, 11, 5), Margin = new Thickness(2, 0, 2, 0) }; b.Click += (_, _) => a(); EditTools.Children.Add(b); _tb[text] = b; }
        void Mode(string id, string icon, string text, string tip, string from, string to) { var b = new ToggleButton { Style = (Style)FindResource("Flat"), Content = Ui.Tool(icon, text, from, to, 36, 15), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(7, 5, 11, 5), Margin = new Thickness(2, 0, 2, 0) }; b.Click += (_, _) => { ToggleTool(id); foreach (var (k, x) in _toolBtn) x.IsChecked = k == _tool; }; _toolBtn[id] = b; _tb[id] = b; EditTools.Children.Add(b); }
        void Rule(Dock side = Dock.Left) { var b = new Border { Width = 1, Height = 32, Background = Ui.R("Line"), Margin = new Thickness(7, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(b, side); EditTools.Children.Add(b); }
        Tool("\uE7A7", "Undo  (Ctrl+Z)", () => Undo(false)); Tool("\uE7A6", "Redo  (Ctrl+Y)", () => Undo(true)); Rule(); Big("\uE8B5", "Import", "Import music, sounds and videos  (Ctrl+I)", ImportDialog, "#7FA8FF", "#3A55D0"); MakeMic(); Rule(); Big("\uE8C6", "Split", "Split at the red line  (S)", Split, "#22C3E6", "#2B6BF0"); Big("\uE74D", "Delete", "Remove and close the gap  (Delete)", DeleteSel, "#FF7A6B", "#D92E5C"); Rule(); Mode("crop", "\uE7A8", "Crop", "Crop and zoom over the whole video, with keyframes  (C)", "#C77DFF", "#6A3DE8"); Mode("trans", "\uE8AB", "Transitions", "Crossfades, whips, flips and more  (X)", "#FF8A5B", "#E0336B"); Mode("fx", "\uE790", "Effects", "Exposure, blurs, glow and more  (E)", "#FFC24B", "#F0643B"); Rule(); Big("\uE9D9", "Waveforms", "Choose which tracks show a waveform. L, L switches them on and off", () => { }, "#3FDC97", "#128C7E");
        _loopBtn = new ToggleButton { Style = (Style)FindResource("Icon"), Content = "\uE8EE", FontSize = 21, ToolTip = "Loop the highlighted part. Drag across the sound on the timeline to highlight", VerticalAlignment = VerticalAlignment.Center }; _loopBtn.Click += (_, _) => LoopLit(LoopOn); EditTools.Children.Add(_loopBtn); _tb["Loop"] = _loopBtn;
        Word("\uE8B7", "Projects", "New, open, recent projects and save as", () => { }, Dock.Right); Word("\uE74E", "Save", "Save this project  (Ctrl+S)", SaveFile, Dock.Right); Rule(Dock.Right); Tool("\uE9A6", "Fit everything on screen", () => Line.Fit(), Dock.Right); Tool("\uE8A3", "Zoom in  (mouse wheel)", () => ZoomLine(1.5), Dock.Right); Tool("\uE71F", "Zoom out  (mouse wheel)", () => ZoomLine(1 / 1.5), Dock.Right); MakeViewBtn();
        EditTools.SizeChanged += (_, _) => Squeeze(); BuildRender(); InitTools(); InitQuick(); ApplyWaves(false); _h.Reset(_p); BuildHeads(); BuildProps();
    }

    /// <summary>In a smaller window the plainer buttons keep only their icon, so nothing falls off the end. Their names are in the tooltips.</summary>
    void Squeeze()
    {
        double w = EditTools.ActualWidth; if (w < 10) return; int lvl = w > 1500 ? 0 : w > 1130 ? 1 : 2; foreach (var ru in EditTools.Children.OfType<Border>()) if (ru.Width == 1) ru.Margin = new Thickness(w < 900 ? 2 : 7, 0, w < 900 ? 2 : 7, 0); foreach (var b in EditTools.Children.OfType<ButtonBase>()) { if (b == _viewBtn || b.Content is not StackPanel { Children.Count: 2 } s) continue; bool main = b is ToggleButton || _tb.GetValueOrDefault("Import") == b; s.Children[1].Visibility = lvl == 0 || lvl == 1 && main ? Visibility.Visible : Visibility.Collapsed; }
        if (_viewBtn?.Content is StackPanel { Children.Count: 2 } v) v.Children[1].Visibility = w > 900 && (lvl == 0 || !Normal) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------ YouTube / TikTok
    readonly TextBlock _hint = new() { FontSize = 11.5, Margin = new Thickness(2, 0, 0, 7) };
    const string YtA = "#FF5A4F", YtB = "#D3123E", TtA = "#25D9E8", TtB = "#F0336B";
    static StackPanel Stack(string icon, string title, string sub, string a, string b, double size)
    {
        var s = new StackPanel(); var i = Ui.Badge(icon, a, b, size); i.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(i); s.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
        if (sub.Length > 0) s.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = Ui.R("Dim"), HorizontalAlignment = HorizontalAlignment.Center }); return s;
    }
    void SetVertical(bool on) { if (_p.Vertical == on) { BuildProps(); return; } _p.Vertical = on; Commit(); Say(on ? "Showing it as a TikTok / Short" : "Showing it as a YouTube video"); }
    void BuildRender()
    {
        var h = Ui.Text("Render", false, 15); h.FontWeight = FontWeights.SemiBold; RenderBox.Children.Add(h); _hint.Foreground = Ui.R("Dim"); RenderBox.Children.Add(_hint);
        Button B(object content, string tip, string preset) { var b = new Button { Style = (Style)FindResource("Flat"), Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), Content = content, ToolTip = tip, Padding = new Thickness(6, 8, 6, 7), Margin = new Thickness(2) }; b.Click += (_, _) => Render(preset); return b; }
        var g = new UniformGrid { Columns = 2 }; g.Children.Add(B(Ui.Tool("\uE768", "YouTube", YtA, YtB, 26, 14), "MP4 at the clip's full size and frame rate, high quality", "youtube")); g.Children.Add(B(Ui.Tool("\uE8EA", "TikTok", TtA, TtB, 26, 14), "1080×1920 MP4 using your TikTok framing, kept small enough for the phone app", "tiktok")); RenderBox.Children.Add(g);
        var both = B(new TextBlock { Text = "Render both", FontSize = 14.5, FontWeight = FontWeights.SemiBold }, "One YouTube file and one TikTok file, named to match", "both"); both.Background = Ui.R("PrimaryG"); RenderBox.Children.Add(both);
        var snd = B(Ui.Tool("\uE8D6", "Audio only (MP3)", "#F7B955", "#E0653A", 24, 13.5), "The sound of your edit as an MP3, with no video", "audio"); RenderBox.Children.Add(snd); var more = new Button { Style = (Style)FindResource("Flat"), Content = "More formats…", FontSize = 12, Foreground = Ui.R("Dim"), Margin = new Thickness(2, 1, 2, 0), Padding = new Thickness(6, 3, 6, 3) }; more.Click += (_, _) => ExportEdit(); var dc = new Button { Style = (Style)FindResource("Flat"), Content = Ui.Tool("\uE8F2", "Copy for Discord", "#7C8CFF", "#4A55D8", 22, 12.5), Background = Ui.R("Raised"), Margin = new Thickness(2, 4, 2, 2), Padding = new Thickness(8, 5, 8, 5), ToolTip = "Make a small version and copy it, ready to paste" }; dc.Click += (_, _) => DiscordEdit(); RenderBox.Children.Add(dc); RenderBox.Children.Add(more);
    }
    void RenderHint() { _hint.Foreground = Lit ? Ui.B("#F2C14E") : Ui.R("Dim"); _hint.Text = Line.Range is { } r ? $"Highlighted part only, {Ui.Time(r.b - r.a, true)}" : _p.Clips.Count + _p.Audio.Count == 0 ? "Nothing on the timeline yet" : $"Whole timeline, {Ui.Time(_p.Length - _p.ContentStart, true)}"; }
    void Render(string preset) { StopRecording(); if (_p.Clips.Count == 0 && (preset != "audio" || _p.Audio.Count == 0)) { Say("Add a clip to the timeline first."); return; } Eng?.Pause(); AskRender(_p, Line.Range, preset); }
    ToggleButton _loopBtn = null!; bool LoopOn => _loopBtn.IsChecked == true;
    void ZoomLine(double f) { double c = Line.Position; Line.Pps = Math.Clamp(Line.Pps * f, 0.02, 2400); Line.Scroll = Math.Max(0, c * Line.Pps - Line.ActualWidth / 2); Line.Refresh(); }
    void TimeScroll_Scroll(object s, ScrollEventArgs e) { Line.Scroll = e.NewValue; Line.InvalidateVisual(); Line.SetPosition(Line.Position, false); }

    void SwitchTab(bool edit)
    {
        if (edit == Editing) return; StopRecording(); _files.EndPeek(); if (_full) FullScreen(false); if (_mini) Mini(false); Editing = edit;
        ViewStage.Visibility = edit ? Visibility.Hidden : Visibility.Visible; EditStage.Visibility = edit ? Visibility.Visible : Visibility.Hidden; EditBox.Visibility = EditSplit.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;
        EditRow.Height = new GridLength(0); EditRow.MinHeight = edit ? 130 : 0; Side(); Spread();
        MoveTab(true); if (edit) { Motion.In(EditBox, 0, 18, 170); Motion.In(Props, 14, 0, 170); } else Motion.In(ViewBar, 0, 12, 170);
        if (edit) { _v?.Pause(true); EnterEdit(); ShowName(); Title = "Snapback"; } else { Eng?.Pause(); SaveProject(); UpdateClip(); UpdatePlay(); }
    }
    /// <summary>The clip being watched goes on the timeline, unless that would throw away unfinished work.</summary>
    void EnterEdit()
    {
        HideAsk(); if (_path is not { } path || !Paths.IsVideo(path)) { if (_p.Clips.Count == 0 && Project.Recent(1) is [{ } r]) Ask($"Carry on with your last edit, \"{r.p.Name}\"?", ("Open it", () => LoadProject(r.p)), ("Open recent project…", () => Ui.Popup(RecentItems()))); return; }
        TakeIn(path);
    }
    void TakeIn(string path)
    {
        HideAsk(); if (_p.Clips.Any(c => c.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        if (_p.Clips.Count == 0 || !_p.Edited) { StartWith(path); return; }
        var n = Path.GetFileNameWithoutExtension(path); Ask($"You have an edit in progress. What about \"{n}\"?", ("Start a new edit with it", () => StartWith(path)), ("Add it to the end", () => AddToTimeline([path], _p.Length)), ("Leave it", () => { }));
    }
    async void StartWith(string path)
    {
        try { var c = await Project.NewClip(path); var on = _on.ToList(); var vol = _vol.ToList(); double at = _path == path && _v is not null ? Math.Min(_v.Time, c.Length) : 0; LoadProject(new Project { Name = Path.GetFileNameWithoutExtension(path), Clips = [c], TrackOn = on, TrackVol = vol }); Line.Fit(); Eng?.Seek(at); Line.SetPosition(at, true); }
        catch (Exception e) { Say(e.Message, true); }
    }
    void LoadProject(Project p)
    {
        if (!MakeRoom(p)) return; if (_tool.Length > 0) SetTool(""); SaveProject(); _hold = false; _p = p; while (_p.TrackOn.Count < 8) _p.TrackOn.Add(false); while (_p.TrackVol.Count < 8) _p.TrackVol.Add(1); Line.Selected = null; Line.Range = null; if (Eng is not null) Eng.LoopRange = null; _h.Reset(p); Apply(0); Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Line.Fit()); _onDisk = p.File is null ? "" : Content(p); ShowName();
        var gone = p.Clips.Where(c => !c.Gap).Select(c => c.Path).Concat(p.Audio.Select(a => a.Path)).Distinct().Count(f => !File.Exists(f)); if (gone > 0) Say($"{gone} file{(gone == 1 ? " in this edit has" : "s in this edit have")} been moved or deleted.", true);
    }
    bool _carryOn;
    /// <summary>Dragging the red line holds playback still. Let go and it carries on from there if it was playing, or stays paused if it was paused.</summary>
    void Drag(double t, bool done)
    {
        if (Eng is null) return; StopRecording(); if (!done && Eng.Playing) { Eng.Pause(); _carryOn = true; } Eng.Scrub(t, done); if (!done || !_carryOn) return; _carryOn = false; if (t < _p.Length - 0.05) Eng.Play();
    }
    void NewProject() { ToEdit(); LoadProject(new Project()); HideAsk(); }
    bool _hold; void SaveProject() { if (_p.Edited && !_hold) _p.Save(); ShowName(); }
    void Ask(string text, params (string t, Action a)[] opts) { AskText.Text = text; AskBtns.Children.Clear(); foreach (var (t, a) in opts) AskBtns.Children.Add(Ui.Btn(t, () => { HideAsk(); a(); })); AskBar.Visibility = Visibility.Visible; Motion.In(AskBtns, 10, 0); } void HideAsk() => AskBar.Visibility = Visibility.Collapsed;

    /// <summary>Show the current project everywhere after something changed.</summary>
    void Apply(double pos) { Line.P = _p; Line.Refresh(); if (Eng is not null) { if (Eng.P != _p) Eng.SetProject(_p); else Eng.Rebuild(); Eng.Scrub(Math.Min(pos, _p.Length), true); Line.SetPosition(Eng.Position, false); } BuildHeads(); BuildProps(); if (KeysOpen) { BindStrip(); BuildCropBar(); } }
    void Commit(double? pos = null) { StopRecording(); foreach (var k in new[] { "touch", "propc", "evolc" }) if (_soon.TryGetValue(k, out var st)) st.Stop(); _p.Tidy(); if (Line.Selected is Clip s && !_p.Clips.Contains(s)) Line.Selected = null; if (Line.Selected is TransSel ts && (ts.B.Over <= 0 || !_p.Clips.Contains(ts.B))) Line.Selected = null; if (CropOf is Clip cc && !_p.Clips.Contains(cc)) SetTool(""); _p.Edited = true; _hold = false; _h.Commit(_p); Apply(pos ?? Eng?.Position ?? 0); Soon("save", SaveProject, 900); }
    /// <summary>Slider and crop changes reach the undo history a moment later. Write them now, so the next step stands on its own.</summary>
    void Settle() { StopRecording(); bool any = false; foreach (var k in new[] { "touch", "propc", "evolc" }) if (_soon.TryGetValue(k, out var t) && t.IsEnabled) { t.Stop(); any = true; } if (any) { _h.Commit(_p); SaveProject(); } }
    void Undo(bool redo) { if (Recording) { StopRecording(); return; } Settle(); if (Eng?.StopAt is not null && Eng.Playing) Eng.Pause(); double at = Eng?.Position ?? 0; if ((redo ? _h.Redo() : _h.Undo()) is not { } p) { Say(redo ? "Nothing to redo" : "Nothing to undo"); return; } var was = CropOf; int wi = was is Clip wc ? _p.Clips.IndexOf(wc) : -1; (p.File, p.Id, p.Name) = (_p.File, _p.Id, _p.Name); _p = p; _hold = false; Line.Selected = null; Apply(at); Rebind(was, wi); Soon("save", SaveProject, 900); }
    void ProjectMoved(string from, string to) { bool un = Unsaved; RepathFiles(from, to); Respot(from, to); Line.Forget(from); if (_p.Repath(from, to)) { _h.Reset(_p); Line.Refresh(); Eng?.Rebuild(); if (!un && _p.File is not null) _onDisk = Content(_p); SaveProject(); } ParkedMoved(from, to); foreach (var r in Project.Recent(50)) if (r.p.Id != _p.Id && r.p.Repath(from, to)) r.p.Save(); }

    double _lastPos = -1; string _editT = "";
    void EditFrame() { if (Eng is null) return; Eng.Tick(); MicFrame(); if (Eng.Position != _lastPos) { _lastPos = Eng.Position; Line.SetPosition(_lastPos, Eng.Playing); if (KeysOpen) { Strip.Position = _lastPos; if (Eng.Playing) Strip.Follow(); Strip.InvalidateVisual(); if (Strip.Selected is { } sk && Math.Abs(sk.T - KeyNow) > 0.6 / KeyFps) Strip.Selected = null; if (!Eng.Playing) BuildCropBar(); foreach (var f in _follow) f(); } } var t = Ui.Time(_lastPos, true) + " / " + Ui.Time(_p.Length, true); if (t != _editT) EditTime.Text = _editT = t; }

    // ------------------------------------------------------------ changing the timeline
    async void AddToTimeline(string[] files, double? at = null)
    {
        HideAsk(); bool first = _p.Clips.Count == 0; double pos = at ?? _p.Length, keep = at ?? (first ? 0 : files.Any(Paths.IsVideo) ? _p.Length : Eng?.Position ?? 0), apos = at ?? Eng?.Position ?? 0; int added = 0;
        foreach (var f in files.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
            try
            {
                if (Paths.IsVideo(f)) { var c = await Project.NewClip(f); int i = _p.SplitAt(pos); _p.InsertFilling(i, c); pos = _p.StartOf(i) + c.Length; if (first && added == 0 && _p.Name == "Untitled") { _p.Name = Path.GetFileNameWithoutExtension(f); ShowName(); } added++; }
                else if (Paths.IsAudio(f)) { var a = await Project.NewAudio(f, apos); _p.Audio.Add(a); UsedSound(f); Line.Selected = a; apos = a.End; added++; }
            }
            catch (Exception e) { Say(Path.GetFileName(f) + ": " + e.Message, true); }
        if (added == 0) { Say("Those files aren't video or audio.", true); return; } while (_p.TrackOn.Count < 8) { _p.TrackOn.Add(false); } while (_p.TrackVol.Count < 8) _p.TrackVol.Add(1); Commit(Math.Min(keep, _p.Length)); if (first) Line.Fit();
    }
    /// <summary>Music and sounds go in at the red line. Videos go after the last clip.</summary>
    void ImportDialog()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Import", InitialDirectory = Directory.Exists(S.AudioFolder) ? S.AudioFolder : "", Filter = "Music, sounds and videos|" + Paths.Kinds(true, true) + "|Music and sounds|" + Paths.Kinds(true, false) + "|Videos|" + Paths.Kinds(false, true), Multiselect = true };
        if (d.ShowDialog((Window?)_tour ?? this) == true) AddToTimeline(d.FileNames);
    }
    void UsedSound(string f) { S.SoundsUsed.RemoveAll(x => x.Equals(f, StringComparison.OrdinalIgnoreCase)); S.SoundsUsed.Insert(0, f); if (S.SoundsUsed.Count > 8) S.SoundsUsed.RemoveRange(8, S.SoundsUsed.Count - 8); S.Save(); }
    void Split()
    {
        if (Eng is null) return; double t = Eng.Position;
        if (Line.Selected is AudioClip a && t > a.Start + 0.02 && t < a.End - 0.02) { var b = a.Copy(); double cut = a.In + (t - a.Start); a.Out = cut; a.FadeOut = 0; b.In = cut; b.Start = t; b.FadeIn = 0; _p.Audio.Add(b); Line.Selected = b; Commit(t); return; }
        if (_p.Clips.Count > 0 && _p.Clips[_p.IndexAt(t)].Gap) { Say("There's nothing to split in the blank space."); return; }
        int n = _p.Clips.Count, i = _p.SplitAt(t); if (_p.Clips.Count == n) { Say("Move the red line to where you want the cut."); return; } Line.Selected = _p.Clips[i]; Commit(t);
    }
    void DeleteSel()
    {
        if (KeysOpen && Strip.Selected is not null) { DeleteKey(); return; } if (Line.Selected is Marker mk) { DropMarker(mk); return; } if (Line.Selected is TransSel tr) { RemoveTrans(tr.B); return; }
        if (Lit && (Line.Selected is null || Line.Selected is Clip)) { CutRange(); return; } if (Line.Selected is Clip c) { double at = _p.StartOf(_p.Clips.IndexOf(c)); double pos = Eng?.Position ?? 0, len = c.Length; _p.Remove(c); Line.Selected = null; Commit(pos <= at ? pos : pos >= at + len ? pos - len : at); }
        else if (Line.Selected is AudioClip a) { _p.Audio.Remove(a); Line.Selected = null; Commit(); } else Say("Click a clip first, then delete it.");
    }
    void CutRange() { if (Line.Range is not { } r) return; _p.CutOut(r.a, r.b); Light(null); Line.Selected = null; Commit(r.a); }
    void KeepRange() { if (Line.Range is not { } r) return; var s = _p.Slice(r.a, r.b); _p.Clips = s.Clips; _p.Audio = s.Audio; _p.Crop = s.Crop; _p.Fx = s.Fx; _p.Markers = s.Markers; Light(null); Line.Selected = null; Commit(0); }
    void TrimTo(bool start) { if (Eng is null || _p.Clips.Count == 0) return; double t = Eng.Position; if (Line.Selected is AudioClip a) { if (t <= a.Start || t >= a.End) return; if (start) { a.In += t - a.Start; a.Start = t; } else a.Out = a.In + (t - a.Start); Commit(t); return; } int i = _p.IndexAt(t); double s = _p.StartOf(i), e = s + _p.Clips[i].Length; if (_p.Clips[i].Gap) return; if (start) { _p.Blank(s, t); Commit(t); } else { _p.Blank(t, e); Commit(Math.Max(0, t - 0.01)); } }
    void CloseGaps() { double at = Eng?.Position ?? 0, t = 0, less = 0; foreach (var c in _p.Clips) { if (c.Gap && t < at) less += Math.Min(c.Length, at - t); t += c.Length; } for (int i = _p.Clips.Count - 1; i >= 0; i--) if (_p.Clips[i].Gap) { double a = _p.StartOf(i), n = _p.Clips[i].Length; _p.Clips.RemoveAt(i); _p.Ripple(a, -n); } Line.Selected = null; Commit(at - less); }
    void Freeze() { if (Eng is null || _p.Clips.Count == 0) return; double t = Eng.Position; int k = _p.IndexAt(t); var src = _p.Clips[k]; if (src.Freeze > 0) { Say("Move the red line onto a moving clip first."); return; } double at = src.Snap(src.ToSource(t - _p.StartOf(k))); int i = _p.SplitAt(t); var f = src.Copy(); f.In = Math.Min(at, src.SrcDuration - 1 / src.Fps); f.Out = f.In; f.Speed = 1; f.Freeze = 1.5; f.FadeIn = f.FadeOut = f.ShowIn = f.ShowOut = 0; f.Over = 0; if (src.Crop.Count > 0) f.Crop = [new CropKey { T = f.In, Box = CropKey.At(src.Crop, at) }]; foreach (var x in f.Fx) { (x.A, x.B) = x.At(at); x.Keys.Clear(); } _p.Clips.Insert(i, f); Line.Selected = f; Commit(t); }
    void MarkEdit(bool start) { if (Eng is null || _p.Length <= 0) return; double t = Eng.Position, a = Line.Range?.a ?? 0, b = Line.Range?.b ?? _p.Length; if (start) a = t; else b = t; if (b - a < 0.02) { if (start) b = _p.Length; else a = 0; } Line.Mark((a, b)); }

    bool EditKey(Key k, bool ctrl)
    {
        if (MicKey(k, ctrl)) return true;
        if (ctrl) { switch (k) { case Key.Z: Undo(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); return true; case Key.Y: Undo(true); return true; case Key.N: NewProject(); return true; case Key.A: LightAll(); return true; case Key.C: CopyLit(); return true; case Key.X: if (CopyLit()) DeleteSel(); return true; case Key.V: PasteLit(); return true; case Key.O: OpenFileDialog(); return true; case Key.I: ImportDialog(); return true; case Key.S: if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) SaveFileAs(); else SaveFile(); return true; } return false; }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) switch (k) { case Key.Left: JumpMarker(-1); return true; case Key.Right: JumpMarker(1); return true; case Key.Delete or Key.Back when Lit: BlankLit(); return true; case Key.M: Mute(); return true; case >= Key.D1 and <= Key.D8: ToggleLane(k - Key.D1); return true; }
        switch (k)
        {
            case Key.M: AddMarker(); return true; case Key.R: ToggleRecord(); return true; case Key.S: if (Lit) OwnClip(); else Split(); return true; case Key.C: ToggleTool("crop"); return true; case Key.X: ToggleTool("trans"); return true; case Key.E: ToggleTool("fx"); return true; case Key.A when KeysOpen: AddKey(); return true; case Key.Escape when _tool.Length > 0: SetTool(""); return true; case Key.V: SetVertical(!_p.Vertical); return true; case Key.Delete or Key.Back: DeleteSel(); return true; case Key.L: if ((DateTime.Now - _lastL).TotalMilliseconds < 450) { ToggleWaves(); _lastL = default; } else _lastL = DateTime.Now; return true;
            case Key.I: MarkEdit(true); return true; case Key.O: MarkEdit(false); return true; case Key.Left: Eng?.Step(-1); return true; case Key.Right: Eng?.Step(1); return true; case Key.Home: Eng?.Seek(0); return true; case Key.End: Eng?.Seek(_p.Length); return true; case Key.OemOpenBrackets: TrimTo(true); return true; case Key.OemCloseBrackets: TrimTo(false); return true;
            case Key.Escape: Line.Selected = null; Light(null); return true; case >= Key.D1 and <= Key.D9: GoMarker(k - Key.D1); return true; case >= Key.NumPad1 and <= Key.NumPad9: GoMarker(k - Key.NumPad1); return true;
        }
        return false;
    }
    List<object> EditMenu(object? o, double t)
    {
        if (Line.Range is { } lit && t >= lit.a && t <= lit.b && (o is null || o is Clip || o is AudioClip)) return LitMenu();
        bool gap = o is Clip { Gap: true }; var c = gap ? null : o as Clip; var a = o as AudioClip; bool any = _p.Clips.Count > 0; var l = new List<object>();
        IEnumerable<object> Kinds(int i) => Trans.All.Select(t => (object)Ui.Item(t.Icon, t.Name + (t.Sound.Length > 0 ? "   ♪" : ""), null, () => AddTrans(t.Id, i), true, _p.Clips[i].Over > 0 && _p.Clips[i].Trans == t.Id));
        if (o is Marker mm) return MarkerMenu(mm); if (o is TransSel ts) { int i = _p.Clips.IndexOf(ts.B); return [Ui.Sub("\uE8AB", "Change to", Kinds(i)), Ui.Item("\uE768", "Play it", null, () => SampleCut(i)), Ui.Item("\uE713", "Length and sound…", "X", () => { Line.Selected = o; SetTool("trans"); }), Ui.Item("\uE74D", "Remove transition", "Del", () => RemoveTrans(ts.B))]; }
        if (o is Fx ov) return [Ui.Item("\uE790", "Edit " + FxDef.Of(ov.Type)!.Name, null, () => { Line.Selected = null; _fxAll = true; _fxOne = ov.Type; _fx = ov.Keys.Count > 0 ? ov : null; if (_tool == "fx") BuildProps(); else SetTool("fx"); }), Ui.Item(ov.On ? "\uED1A" : "\uE7B3", ov.On ? "Switch off" : "Switch on", null, () => { ov.On = !ov.On; Commit(); }), new Separator(), Ui.Item("\uE74D", "Remove " + FxDef.Of(ov.Type)!.Name, null, () => { _p.Fx.Remove(ov); Commit(); })];
        if (o is FxKey ok) return [Ui.Item("\uE74D", "Remove this key", "Del", () => { var f = _p.Fx.Find(x => x.Keys.Contains(ok)); if (f is null) return; if (f.Keys.Count == 1) (f.A, f.B) = (ok.A, ok.B); f.Keys.Remove(ok); Strip.Selected = null; Line.Selected = null; Commit(); }), new Separator(), .. Enum.GetValues<Ease>().Select(e => (object)Ui.Item("", CropKey.Name(e), null, () => { ok.Ease = e; Commit(); }, true, ok.Ease == e))];
        if (o is Project or CropKey) return [Ui.Item("\uE7A8", "Crop the whole video", "C", () => OpenCrop(null)), Ui.Item("\uE790", "Effects on the whole video", "E", () => { Line.Selected = null; _fxAll = true; SetTool("fx"); }), new Separator(), Ui.Item("\uE74D", "Remove this key", "Del", () => { Strip.Selected = (CropKey)o; Eng!.CropTarget ??= _p; DeleteKey(); if (_tool != "crop") Eng.CropTarget = null; }, o is CropKey), Ui.Item("\uE74D", "Remove the whole-video crop", null, () => { _p.Crop.Clear(); Commit(); }, _p.Crop.Count > 0), Ui.Item("\uE74D", "Remove the whole-video effects", null, () => { _p.Fx.Clear(); Commit(); }, _p.Fx.Count > 0)]; if (gap) { l.Add(Ui.Item("\uE74D", "Close this gap", "Del", DeleteSel)); o = null; } if (_p.HasGaps) { l.Add(Ui.Item("\uE8C6", "Close all gaps", null, CloseGaps)); l.Add(new Separator()); }
        l.AddRange(new object[] { Ui.Item("\uE8C6", "Split at the red line", "S", Split, any), Ui.Item("\uE76B", "Trim start to the red line", "[", () => TrimTo(true), any), Ui.Item("\uE76C", "Trim end to the red line", "]", () => TrimTo(false), any), Ui.Item("\uE74D", "Delete and close the gap", "Del", DeleteSel, o is not null || Line.Range is not null), new Separator() });
        if (c is not null)
        {
            l.Add(Ui.Item("\uE7A8", "Crop this clip…", null, () => OpenCrop(c))); l.Add(Ui.Item("\uE790", "Effects on this clip…", "E", () => { _fxAll = false; SetTool("fx"); })); int ci = _p.Clips.IndexOf(c); if (ci > 0 && !_p.Clips[ci - 1].Gap) l.Add(Ui.Sub("\uE8AB", "Transition at its start", Kinds(ci))); if (ci + 1 < _p.Clips.Count && !_p.Clips[ci + 1].Gap) l.Add(Ui.Sub("\uE8AB", "Transition at its end", Kinds(ci + 1))); l.Add(new Separator());
            l.Add(Ui.Sub("\uEC4A", "Speed", new[] { 0.25, 0.5, 0.75, 1, 1.5, 2, 4 }.Select(s => (object)Ui.Item("", $"{s:0.##}×", null, () => { c.Speed = s; Commit(); }, c.Freeze == 0, c.Speed == s)))); l.Add(Ui.Sub("\uE8A3", "Punch-in zoom", new[] { 1, 1.25, 1.5, 2, 3 }.Select(z => (object)Ui.Item("", z == 1 ? "Off" : $"{z:0.##}×", null, () => { c.Crop.Clear(); c.Zoom = z; Commit(); }, true, c.Crop.Count == 0 && Math.Abs(c.Zoom - z) < 0.01)))); l.Add(Ui.Item("\uE722", "Add freeze frame here", null, Freeze, c.Freeze == 0));
            l.Add(Ui.Item("\uE8C8", "Duplicate", null, () => { var d = c.Copy(); d.Over = 0; int at = _p.Clips.IndexOf(c) + 1; if (at < _p.Clips.Count) _p.Clips[at].Over = 0; _p.Clips.Insert(at, d); Line.Selected = d; Commit(); })); l.Add(Ui.Item("\uE7A7", "Reset this clip's effects", null, () => { c.Speed = 1; c.Zoom = 1; c.ZoomX = c.ZoomY = c.Pan = 0.5; c.Volume = 1; c.FadeIn = c.FadeOut = 0; c.Opacity = 1; c.ShowIn = c.ShowOut = 0; c.Crop.Clear(); c.Fx.Clear(); Commit(); }));
        }
        if (a is not null) l.Add(Ui.Item("\uE8C8", "Duplicate", null, () => { var d = a.Copy(); d.Start = a.End; _p.Audio.Add(d); Line.Selected = d; Commit(); }));
        if (c is not null) { double lim = Math.Min(0.5, c.Length / 3); l.Add(Ui.Item("\uE995", c.ShowIn > 0 ? "Remove picture fade in" : "Fade picture in from black", null, () => { c.ShowIn = c.ShowIn > 0 ? 0 : lim; Commit(); })); l.Add(Ui.Item("\uE992", c.ShowOut > 0 ? "Remove picture fade out" : "Fade picture out to black", null, () => { c.ShowOut = c.ShowOut > 0 ? 0 : lim; Commit(); })); }
        if (o is not null) { double fi = c?.FadeIn ?? a!.FadeIn, fo = c?.FadeOut ?? a!.FadeOut, len = c?.Length ?? a!.Length; l.Add(Ui.Item("\uE995", c is null ? fi > 0 ? "Remove fade in" : "Fade in" : fi > 0 ? "Remove sound fade in" : "Fade sound in", null, () => { double v = fi > 0 ? 0 : Math.Min(0.5, len / 3); if (c is not null) c.FadeIn = v; else a!.FadeIn = v; Commit(); })); l.Add(Ui.Item("\uE992", c is null ? fo > 0 ? "Remove fade out" : "Fade out" : fo > 0 ? "Remove sound fade out" : "Fade sound out", null, () => { double v = fo > 0 ? 0 : Math.Min(0.5, len / 3); if (c is not null) c.FadeOut = v; else a!.FadeOut = v; Commit(); })); l.Add(Ui.Item("\uE8DA", "Show file in File Explorer", null, () => Reveal(c?.Path ?? a!.Path))); l.Add(new Separator()); }
        l.Add(Ui.Item("\uE7A8", "Highlight from the red line", "I", () => MarkEdit(true), any)); l.Add(Ui.Item("\uE7A8", "Highlight up to the red line", "O", () => MarkEdit(false), any)); if (c is not null) l.Add(Ui.Item("\uE8B3", "Highlight this clip", null, () => { double s = _p.StartOf(_p.Clips.IndexOf(c)); Line.Selected = null; Light((s, s + c.Length)); })); l.Add(Ui.Item("\uE8B3", "Highlight everything", "Ctrl+A", LightAll, any)); l.Add(Ui.Item("\uE77F", "Paste at the red line", "Ctrl+V", PasteLit, _held.Count > 0));
        l.Add(Ui.Sub("\uE74E", Line.Range is not null ? "Save highlighted part as" : c is not null ? "Save this clip as" : "Save timeline as", [Ui.Item("\uE8D6", "Audio only (MP3)", null, () => QuickEdit(Kind.Mp3, o)), Ui.Item("\uE767", "Soundboard MP3", null, () => QuickEdit(Kind.Soundboard, o)), Ui.Item("\uE8BD", "Discord clip", null, () => QuickEdit(Kind.Discord, o), any), Ui.Item("\uE8B9", "GIF", null, () => QuickEdit(Kind.Gif, o), any), new Separator(), Ui.Item("\uEDE1", "More formats…", "Ctrl+E", ExportEdit)]));
        l.Add(new Separator()); l.Add(Ui.Item("\uE7C1", "Marker here", "M", AddMarker, any)); l.Add(Ui.Sub("\uE9D9", "Waveforms", WaveItems())); l.Add(Ui.Item("\uE8B5", "Import…", "Ctrl+I", ImportDialog)); l.Add(Ui.Item("\uE720", Recording ? "Stop recording" : "Record your voice", "R", ToggleRecord)); l.Add(Ui.Item("\uE7A7", "Undo", "Ctrl+Z", () => Undo(false), _h.CanUndo)); l.Add(Ui.Item("\uE7A6", "Redo", "Ctrl+Y", () => Undo(true), _h.CanRedo)); return l;
    }
    void QuickEdit(Kind k, object? o) { (double, double)? r = Line.Range; if (r is null && o is Clip c) { double s = _p.StartOf(_p.Clips.IndexOf(c)); r = (s, s + c.Length); } StartExport(_p, new ExportOptions { Kind = k, Name = _p.Name, Range = r, DiscordMB = S.DiscordMB }); }
    void ExportEdit() { StopRecording(); if (_p.Clips.Count == 0 && _p.Audio.Count == 0) { Say("Add a clip to the timeline first."); return; } Eng?.Pause(); AskRender(_p, Line.Range, _p.Vertical ? "tiktok" : "youtube"); }

    // ------------------------------------------------------------ track headers and clip settings
    void ToggleLane(int i) { if (i >= _p.TrackOn.Count) return; Project.Toggle(_p.TrackOn, i); Commit(); }
    /// <summary>A name for each thing laid over the whole video, with an eye to switch it off.</summary>
    void OverHeads()
    {
        var l = Line.Overs; if (l.Count == 0) return; Heads.Children.Add(new Border { Height = 1 }); foreach (var f in l)
        {
            var def = f is null ? null : FxDef.Of(f.Type); bool on = f is null ? !_p.NoCrop : f.On && !_p.NoFx; var d = new DockPanel { Height = Timeline.OverRow, ToolTip = "On the whole video" }; var eye = new Button { Style = (Style)FindResource("Icon"), Content = on ? "\uE7B3" : "\uED1A", FontSize = 12, Padding = new Thickness(5, 1, 5, 1), MinHeight = 0, Margin = new Thickness(0, 0, 8, 0), ToolTip = on ? "Switch off" : "Switch on", Opacity = on ? 0.9 : 0.55 };
            eye.Click += (_, _) => { if (f is null) { Bypass(_p.NoFx, !_p.NoCrop); return; } if (_p.NoFx) { _p.NoFx = false; f.On = true; } else f.On = !f.On; Commit(); }; DockPanel.SetDock(eye, Dock.Right); d.Children.Add(eye);
            d.Children.Add(new TextBlock { Text = def?.Name ?? "Crop", Foreground = f is null ? Ui.B("#B9A8FF") : Ui.B(def!.From), Opacity = on ? 1 : 0.5, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }); Heads.Children.Add(d);
        }
        Heads.Children.Add(new Border { Height = 2 });
    }
    void BuildHeads()
    {
        Heads.Children.Clear(); Heads.Children.Add(new Border { Height = Timeline.RulerH, Child = Switches() }); OverHeads(); var vd = new DockPanel { Height = Timeline.VideoH }; var vs = new Slider { Style = (Style)FindResource("Thin"), Width = 62, Maximum = 1, Value = _p.VideoOpacity, ToolTip = "Video opacity. Double-click to reset", Margin = new Thickness(0, 0, 8, 0) }; vs.ValueChanged += (_, e) => { _p.VideoOpacity = e.NewValue > 0.97 ? 1 : e.NewValue; Eng?.RefreshLook(); Line.InvalidateVisual(); Soon("evolc", () => { _p.Edited = true; _h.Commit(_p); SaveProject(); }, 500); }; vs.MouseDoubleClick += (_, _) => vs.Value = 1; DockPanel.SetDock(vs, Dock.Right); vd.Children.Add(vs); vd.Children.Add(new TextBlock { Text = "Video", Foreground = Ui.R("Dim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) }); Heads.Children.Add(vd); int have = _p.Clips.Count > 0 ? _p.Clips.Max(c => c.Tracks) : 0; var fp = _p.Clips.Find(c => !c.Gap)?.Path; var rec = fp is not null && File.Exists(fp) ? Library.I.Get(fp) : null;
        while (_p.TrackOn.Count < Line.Lanes) _p.TrackOn.Add(false); while (_p.TrackVol.Count < Line.Lanes) _p.TrackVol.Add(1);
        for (int k = 0; k < Line.Lanes; k++)
        {
            int i = k; var d = new DockPanel { Height = Line.LaneH(i), LastChildFill = true }; var b = TrackButton(i, LabelFor(rec, i), _p.TrackOn[i] && i < have, i < have, () => ToggleLane(i)); if (i < have) b.ToolTip = $"{LabelFor(rec, i)}  (Shift + {i + 1})"; b.Padding = new Thickness(7, 1, 7, 1); b.FontSize = 11.5; b.VerticalAlignment = VerticalAlignment.Center; b.Margin = new Thickness(5, 0, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left; b.MinWidth = 104; b.HorizontalContentAlignment = HorizontalAlignment.Left;
            var s = new Slider { Style = (Style)FindResource("Thin"), Width = 62, Maximum = 2, Value = _p.TrackVol[i], ToolTip = $"{LabelFor(rec, i)} volume", IsEnabled = i < have, Opacity = _p.TrackOn[i] && i < have ? 1 : 0.35, Margin = new Thickness(0, 0, 8, 0) }; s.ValueChanged += (_, e) => { _p.TrackVol[i] = Math.Abs(e.NewValue - 1) < 0.06 ? 1 : e.NewValue; Eng?.RefreshLook(); Line.InvalidateVisual(); Soon("evolc", () => { _p.Edited = true; _h.Commit(_p); SaveProject(); }, 500); };
            DockPanel.SetDock(s, Dock.Right); d.Children.Add(s); d.Children.Add(b); Heads.Children.Add(d);
        }
        Heads.Children.Add(new Border { Height = Timeline.MusicH * Line.MusicRows, Child = new TextBlock { Text = "Added audio", Foreground = Ui.R("Dim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) } });
    }
    bool _building;
    /// <summary>A labelled slider whose effect shows while it moves.</summary>
    (Slider, TextBlock) Slide(string label, double min, double max, double val, Func<double, string> fmt, Action<double> set, double? snap = null, double reset = double.NaN, bool commit = true)
    {
        var d = new DockPanel { Margin = new Thickness(0, 7, 0, 0) }; var v = Ui.Text(fmt(val), true, 12); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v); d.Children.Add(Ui.Text(label, false, 12.5)); _box.Children.Add(d); var s = new Slider { Style = (Style)FindResource("Thin"), Minimum = min, Maximum = max, Value = val, ToolTip = "Double-click to reset" };
        s.ValueChanged += (_, e) => { if (_building) return; double x = snap is { } q && Math.Abs(e.NewValue - q) < (max - min) * 0.02 ? q : e.NewValue; set(x); v.Text = fmt(x); if (!commit) return; _p.Edited = true; Eng?.RefreshLook(); Line.InvalidateVisual(); Soon("propc", () => { _h.Commit(_p); Eng?.Rebuild(); SaveProject(); }, 450); }; if (!double.IsNaN(reset)) s.MouseDoubleClick += (_, _) => s.Value = reset; _box.Children.Add(s); return (s, v);
    }
    void BuildProps()
    {
        if (Props is null) return; RenderHint(); if (Props.IsMouseCaptureWithin || _cwBox?.IsMouseCaptureWithin == true) { Soon("props", BuildProps, 250); return; } _building = true; Props.Children.Clear(); _follow.Clear(); _box = Props; bool gap = Line.Selected is Clip { Gap: true }; var c = gap ? null : Line.Selected as Clip; var a = Line.Selected as AudioClip;
        ShowViewBtn(); ZoomBtns(); Line.OverOn = _tool == "fx" && _fxAll ? _fxOne : null; if (PopClip is { } pc) { ShowPop(pc); _cwBox!.Children.Clear(); _box = _cwBox; if (_tool == "crop") CropPanel(); else FxPanel(); _box = Props; BuildCropBar(); } else if (_cw is not null) { ClosePop(); BuildCropBar(); } if (_tool.Length > 0 && _cw is null) { if (_tool == "crop") CropPanel(); else if (_tool == "trans") TransPanel(); else FxPanel(); _building = false; return; }
        if (Line.Selected is TransSel) { _tool = "trans"; foreach (var (k, b) in _toolBtn) b.IsChecked = k == "trans"; TransPanel(); _building = false; return; }
        void Head(string t) { var h = Ui.Text(t, false, 15); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, Props.Children.Count > 0 ? 18 : 0, 0, 4); Props.Children.Add(h); }
        void Sl(string label, double min, double max, double val, Func<double, string> fmt, Action<double> set, double? snap = null, double reset = double.NaN) => Slide(label, min, max, val, fmt, set, snap, reset);
        static string Pc(double v) => $"{v * 100:0}%";
        if (Lit) { LitPanel(Head); _building = false; return; }
        Head("Preview as"); var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(-2, 2, -2, 0) };
        foreach (var (vert, icon, title, sub, ca, cb) in new[] { (false, "\uE768", "YouTube", "Wide 16:9", YtA, YtB), (true, "\uE8EA", "TikTok", "Tall 9:16, Shorts", TtA, TtB) })
        { var b = new ToggleButton { Style = (Style)FindResource("Flat"), Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), Content = Stack(icon, title, sub, ca, cb, 38), IsChecked = _p.Vertical == vert, Padding = new Thickness(4, 9, 4, 7), Margin = new Thickness(2), ToolTip = "Press V to flip between the two", Opacity = _p.Vertical == vert ? 1 : 0.72 }; b.Click += (_, _) => SetVertical(vert); tiles.Children.Add(b); }
        Props.Children.Add(tiles);
        if (_p.Vertical)
        {
            Head("TikTok framing"); var cur = c ?? (_p.Clips.Count > 0 ? _p.Clips[Math.Max(0, _p.IndexAt(Eng?.Position ?? 0))] : null); if (cur is { Gap: true }) cur = _p.Clips.Find(x => !x.Gap);
            var quick = new UniformGrid { Columns = 3, Margin = new Thickness(-2, 0, -2, 0) }; foreach (var (t, fill, tip) in new[] { ("Fill", 1.0, "Fills the whole screen and cuts off the sides"), ("Middle", 0.35, "A bigger picture with some background"), ("Fit", 0.0, "The whole picture with background above and below") }) { var b = new ToggleButton { Style = (Style)FindResource("Flat"), Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), Content = new TextBlock { Text = t, FontSize = 13, FontWeight = FontWeights.SemiBold }, IsChecked = Math.Abs(_p.VFill - fill) < 0.01, Margin = new Thickness(2), Padding = new Thickness(4, 6, 4, 6), ToolTip = tip }; b.Click += (_, _) => { _p.VFill = fill; Commit(); }; quick.Children.Add(b); } Props.Children.Add(quick);
            Sl("Size", 0, 1, _p.VFill, v => v <= 0.01 ? "Whole picture" : v >= 0.99 ? "Fills the screen" : Pc(v), v => { bool was = _p.VFill < 0.99; _p.VFill = v < 0.02 ? 0 : v > 0.98 ? 1 : v; if (was != _p.VFill < 0.99) Soon("props", BuildProps, 300); }, null, 1);
            if (cur is not null && _p.VFill > 0.01) Sl(c is not null ? "Left / right (this clip)" : "Left / right", 0, 1, cur.Pan, v => Math.Abs(v - 0.5) < 0.005 ? "Middle" : v < 0.5 ? $"{(0.5 - v) * 200:0}% left" : $"{(v - 0.5) * 200:0}% right", v => { if (c is not null) c.Pan = v; else foreach (var x in _p.Clips) x.Pan = v; }, 0.5, 0.5);
            var sz = new CheckBox { Content = "Show TikTok safe zone", IsChecked = S.SafeZone, FontSize = 13, Margin = new Thickness(0, 10, 0, 0), Focusable = false, ToolTip = "The shaded areas are covered by TikTok's buttons and caption. This is only a guide and never appears in the render." }; sz.Click += (_, _) => { S.SafeZone = sz.IsChecked == true; S.Save(); }; Props.Children.Add(sz);
            if (_p.VFill < 0.99)
            {
                Sl("Up / down", 0, 1, _p.VY, v => Math.Abs(v - 0.5) < 0.005 ? "Middle" : v < 0.5 ? $"{(0.5 - v) * 200:0}% up" : $"{(v - 0.5) * 200:0}% down", v => _p.VY = v, 0.5, 0.5);
                var bl = new CheckBox { Content = "Blurred background", IsChecked = _p.VBlur, FontSize = 13, Margin = new Thickness(0, 10, 0, 0), Focusable = false }; bl.Click += (_, _) => { _p.VBlur = bl.IsChecked == true; Commit(); }; Props.Children.Add(bl); if (_p.VBlur) Sl("Blur strength", 0, 1, _p.VBlurAmount, Pc, v => _p.VBlurAmount = v, 0.5, 0.5);
            }
        }
        if (c is not null)
        {
            Head("Selected clip"); Sl("Volume", 0, 2, c.Volume, Pc, v => c.Volume = v, 1, 1); Sl("Opacity", 0, 1, c.Opacity, Pc, v => c.Opacity = v, 1, 1);
            if (c.Freeze == 0) { var t = Ui.Text("Speed", false, 12.5); t.Margin = new Thickness(0, 7, 0, 3); Props.Children.Add(t); var w = new WrapPanel(); foreach (var s in new[] { 0.25, 0.5, 1, 1.5, 2, 4 }) { var b = new ToggleButton { Content = $"{s:0.##}×", IsChecked = c.Speed == s, Style = (Style)FindResource("Flat"), Padding = new Thickness(6, 3, 6, 3), FontSize = 12 }; b.Click += (_, _) => { c.Speed = s; Commit(); }; w.Children.Add(b); } Props.Children.Add(w); if (!new[] { 0.25, 0.5, 1, 1.5, 2, 4 }.Contains(c.Speed)) Props.Children.Add(Ui.Text($"Custom: {c.Speed:0.##}×", true, 12)); }
            if (c.Crop.Count > 0) { var cb = new Button { Style = (Style)FindResource("Flat"), Background = Ui.R("Raised"), Content = "Edit this clip's crop", FontSize = 12.5, Margin = new Thickness(0, 10, 0, 0) }; cb.Click += (_, _) => OpenCrop(c); Props.Children.Add(cb); } else Sl("Zoom", 1, 4, c.Zoom, v => v <= 1.001 ? "Off" : $"{v:0.0}×", v => { bool was = c.Zoom > 1.001; c.Zoom = v < 1.04 ? 1 : v; if (was != c.Zoom > 1.001) Soon("props", BuildProps, 300); }, null, 1); if (c.Crop.Count == 0 && c.Zoom > 1.001) { Sl("Zoom left / right", 0, 1, c.ZoomX, Pc, v => c.ZoomX = v, 0.5, 0.5); Sl("Zoom up / down", 0, 1, c.ZoomY, Pc, v => c.ZoomY = v, 0.5, 0.5); }
        }
        else if (a is not null) { Head("Selected audio"); Sl("Volume", 0, 2, a.Volume, Pc, v => a.Volume = v, 1, 1); } else Props.Children.Add(Ui.Text(gap ? "Blank space. Press Delete to close it, or drag a clip into it." : "Click a clip to change its volume, speed or zoom. Drag across the sound to highlight a part.", true, 12.5));
        _building = false;
    }
}
