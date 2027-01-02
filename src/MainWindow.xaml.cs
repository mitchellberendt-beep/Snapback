using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Snapback;

/// <summary>Window, tabs, shortcuts and everything to do with watching and organizing clips.</summary>
public partial class MainWindow : Window
{
    static Settings S => Settings.Current; readonly Explorer _files = new(); readonly DispatcherTimer _sayTimer = new(), _idle = new() { Interval = TimeSpan.FromSeconds(2.2) };
    Mpv? _v; string? _pending; string? _path; ClipRecord? _rec; MediaInfo? _info; readonly List<bool> _on = [true, false, false, false, false]; readonly List<double> _vol = [1, 1, 1, 1, 1]; double _speed = 1; bool _mute; readonly bool _openedWithClip;
    public bool Editing { get; private set; }

    public MainWindow(string? open)
    {
        InitializeComponent(); Title = BrandName.Text = Trial.Title; if (Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1") { ShowActivated = false; SourceInitialized += (_, _) => Back(); }
        _chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this); Focusable = true; FocusVisualStyle = null; Activated += (_, _) => { if (Keyboard.FocusedElement is null) Refocus(); };
        ComponentDispatcher.ThreadPreprocessMessage += (ref MSG m, ref bool _) => { if (m.message == 0x100 && Keyboard.FocusedElement is null) Refocus(); };
        _pending = open; _openedWithClip = open is not null; FileSlot.Content = _files; TabQueue.SizeChanged += (_, _) => MoveTab(false);
        if (S.Bounds is { Length: 4 } b && b[0] + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && b[0] + b[2] - 100 > SystemParameters.VirtualScreenLeft && b[1] >= SystemParameters.VirtualScreenTop - 10 && b[1] + 60 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight) { WindowStartupLocation = WindowStartupLocation.Manual; Left = b[0]; Top = b[1]; Width = Math.Max(500, b[2]); Height = Math.Max(400, b[3]); }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        StateChanged += (_, _) => FitFrame(); SizeChanged += (_, _) => { BrandName.Visibility = ActualWidth < 1230 ? Visibility.Collapsed : Visibility.Visible; HelpWord.Visibility = ActualWidth < 1060 ? Visibility.Collapsed : Visibility.Visible; }; if (S.Maximized && ShowActivated) WindowState = WindowState.Maximized; FitFrame();
        SourceInitialized += (_, _) => Ui.DarkTitle(this); InitSide(); Vol.Value = EditVol.Value = S.Volume; BtnLoop.IsChecked = S.Loop;
        foreach (var s in new[] { 0.25, 0.5, 0.75, 1, 1.5, 2 }) { var t = new ToggleButton { Content = s.ToString("0.##") + "×", Style = (Style)FindResource("Flat"), Tag = s, IsChecked = s == 1, Padding = new Thickness(7, 4, 7, 4), FontSize = 12, ToolTip = "Playback speed" }; t.Click += (_, _) => SetSpeed(s); SpeedRow.Children.Add(t); }
        _docks = [new(PlayRow, 0.15, 6), new(SpeedRow, 0.2, 7), new(ClipBtns, 0.16, 6), new(SizeRow, 0.16, 6), new(TrackRow, 0.06, 4), new(TagRow, 0.07, 4)]; CtlRow.SizeChanged += (_, _) => { Space(); Soon("tags", BuildTags, 120); };
        BuildTracks(); Bar.Scrub += (t, done) => { _barMoved = true; ScrubTo(t, done); }; Bar.Menu += t => Ui.Popup(SectionMenu(t));
        Video.Ready += h => { _v = new Mpv(h); _v.Failed += m => Say("This file couldn't be played: " + m, true); _v.Restarted += AfterSeek; _v.FileLoaded += ApplySound; _v.EofReached += () => { if (_v.Eof) UpdatePlay(); }; _v.Set("loop-file", S.Loop ? "inf" : "no"); ApplySound(); if (_pending is { } p) { _pending = null; Open(p); } };
        InitBar(); InitZoom(); Video.LeftDown += () => { Refocus(); if (Environment.TickCount64 < _calm) return; if (_mini) DragWindow(); else TogglePlay(); }; Video.DoubleClick += () => { if (Environment.TickCount64 < _calm) return; if (_mini) { Mini(false); return; } TogglePlay(); FullScreen(!_full); }; Video.RightClick += () => { if (_path is { } p) Ui.Popup(ClipMenu(p, true)); }; Video.MouseMoved += _ => Awake();
        Library.I.Changed += () => Dispatcher.BeginInvoke(() => Soon("pend", Pending, 1200)); Soon("pend", Pending, 1500); _files.OneClick = () => !Editing; _files.Clip.Busy = () => Editing ? Eng?.Playing == true : _v is { Paused: false, Eof: false, Loaded: true } && S.Volume > 0; _files.Clip.Small = () => !Big; _files.Clip.Edge = () => _fly is { IsOpen: true } ? _flyBox.PointToScreen(new Point(_flyBox.ActualWidth, 0)).X : null; _files.FullAt += (p, t) => { _calm = Environment.TickCount64 + GetDoubleClickTime(); Open(p); if (_v is not { } v || t < 0.05) return; void At() { v.FileLoaded -= At; if (_path == p) v.Seek(t); } v.FileLoaded += At; }; _files.Rename += Rename; _files.Open += p => { if (Editing) AddToTimeline([p]); else Open(p); }; _files.ContextFor += p => Ui.Popup(ClipMenu(p, false)); _files.SortAll += SortAll; FirstScreen(); Library.I.Moved += OnMoved;
        Exporter.Finished += j => { QueueState(); if (S.CopyAfterExport || j.O.CopyAfter) CopyFile(j.Output); if (j.O.CopyAfter) { Learn(j); Say("Ready and copied. Click your Discord chat and press Ctrl+V."); } else Say($"Exported {j.Title}" + (S.CopyAfterExport ? ", and copied so you can paste it" : "")); };
        _sayTimer.Tick += (_, _) => { _sayTimer.Stop(); Status.Text = ""; }; _idle.Tick += (_, _) => { _idle.Stop(); if (_full) { Video.HideCursor = true; if (_fsBar is { IsMouseOver: false }) _fsBar.Hide(); } };
        CompositionTarget.Rendering += Frame; PreviewKeyDown += OnKey; PreviewMouseUp += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, KeysBack); Activated += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, KeysBack); Closing += OnClose; DragOver += (_, e) => { if (Timeline.Files(e.Data).Length == 0) e.Effects = DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { var f = Timeline.Files(e.Data); LeaveQueue(); if (Editing) AddToTimeline(f); else if (f.FirstOrDefault(x => Paths.IsVideo(x) || Paths.IsAudio(x)) is { } x) Open(x); };
        Loaded += (_, _) => { StartCapture(); MoveTab(false); InitModes(); }; SizeChanged += (_, _) => { if (Editing) BuildTabs(); }; InitEdit(); InitTrim(); InitLook(); ContentRendered += (_, _) => { Library.I.StartWatching(); WatchUpdates(); Soon("tour", Questions, 500); if (Json.Kept.Count > 0) Say($"Some of what Snapback saved couldn't be read, so an earlier copy or the usual settings are used. The unreadable file was kept: {Json.Kept[0]}", true); };
    }

    // ------------------------------------------------------------ opening and playing
    public void FromOutside(string line)
    {
        if (line.StartsWith('@') && Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1") { Test(line[1..]); return; }
        Surface(); if (File.Exists(line)) { if (!line.EndsWith(Ext, StringComparison.OrdinalIgnoreCase) && (!NoView || IsRender(line))) { LeaveQueue(); LeaveEdit(); } Open(line); }
    }
    bool _barMoved; long _calm; /// <summary>A second click right after the small preview opened a clip lands on the big picture. It must not pause it or go full screen.</summary>
    [System.Runtime.InteropServices.DllImport("user32")] static extern uint GetDoubleClickTime();
    public void Open(string path)
    {
        if (_v is null) { _pending = path; return; }
        if (path.EndsWith(Ext, StringComparison.OrdinalIgnoreCase)) { LeaveQueue(); if (NoEdit) SetModes(""); OpenProject(path); return; } LeaveQueue(); if (NoView && !IsRender(path)) { OpenInEdit(path); return; } Turn(IsRender(path)); Show(path, null);
    }
    /// <summary>Load a file into the player: from the start and playing, or paused where it was left.</summary>
    void Show(string path, Spot? back)
    {
        TrimAway(path); _zv.Reset(); _path = path; _info = null; _rec = Paths.IsVideo(path) && !IsSample(path) ? Library.I.Get(path) : new ClipRecord { Path = path }; Bar.In = back?.In; Bar.Out = back?.Out; Bar.Path = path; _files.Current = path;
        for (int i = 0; i < _on.Count; i++) _on[i] = back is null ? i == 0 : i < back.On.Count && back.On[i]; // every clip starts on Full Mix alone
        SetSpeed(1); ApplySound(); _v!.Load(path, back?.At ?? 0, back is null); ShowWelcome(false); UpdateClip(); if (!IsSample(path)) _files.Reveal(path); if (back is null) OfferFolder(path); Probe(path); if (!Editing) Motion.In(Heading, 10, 0);
    }
    /// <summary>Slide the line under the tabs to the current one.</summary>
    void MoveTab(bool animate)
    {
        RenderState();
        var tab = _capOn ? TabCap : _helpOn ? TabHelp : _queueOn ? TabQueue : Editing ? TabEdit : _final ? TabFinal : TabView; bool line = tab != TabHelp && tab != TabQueue && tab.IsVisible; double x = line ? tab.TranslatePoint(new Point(), TabBox).X + 16 : TabAt.X, w = line ? Math.Max(0, tab.ActualWidth - 32) : 0; int ms = animate && S.Moves ? 170 : 0; TabGroup.Width = TabTrio.ActualWidth > 0 ? TabTrio.ActualWidth : 0; TabGroup.Visibility = TabTrio.ActualWidth > 0 ? Visibility.Visible : Visibility.Collapsed;
        TabAt.BeginAnimation(TranslateTransform.XProperty, Motion.To(x, ms)); TabLine.BeginAnimation(WidthProperty, Motion.To(w, ms, animate ? TabLine.ActualWidth : w));
    }
    async void Probe(string path) { try { var m = await MediaInfo.Probe(path); if (_path == path) { _info = m; BuildTracks(); UpdateClip(); } } catch (Exception e) { Log.Write("probe: " + e.Message); } }
    void UpdateClip()
    {
        var name = _path is null ? "" : Path.GetFileNameWithoutExtension(_path); if (!Editing) { Heading.ToolTip = null; Heading.Text = Caps.Up(name) + (_info is { HasVideo: true } m ? $"   {m.Width}×{m.Height} · {m.Fps:0.##} fps" : ""); Title = name.Length > 0 ? name + " - " + Trial.Title : Trial.Title; }
        bool fav = _rec?.Favorite == true; BtnFav.IsChecked = false; BtnFav.Content = fav ? "\uE735" : "\uE734"; BtnFav.Foreground = fav ? Ui.B("#F2C14E") : Ui.R("Fg"); BtnMove.Visibility = Visibility.Collapsed; ClipBtns.IsEnabled = _path is not null; RenderState(); BuildTags();
        if (_path is { } p && _rec is { } r && Library.IsIn(p, S.LibraryRoot) && Library.FolderFor(r) is { } f) { BtnMove.Content = (f.exists ? "Move to " : "New folder: ") + Path.GetFileName(f.dir); BtnMove.Tag = f.dir; BtnMove.ToolTip = $"This clip is {r.Played}"; BtnMove.Visibility = Visibility.Visible; }
    }
    double? _want; bool _scrubbing, _resume;
    void ScrubTo(double t, bool done)
    {
        if (_v is null || _path is null) return; if (!_scrubbing) { _scrubbing = true; _resume = !_v.Paused; _v.Pause(true); }
        if (_v.Seeking && !done) _want = t; else { _want = null; _v.Seek(t); } Bar.Update(t, _v.Duration);
        if (done) { _scrubbing = false; if (_resume) _v.Pause(false); }
    }
    void AfterSeek() { if (_want is { } w) { _want = null; _v!.Seek(w); } }
    void SeekBy(double d) { if (_v is null || _path is null) return; if (Trimming) { TrimGo(TrimAt(_v.Time) + d, true); return; } _v.Seek(Math.Clamp(_v.Time + d, 0, Math.Max(0, _v.Duration - 0.05))); }
    void TogglePlay() { if (Editing) { Eng?.Toggle(); return; } if (_v is null || _path is null) return; if (Trimming && TrimAtEnd) { _v.Seek(_tp!.Clips[0].In); _v.Pause(false); } else if (_v.Eof) { _v.Seek(Bar.In ?? 0); _v.Pause(false); } else _v.Pause(!_v.Paused); UpdatePlay(); Flash(!_v.Paused); }
    void StepFrame(int d) { if (Editing) { Eng?.Step(d); return; } if (_v is null || _path is null) return; _v.Pause(true); _v.Command(d > 0 ? "frame-step" : "frame-back-step"); }
    HoverRow[] _docks = [];
    /// <summary>Easy to hit when there is room, tighter in a small window or the mini player.</summary>
    void Space()
    {
        bool roomy = CtlRow.ActualWidth > 960; double m = roomy ? 4 : 0; foreach (var p in new Panel[] { PlayRow, ClipBtns, SizeRow }) foreach (var c in p.Children.OfType<FrameworkElement>()) if (c is System.Windows.Controls.Primitives.ButtonBase && c != BtnMove) c.Margin = new Thickness(m, 0, m, 0);
        foreach (ToggleButton t in SpeedRow.Children) { t.Margin = new Thickness(roomy ? 4 : 0, 0, roomy ? 4 : 0, 0); t.Padding = roomy ? new Thickness(11, 6, 11, 6) : new Thickness(7, 4, 7, 4); t.FontSize = roomy ? 13 : 12; } SpeedRow.Margin = new Thickness(roomy ? 14 : 0, 0, roomy ? 14 : 0, 0); ClipBtns.Margin = SizeRow.Margin = new Thickness(roomy ? 8 : 0, 0, 0, 0); Fit();
    }
    /// <summary>Play stays in the middle under the clip. What does not fit beside it steps aside, least used first. All of it is still on the right-click menu and the keyboard.</summary>
    void Fit()
    {
        // Each control is measured on its own, because a row keeps its old width until the next layout.
        static double One(FrameworkElement e) { e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return e.DesiredSize.Width; } static double Row(Panel p) => p.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible).Sum(One) + p.Margin.Left + p.Margin.Right;
        double side = (CtlRow.ActualWidth - Row(PlayRow)) / 2 - 10; if (side <= 0) return; double time; TimeText.Visibility = Visibility.Visible; time = One(TimeText); SpeedRow.Visibility = BtnSpeed.Visibility = Visibility.Collapsed; double speeds = Row(SpeedRow);
        if (time + speeds > side) { foreach (ToggleButton t in SpeedRow.Children) { t.Margin = new Thickness(1, 0, 1, 0); t.Padding = new Thickness(8, 6, 8, 6); } SpeedRow.Margin = new Thickness(0); speeds = Row(SpeedRow); }
        if (!_mini && time + speeds <= side) SpeedRow.Visibility = Visibility.Visible; else if (!_mini) { BtnSpeed.Visibility = Visibility.Visible; if (time + One(BtnSpeed) > side) BtnSpeed.Visibility = Visibility.Collapsed; } if (time > side) TimeText.Visibility = Visibility.Collapsed;
        Div1.Visibility = Div2.Visibility = _mini ? Visibility.Collapsed : Visibility.Visible; if (_mini) return; var drop = new FrameworkElement[] { BtnLoop, BtnRename, BtnFolder, BtnShot, BtnTrash, Vol, BtnFav, BtnDiscord, BtnMute, _lookYt, _lookTk, _trimBtn }; foreach (var d in drop) d.Visibility = Visibility.Visible; double all = Row(ClipBtns) + Row(VolRow) + Row(SizeRow) + One(Div1) + One(Div2); void Words(Visibility v) { foreach (var b in new[] { _lookYt, _lookTk }) ((StackPanel)b.Content).Children[1].Visibility = v; } Words(Visibility.Visible); if (Row(ClipBtns) + Row(VolRow) + Row(SizeRow) + One(Div1) + One(Div2) > side) Words(Visibility.Collapsed); all = Row(ClipBtns) + Row(VolRow) + Row(SizeRow) + One(Div1) + One(Div2); foreach (var d in drop) { if (all <= side) break; all -= One(d); d.Visibility = Visibility.Collapsed; } if (Vol.Visibility != Visibility.Visible && BtnMute.Visibility != Visibility.Visible) Div2.Visibility = Visibility.Collapsed;
    }
    void Speed_Click(object _, RoutedEventArgs e) => Ui.Popup(SpeedRow.Children.OfType<ToggleButton>().Select(t => (object)Ui.Item("", (string)t.Content, null, () => SetSpeed((double)t.Tag), true, (double)t.Tag == _speed)));
    void SetSpeed(double s) { _speed = s; _v?.Set("audio-pitch-correction", S.PitchFollows ? "no" : "yes"); _v?.Set("speed", s); foreach (ToggleButton t in SpeedRow.Children) t.IsChecked = (double)t.Tag == s; BtnSpeed.Content = $"{s:0.##}×"; }
    void ApplySound()
    {
        if (_v is null) return; _v.SetGain(_mute ? 0 : S.Volume); int n = _info?.AudioTracks ?? (_v.Loaded ? 1 : 1);
        var on = Enumerable.Range(0, Math.Min(n, _on.Count)).Where(i => _on[i]).Select(i => (i, _vol[i])).ToList(); _v.SetTracks(on);
    }
    string _lastTime = ""; bool _lastPaused = true;
    void Frame(object? _, EventArgs __)
    {
        if (Editing) { EditFrame(); return; } if (_v is null || _path is null) return; if (Trimming) { TrimFrame(); return; }
        if (!_scrubbing) Bar.Update(_v.Time, _v.Duration); var t = Ui.Time(_v.Time, _v.Paused) + " / " + Ui.Time(_v.Duration); if (t != _lastTime) TimeText.Text = _lastTime = t; bool p = _v.Paused || _v.Eof; if (p != _lastPaused) { _lastPaused = p; UpdatePlay(); }
    }
    void UpdatePlay() { bool p = _v is null || _v.Paused || _v.Eof; BtnPlay.Content = p ? "\uE768" : "\uE769"; }
    void Neighbour(int d) { if (_files.Neighbour(_path, d) is { } p) Open(p); else if (_final) Say(d > 0 ? "That's the last rendered project." : "That's the first rendered project."); else Say(d > 0 ? "That's the last clip in this folder." : "That's the first clip in this folder."); }

    // ------------------------------------------------------------ audio tracks
    public static string LabelFor(ClipRecord? r, int i) => r?.Labels?.GetValueOrDefault(i) ?? (i < S.TrackLabels.Count ? S.TrackLabels[i] : $"Track {i + 1}");
    ToggleButton TrackButton(int i, string label, bool on, bool has, Action click)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal }; sp.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Ui.TrackColor[i], Margin = new Thickness(0, 0, 7, 0), Opacity = on ? 1 : 0.35 }); sp.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 100 });
        var t = new ToggleButton { Content = sp, IsChecked = on, IsEnabled = has, Style = (Style)FindResource("Flat"), Padding = new Thickness(9, 4, 10, 4), ToolTip = has ? $"{label}  ({i + 1})" : "This clip doesn't have this track" }; ToolTipService.SetShowOnDisabled(t, true); t.Click += (_, _) => click(); return t;
    }
    void BuildTracks()
    {
        TrackRow.Children.Clear(); int have = _info?.AudioTracks ?? 0, n = Math.Min(have, 8); while (_on.Count < n) { _on.Add(false); _vol.Add(1); }
        for (int k = 0; k < n; k++)
        {
            int i = k; bool has = i < have; var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 0) }; var b = TrackButton(i, LabelFor(_rec, i), _on[i] && has, has, () => ToggleTrack(i));
            b.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.Popup([Ui.Item("\uE8AC", "Rename for this clip…", null, () => RenameTrack(i, false)), Ui.Item("\uE8AC", "Rename for every clip…", null, () => RenameTrack(i, true)), Ui.Item("\uE767", "Reset volume", null, () => { _vol[i] = 1; ApplySound(); BuildTracks(); })]); };
            row.Children.Add(b); if (_on[i] && has) { var s = new Slider { Style = (Style)FindResource("Thin"), Width = 62, Maximum = 2, Value = _vol[i], ToolTip = "Track volume" }; s.ValueChanged += (_, e) => { _vol[i] = Math.Abs(e.NewValue - 1) < 0.06 ? 1 : e.NewValue; Soon("vol", ApplySound); }; row.Children.Add(s); }
            TrackRow.Children.Add(row);
        }
        // Only the tracks this clip really has, and how many of them are playing.
        if (_info is not null) { int on = Enumerable.Range(0, n).Count(i => _on[i]); var c = Ui.Text(have == 0 ? "No sound in this clip" : $"{on} of {have} track{(have == 1 ? "" : "s")} on", true, 11.5); if (have == 1) c.ToolTip = "This clip was recorded with one audio track, so voice, game and chat can't be switched separately.\nHelp shows how to set up separate tracks in OBS."; c.VerticalAlignment = VerticalAlignment.Center; TrackRow.Children.Add(c); } Soon("tags", BuildTags, 60);
        if (_docks.Length > 4) _docks[4].Refresh();
    }
    void ToggleTrack(int i) { if (_info is null || i >= _info.AudioTracks) return; Project.Toggle(_on, i); ApplySound(); BuildTracks(); }
    void RenameTrack(int i, bool all) { if (Ui.Ask(this, "Rename track", "Name for this audio track", LabelFor(_rec, i)) is not { } n || n.Trim().Length == 0) return; if (all) { while (S.TrackLabels.Count <= i) S.TrackLabels.Add($"Track {S.TrackLabels.Count + 1}"); S.TrackLabels[i] = n.Trim(); S.Save(); } else if (_rec is not null) { (_rec.Labels ??= [])[i] = n.Trim(); Library.I.Touch(); } BuildTracks(); BuildHeads(); }
    readonly Dictionary<string, DispatcherTimer> _soon = new();
    /// <summary>Run shortly, collapsing rapid repeats (such as a slider being dragged) into one.</summary>
    void Soon(string key, Action a, int ms = 70) { if (_soon.TryGetValue(key, out var t)) t.Stop(); t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, _) => { ((DispatcherTimer)s!).Stop(); a(); }; _soon[key] = t; t.Start(); }

    // ------------------------------------------------------------ clip actions
    string? Target => Editing ? _files.Selected is { IsDir: false } i ? i.Path : null : _path;
    List<object> ClipMenu(string p, bool player)
    {
        var r = Library.I.Get(p); var l = new List<object>(); bool audio = Paths.IsAudio(p), made = IsRender(p);
        if (!player) { if (!NoView || made) l.Add(Ui.Item("\uE768", "Play", "Click", () => { LeaveEdit(); Open(p); })); if (!NoEdit) l.Add(Ui.Item("\uE710", "Add to timeline", null, () => { TabEdit.IsChecked = true; AddToTimeline([p]); })); } else if (!NoEdit) l.Add(Ui.Item("\uE70F", _final ? "Go to Edit" : "Edit this clip", "Ctrl+Tab", () => TabEdit.IsChecked = true));
        if (!audio && made) l.Add(Ui.Item("\uE8AC", "Rename…", "F2", () => Rename(p))); else if (!audio) { l.Add(Ui.Item(r.Favorite ? "\uE735" : "\uE734", r.Favorite ? "Remove from favorites" : "Add to favorites", "B", () => Favorite(p))); l.Add(Ui.Item("\uE8AC", "Rename…", "F2", () => Rename(p))); l.Add(Ui.Sub("\uE8EC", "Tag game", TagItems(p))); l.Add(Ui.Sub("\uE8DE", "Move to", MoveItems(p))); }
        l.Add(new Separator());
        if (player && !audio && !IsSample(p)) l.Add(Ui.Item("\uE8C6", Trimming ? "Close trim" : "Trim…", "X", ToggleTrim)); if (player) { l.AddRange(SectionMenu(null)); l.Add(new Separator()); l.Add(Ui.Item("\uE722", "Screenshot", "P", Shot)); }
        if (!audio) l.Add(Ui.Item("\uE8F2", "Copy for Discord", null, () => { if (player) DiscordView(); else DiscordFile(p); })); l.Add(Ui.Item("\uE8C8", "Copy file", null, () => { CopyFile(p); Say("Copied. You can paste it into Discord or a folder."); })); l.Add(Ui.Item("\uE8DA", "Show in File Explorer", null, () => Reveal(p))); if (!audio || made) l.Add(Ui.Item("\uE74D", "Delete…", "Del", () => Delete(p))); return l;
    }
    List<object> MoveItems(string p)
    {
        var r = Library.I.Get(p); var dirs = Library.GameDirs(); var l = new List<object>(); var sug = Library.FolderFor(r, dirs);
        if (sug is { } s && !Library.IsIn(p, s.dir)) { var m = Ui.Item("\uE735", Path.GetFileName(s.dir) + (s.exists ? "" : " (new folder)"), "Suggested", () => Move(p, s.dir)); m.FontWeight = FontWeights.SemiBold; l.Add(m); l.Add(new Separator()); }
        foreach (var d in dirs) if (!Library.IsIn(p, d) && d != sug?.dir) l.Add(Ui.Item("\uE8B7", Path.GetFileName(d), null, () => Move(p, d))); l.Add(new Separator());
        l.Add(Ui.Item("\uE8F4", "New folder…", null, () => { if (Ui.Ask(this, "New folder", "Folder name", r.Played ?? "") is { } n && Paths.SafeName(n) is { Length: > 0 } sn) Move(p, Path.Combine(S.LibraryRoot, sn)); })); l.Add(Ui.Item("\uE838", "Choose a folder…", null, () => { var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = S.LibraryRoot }; if (d.ShowDialog() == true) Move(p, d.FolderName); })); return l;
    }
    List<object> SectionMenu(double? at)
    {
        double t = at ?? _v?.Time ?? 0; bool has = Bar.In is not null || Bar.Out is not null; var what = has ? "section" : "clip";
        return [Ui.Item("\uE76B", "Mark section start", "I", () => MarkView(true, t)), Ui.Item("\uE76C", "Mark section end", "O", () => MarkView(false, t)), Ui.Item("\uE711", "Clear marks", "Esc", () => { Bar.In = Bar.Out = null; Bar.InvalidateVisual(); }, has),
            Ui.Sub("\uE74E", $"Save {what} as", [Ui.Item("\uE8D6", "Audio only (MP3)", null, () => Quick(Kind.Mp3)), Ui.Item("\uE767", "Soundboard MP3", null, () => Quick(Kind.Soundboard)), Ui.Item("\uE8C6", "Lossless trim", null, () => Quick(Kind.Lossless), has), Ui.Item("\uE8BD", "Discord clip", null, () => Quick(Kind.Discord)), Ui.Item("\uE8B9", "GIF", null, () => Quick(Kind.Gif)), new Separator(), Ui.Item("\uEDE1", "More formats…", "Ctrl+E", ExportView)])];
    }
    void MarkView(bool start, double t) { if (_v is null || _path is null) return; if (start) { Bar.In = t; if (Bar.Out <= t) Bar.Out = null; } else { Bar.Out = t; if (Bar.In >= t) Bar.In = null; } Bar.InvalidateVisual(); Say($"Section: {Ui.Time(Bar.In ?? 0, true)} to {Ui.Time(Bar.Out ?? _v.Duration, true)}"); }
    async Task<(Project p, (double, double)? r)?> ViewProject()
    {
        if (_path is null) return null; try { var p = new Project { Name = Path.GetFileNameWithoutExtension(_path), TrackOn = [.. _on], TrackVol = [.. _vol] }; if (Paths.IsAudio(_path)) p.Audio.Add(await Project.NewAudio(_path, 0)); else p.Clips.Add(await Project.NewClip(_path)); double len = p.Clips.Count > 0 ? p.Length : p.Audio[0].Length; return (p, Bar.In is null && Bar.Out is null ? null : (Bar.In ?? 0, Math.Min(Bar.Out ?? len, len))); }
        catch (Exception e) { Say(e.Message, true); return null; }
    }
    async void Quick(Kind k) { if (await ViewProject() is { } x) StartExport(x.p, new ExportOptions { Kind = k, Name = x.p.Name, Range = x.r, DiscordMB = S.DiscordMB }); }
    async void ExportView() { if (await ViewProject() is { } x) { _v?.Pause(true); AskRender(x.p, x.r, "custom"); } }
    void StartExport(Project p, ExportOptions o)
    {
        if (o.Preset == "both") { StartExport(p, ExportOptions.For("youtube", o.Name, o.Range)); StartExport(p, ExportOptions.For("tiktok", o.Name, o.Range)); return; }
        try { if (!Exporter.Allowed(p, o.Kind)) { Say("That format needs a single plain clip.", true); return; } var j = Exporter.Add(p, o); j.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ExportJob.Progress) or nameof(ExportJob.Running)) Dispatcher.BeginInvoke(QueueState); }; QueueState(); Say($"Rendering {j.Title}" + (_queueOn ? "" : ". Follow it in the Render Queue tab.")); } catch (Exception e) { Say(e.Message, true); }
    }
    /// <summary>Keep the panel's heading and the taskbar button's progress up to date.</summary>
    void QueueState()
    {
        var l = Exporter.Jobs.Where(j => j.Running).ToList(); BusyBox.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed; BusyText.Text = l.Count == 0 ? "" : $"{l.Max(j => j.Progress) * 100:0}%"; TabQueue.ToolTip = l.Count == 0 ? "What is rendering, and everything rendered before" : l.Count == 1 ? "Rendering 1 file" : $"Rendering, {l.Count - 1} more waiting";
        foreach (var j in l) _batch.Add(j);
        if (l.Count == 0 && _batch.Count > 0) { var b = _batch.ToList(); _batch.Clear(); RendersDone(b); }
        TaskbarItemInfo ??= new(); TaskbarItemInfo.ProgressState = l.Count == 0 ? System.Windows.Shell.TaskbarItemProgressState.None : System.Windows.Shell.TaskbarItemProgressState.Normal; TaskbarItemInfo.ProgressValue = l.Count == 0 ? 0 : l.Max(j => j.Progress);
    }
    readonly HashSet<ExportJob> _batch = [];
    /// <summary>One Windows notification when everything that was queued has finished.</summary>
    void RendersDone(List<ExportJob> b)
    {
        var ok = b.Where(j => j.Done).ToList(); var bad = b.Where(j => j.Failed && j.Status != "Cancelled").ToList(); if (ok.Count + bad.Count == 0) return;
        string title = ok.Count == 0 ? "Render failed" : bad.Count > 0 ? $"{ok.Count} finished, {bad.Count} failed" : ok.Count == 1 ? "Render finished" : $"{ok.Count} renders finished"; var first = ok.FirstOrDefault()?.Output;
        LastToast = title + ": " + string.Join(", ", ok.Concat(bad).Select(j => j.Title)); if (!Toast.Show(this, title, string.Join("\n", ok.Concat(bad).Select(j => j.Title)) + (first is null ? "" : "\nClick to open the location"), () => { if (first is not null && File.Exists(first)) Reveal(first); else { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); } })) Log.Write("notification was not shown");
    }
    public string LastToast = "";
    void JobOpen_Click(object s, RoutedEventArgs e)
    {
        var f = J(s).Output; if (!File.Exists(f)) { Say("That file has been moved or deleted.", true); return; } PlayRender(f);
    }

    void Favorite(string p) { var r = Library.I.Get(p); r.Favorite = !r.Favorite; Library.I.Touch(); if (p == _path) { _rec = r; UpdateClip(); } Say(r.Favorite ? "Added to favorites" : "Removed from favorites"); }
    void Rename(string p) { if (Ui.Ask(this, "Rename clip", "New name", Path.GetFileNameWithoutExtension(p)) is { } n) FileOp(p, () => Library.I.Rename(p, n), "Renamed"); }
    void Move(string p, string dir) => FileOp(p, () => Library.I.Move(p, dir), "Moved to " + Path.GetFileName(dir));
    /// <summary>Do something to a file that may be playing. If Windows says it's in use, let go of it, retry, then carry on where we were.</summary>
    async void FileOp(string p, Func<string> op, string done) => await FileOpAsync(p, op, done);
    async Task<bool> FileOpAsync(string p, Func<string> op, string done)
    {
        bool mine = _v?.Path == p, playing = mine && !_v!.Paused; double at = _v?.Time ?? 0; bool freed = false; string? to = null; Eng?.Release(p);
        for (int i = 0; ; i++)
        {
            try { to = await Task.Run(op); break; }
            catch (IOException) when (i < 40 && File.Exists(p) && (freed || mine || i < 40)) { if (mine && !freed) { _v!.Unload(); freed = true; } if (i > 25) { Say("Waiting for another program to finish with this clip…"); } await Task.Delay(80); }
            catch (Exception e) { Say(e.Message, true); if (freed) { _v!.Load(p, at, playing); ApplySound(); } Eng?.Rebuild(); return false; }
        }
        if (mine && _path == to) { if (freed) { _v!.Load(to!, at, playing); ApplySound(); } else _v!.Path = to; }
        Eng?.Rebuild(); Say(done); return true;
    }
    void OnMoved(string from, string to) => Dispatcher.Invoke(() =>
    {
        if (_path?.Equals(from, StringComparison.OrdinalIgnoreCase) == true) { _path = to; Bar.Path = to; _files.Current = to; _rec = Library.I.Get(to); if (_info is not null) _info = _info with { Path = to }; UpdateClip(); }
        ProjectMoved(from, to);
    });
    /// <summary>One delete at a time, so quick presses can never pile up.</summary>
    string? _deleting;
    void Delete(string p)
    {
        if (_deleting is null && File.Exists(p) && Ui.Confirm(this, IsRender(p) ? "Delete rendered project" : "Delete clip", $"Delete \"{Path.GetFileName(p)}\"?\n\nIt goes to the Recycle Bin, so you can get it back.", "Delete")) DeleteNow(p);
    }
    /// <summary>The next one of the same sort opens. With no renders left, nothing does, so another press can never reach a clip.</summary>
    void DeleteNow(string p)
    {
        if (_deleting is not null) return; _deleting = p; var next = p == _path ? _files.Neighbour(p, 1) ?? _files.Neighbour(p, -1) : null; if (_v?.Path == p) _v.Unload(); Eng?.Release(p);
        var h = new WindowInteropHelper(this).Handle; int tries = 0; Again();
        void Again() { bool busy = false; try { using var f = File.Open(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None); } catch (FileNotFoundException) { } catch (IOException) { busy = true; } catch { } if (busy && tries++ < 25) { Soon("del", Again, 80); return; }
            bool gone; try { gone = Library.I.Recycle(p, h); } finally { _deleting = null; } if (gone) { if (p == _path) { _path = null; _rec = null; if (next is not null && !Editing) Open(next); else { _info = null; _files.Current = null; Bar.In = Bar.Out = null; _v?.Pause(true); _v?.Clear(); Bar.Update(0, 0); TimeText.Text = _lastTime = Ui.Time(0) + " / " + Ui.Time(0); _lastPaused = true; UpdatePlay(); ShowWelcome(true); UpdateClip(); if (_final) BuildTracks(); } } Say("Moved to the Recycle Bin"); } else { Say("The clip was not deleted.", true); if (p == _path) Open(p); } }
    }
    void Shot()
    {
        var p = Editing ? CurrentEditPath : _path; if (p is null) return; try { Directory.CreateDirectory(S.ScreenshotFolder); } catch (Exception e) { Say("Can't use the screenshots folder: " + e.Message, true); return; }
        double t = Editing ? Eng!.Position : _v!.Time; var f = Paths.Unique(Path.Combine(S.ScreenshotFolder, $"{Path.GetFileNameWithoutExtension(p)} {(int)t / 60:00}m{(int)t % 60:00}s{(int)(t * 1000) % 1000:000}.png")); if (Editing) Eng!.Screenshot(f); else if (_tall) { var was = Path.GetFileName(S.ScreenshotFolder); _ = Task.Run(async () => { var r = await FF.Run(FF.Ffmpeg!, ["-v", "error", "-ss", Mpv.N(Math.Max(0, t - 0.002)), "-i", p, "-frames:v", "1", "-update", "1", f]); _ = Dispatcher.BeginInvoke(() => Say(r.code == 0 && File.Exists(f) ? "Screenshot saved to " + was : "The screenshot couldn't be saved.", r.code != 0)); }); return; } else _v!.Command("screenshot-to-file", f, "video"); Say("Screenshot saved to " + Path.GetFileName(S.ScreenshotFolder));
    }
    public static void CopyFile(string p) { try { var c = new System.Collections.Specialized.StringCollection { p }; Clipboard.SetFileDropList(c); } catch (Exception e) { Log.Write("clipboard: " + e.Message); } }
    public static void Reveal(string p) => Process.Start("explorer.exe", $"/select,\"{p}\""); public static void OpenFolder(string p) => Process.Start("explorer.exe", $"\"{p}\"");
    public void Say(string m, bool bad = false) { if (m.Length == 0) return; Status.Text = m; Status.ToolTip = m; Status.Foreground = bad ? Ui.B("#F0897E") : Ui.R("Accent"); _sayTimer.Stop(); _sayTimer.Interval = TimeSpan.FromSeconds(bad ? 12 : 5); _sayTimer.Start(); }
    public void SettingsChanged(bool moved) { ApplyModes(); Eng?.RefreshLook(); SetSpeed(_speed); BuildTracks(); BuildHeads(); if (moved) { Library.I.StartWatching(); _files.Go(S.LibraryRoot); } }

    // ------------------------------------------------------------ window modes
    void ShowFiles(bool on) => Side();
    readonly System.Windows.Shell.WindowChrome _chrome;
    /// <summary>A maximized window hangs a few pixels off the top of the screen, so push the content back down.</summary>
    void FitFrame() { bool max = WindowState == WindowState.Maximized; BtnMax.Content = max ? "\uE923" : "\uE922"; BtnMax.ToolTip = max ? "Restore" : "Maximize"; }
    void ShowWelcome(bool on) { Welcome.Visibility = on ? Visibility.Visible : Visibility.Collapsed; Video.Visibility = on ? Visibility.Hidden : Visibility.Visible; if (!on) return; WelcomeText.Text = !_final ? "Click a clip to watch it" : Library.Renders().Count == 0 ? "No rendered projects left" : "Click a rendered project to watch it"; FirstText.Visibility = _final ? Visibility.Collapsed : Visibility.Visible; BtnFirst.Visibility = !_final && FirstText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

    [System.Runtime.InteropServices.DllImport("user32")] static extern nint DefWindowProcW(nint h, int m, nint w, nint l);
    [System.Runtime.InteropServices.DllImport("user32")] static extern int GetSystemMetricsForDpi(int i, uint dpi);
    [System.Runtime.InteropServices.DllImport("user32")] static extern uint GetDpiForWindow(nint h);
    /// <summary>Keep the normal window frame on three sides (so edges resize and snap as usual) and draw our own title bar on top.</summary>
    unsafe nint Frame(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg != 0x83 || w == 0 || System.Windows.Shell.WindowChrome.GetWindowChrome(this) is null) return 0;
        int* r = (int*)l; int top = r[1]; DefWindowProcW(h, msg, w, l); uint d = GetDpiForWindow(h); r[1] = top + (WindowState == WindowState.Maximized || IsZoomed(h) ? GetSystemMetricsForDpi(33, d) + GetSystemMetricsForDpi(92, d) : 0); handled = true; return 0;
    }
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool IsZoomed(nint h);
    protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); var s = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this)!; s.AddHook(Frame); SetWindowPos(s.Handle, 0, 0, 0, 0, 0, 0x37); }
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetWindowPos(nint h, nint a, int x, int y, int w, int t, uint f);
    void Chrome(bool on)
    {
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, on ? _chrome : null); var s = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this)!; s.RemoveHook(Frame); s.AddHook(Frame); SetWindowPos(s.Handle, 0, 0, 0, 0, 0, 0x37);
    }
    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
    bool _full, _mini; WindowState _wasState; Rect _was; Window? _fsBar;
    void FullScreen(bool on)
    {
        if (on == _full || Editing) return; if (_mini) Mini(false); _full = on; var vis = on ? Visibility.Collapsed : Visibility.Visible; TopBar.Visibility = vis; ShowFiles(!on && S.ExplorerVisible);
        if (on)
        {
            _wasState = WindowState; BarSlot.Children.Remove(ViewBar); _fsBar = new Window { Owner = this, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height, ThemeMode = ThemeMode.None, Content = ViewBar }; _fsBar.PreviewKeyDown += OnKey; ViewBar.Background = Ui.B("#E60B1638");
            Chrome(false); WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; Awake();
        }
        else { _idle.Stop(); Video.HideCursor = false; _fsBar!.Content = null; _fsBar.Close(); _fsBar = null; ViewBar.Background = Ui.R("Deck"); BarSlot.Children.Add(ViewBar); WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize; WindowState = WindowState.Normal; Chrome(true); WindowState = _wasState; Fit(); }
        BtnMini.Visibility = vis; BtnFull.Content = on ? "\uE73F" : "\uE740"; BtnFull.ToolTip = on ? "Leave full screen  (F or Esc)" : "Full screen  (F)"; Activate();  Refocus(); Soon("focus", Refocus, 150);
    }
    void Awake()
    {
        if (!_full || _fsBar is null) return; Video.HideCursor = false; _idle.Stop(); _idle.Start(); if (_fsBar.IsVisible) return; var src = PresentationSource.FromVisual(this)!; var m = src.CompositionTarget.TransformFromDevice; var tl = m.Transform(PointToScreen(new Point(0, 0)));
        double w = Math.Min(1200, ActualWidth - 60); _fsBar.Width = w; _fsBar.Left = tl.X + (ActualWidth - w) / 2; _fsBar.Show(); _fsBar.UpdateLayout(); _fsBar.Top = tl.Y + ActualHeight - _fsBar.ActualHeight - 26;
    }
    void Mini(bool on)
    {
        if (on == _mini || Editing) return; if (_full) FullScreen(false); if (on) TrimAway(null); _zv.Reset(); _mini = on; var vis = on ? Visibility.Collapsed : Visibility.Visible; TopBar.Visibility = vis; TrackRow.Visibility = vis; SpeedRow.Visibility = vis; ClipBtns.Visibility = vis; VolRow.Visibility = vis; ShowFiles(!on && S.ExplorerVisible);
        if (on) { _wasState = WindowState; WindowState = WindowState.Normal; _was = new Rect(Left, Top, Width, Height); var wa = SystemParameters.WorkArea; Chrome(false); WindowStyle = WindowStyle.None; Topmost = true; Width = 480; Height = 352; Left = wa.Right - 500; Top = wa.Bottom - 372; }
        else { Topmost = false; WindowStyle = WindowStyle.SingleBorderWindow; Chrome(true); Left = _was.X; Top = _was.Y; Width = _was.Width; Height = _was.Height; WindowState = _wasState; } BtnMini.Content = on ? "\uE740" : "\uE73F"; BtnMini.ToolTip = on ? "Back to the full window  (T)" : "Mini player, always on top  (T)"; BtnFull.Visibility = vis; Activate(); Soon("focus", Refocus, 150);
    }
    [DllImport("user32")] static extern bool ReleaseCapture(); [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, IntPtr l);
    // ---- the whole top bar moves the window
    Point? _barAt;
    /// <summary>Press anything on the top bar and move, and the window comes along. Without moving it is still a normal click.</summary>
    void InitBar()
    {
        TopBar.PreviewMouseLeftButtonDown += (_, e) => BarDown(e.OriginalSource as DependencyObject, e.GetPosition(TopBar));
        TopBar.PreviewMouseLeftButtonUp += (_, _) => _barAt = null;
        TopBar.PreviewMouseMove += (_, e) => { if (BarMove(e.GetPosition(TopBar), e.LeftButton == MouseButtonState.Pressed)) { e.Handled = true; Mouse.Capture(null); DragWindow(); } };
    }
    void BarDown(DependencyObject? on, Point at)
    {
        while (on is not null and not ButtonBase) on = on is Visual ? VisualTreeHelper.GetParent(on) : LogicalTreeHelper.GetParent(on);
        _barAt = on is ButtonBase b && b.Parent == BtnMax.Parent ? null : at;
    }
    bool BarMove(Point at, bool held)
    {
        if (_barAt is not { } g) return false; if (!held) { _barAt = null; return false; }
        if (Math.Abs(at.X - g.X) < 6 && Math.Abs(at.Y - g.Y) < 6) return false; _barAt = null; return true;
    }
    public void DragWindow() { ReleaseCapture(); GetCursorPos(out var at); SendMessageW(new WindowInteropHelper(this).Handle, 0xA1, 2, (at.y << 16) | (at.x & 0xFFFF)); }

    // ------------------------------------------------------------ keyboard
    void OnKey(object _, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return; var k = e.Key == Key.System ? e.SystemKey : e.Key; if (_tour is { } tr && k == Key.Escape) { e.Handled = true; tr.End(false); return; } bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt); if (alt || !ctrl && (k == Key.Tab || Pill.Takes(k))) return; if (k == Key.Escape && Keyboard.FocusedElement is Control fc && Pill.GetKeys(fc)) Refocus(); e.Handled = true; if (k == Key.R && e.IsRepeat) return; if (ctrl && k is Key.D0 or Key.NumPad0 && ctrl) { (Editing ? _ze : _zv).Reset(); return; }
        if (_queueOn) { if (k == Key.Escape) LeaveQueue(); else if (ctrl && k == Key.Tab) NextTab(); else if (ctrl && k == Key.E) Export_Click(this, e); else e.Handled = false; return; } // nothing here may touch the clip underneath
        if (Trimming && TrimKey(k, ctrl)) return;
        if (ctrl)
        {
            switch (k) { case Key.Tab: NextTab(); return; case Key.E: Export_Click(this, e); return; case Key.B: Files_Click(this, e); return; case Key.O when !Editing: OpenDialog(); return; }
            if (Editing && EditKey(k, true)) return; e.Handled = false; return;
        }
        if (Editing && EditKey(k, false)) return;
        switch (k)
        {
            case Key.Space or Key.K: TogglePlay(); return; case Key.OemComma: StepFrame(-1); return; case Key.OemPeriod: StepFrame(1); return; case Key.P: Shot(); return; case Key.F2: if (Target is { } a) Rename(a); return; case Key.B: if (Target is { } b) Favorite(b); return; case Key.M: Mute(); return;
            case Key.Up: Vol.Value += 0.05; return; case Key.Down: Vol.Value -= 0.05; return;
        }
        if (!Editing) switch (k)
            {
                case Key.Left: SeekBy(-5); return; case Key.Right: SeekBy(5); return; case Key.Home: _v?.Seek(0); return; case Key.End: SeekBy(1e9); return; case Key.PageUp: Neighbour(-1); return; case Key.PageDown: Neighbour(1); return; case Key.F or Key.F11: FullScreen(!_full); return; case Key.T: if (!_full) Mini(!_mini); return; case Key.X: ToggleTrim(); return; case Key.V: if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) LookKeys(); else SetTall(!_tall); return; case Key.G: if (_path is { } gp && Paths.IsVideo(gp)) TagMenu(gp); return; case Key.I: MarkView(true, _v?.Time ?? 0); return; case Key.O: MarkView(false, _v?.Time ?? 0); return; case Key.Delete: if (_path is { } d) Delete(d); return;
                case Key.Escape: if (_full) FullScreen(false); else if (_mini) Mini(false); else { Bar.In = Bar.Out = null; Bar.InvalidateVisual(); } return; case >= Key.D1 and <= Key.D8: ToggleTrack(k - Key.D1); return; case >= Key.NumPad1 and <= Key.NumPad8: ToggleTrack(k - Key.NumPad1); return;
            }
        e.Handled = false;
    }
    /// <summary>Keep the keyboard with this window, so shortcuts always work after clicks on the video or a mode change.</summary>
    // Automated checks stay behind whatever the user is doing.
    void Back() => SetWindowPos(new System.Windows.Interop.WindowInteropHelper(this).Handle, 1, 0, 0, 0, 0, 0x13);
    void Refocus() { if (IsActive || _fsBar?.IsActive == true) { if (_fsBar?.IsActive == true) Activate(); Focus(); Keyboard.Focus(this); } }
    void OpenDialog() { var d = new Microsoft.Win32.OpenFileDialog { InitialDirectory = S.LibraryRoot, Filter = "Video and audio|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.flv;*.m4v;*.ts;*.wmv;*.mp3;*.wav;*.m4a;*.flac;*.ogg|All files|*.*", Multiselect = Editing }; if (d.ShowDialog() == true) { if (Editing) AddToTimeline(d.FileNames); else Open(d.FileName); } }
    void Mute() { _mute = !_mute; BtnMute.Content = _mute ? "\uE74F" : "\uE767"; _v?.SetGain(_mute ? 0 : S.Volume); if (Eng is not null) { Eng.Master = _mute ? 0 : S.Volume; if (!Eng.Playing) Eng.RefreshLook(); } }

    // ------------------------------------------------------------ buttons
    void Tab_Checked(object s, RoutedEventArgs e) { if (IsInitialized && Line is not null && QueuePage is not null && !_quiet) PickTab(); }
    void PropSplit_Done(object s, DragCompletedEventArgs e) { KeepShares(); BuildProps(); } void EditSplit_Done(object s, DragCompletedEventArgs e) => KeepShares(); void FileSplit_Moved(object s, DragDeltaEventArgs e) => Dispatcher.BeginInvoke(Spread, System.Windows.Threading.DispatcherPriority.Render);
    void Files_Click(object s, RoutedEventArgs e) { if (!_pinned) { Fly(!_fly!.IsOpen); return; } S.ExplorerVisible = !S.ExplorerVisible; Side(); } void FileSplit_Done(object s, DragCompletedEventArgs e) { S.SideShare = Math.Clamp(FileCol.ActualWidth / ActualWidth / Slim, 0.12, 0.6); Side(); }
    void Prev_Click(object s, RoutedEventArgs e) => Neighbour(-1); void Next_Click(object s, RoutedEventArgs e) => Neighbour(1); void Play_Click(object s, RoutedEventArgs e) => TogglePlay(); void FrameBack_Click(object s, RoutedEventArgs e) => StepFrame(-1); void FrameFwd_Click(object s, RoutedEventArgs e) => StepFrame(1);
    void Mini_Click(object s, RoutedEventArgs e) => Mini(!_mini); void Full_Click(object s, RoutedEventArgs e) => FullScreen(!_full); void Shot_Click(object s, RoutedEventArgs e) => Shot(); void Mute_Click(object s, RoutedEventArgs e) => Mute();
    void Fav_Click(object s, RoutedEventArgs e) { if (_path is { } p) Favorite(p); } void Rename_Click(object s, RoutedEventArgs e) { if (_path is { } p) Rename(p); } void Delete_Click(object s, RoutedEventArgs e) { if (_path is { } p) Delete(p); } void MoveMenu_Click(object s, RoutedEventArgs e) { if (_path is { } p) Ui.Popup(MoveItems(p)); } void MoveSuggested_Click(object s, RoutedEventArgs e) { if (_path is { } p && BtnMove.Tag is string d) Move(p, d); }
    void Loop_Click(object s, RoutedEventArgs e) { S.Loop = BtnLoop.IsChecked == true; _v?.Set("loop-file", S.Loop ? "inf" : "no"); } void Keys_Click(object s, RoutedEventArgs e) => Dialogs.Keys(this); void Settings_Click(object s, RoutedEventArgs e) => Dialogs.Options(this); 
    /// <summary>Why Render can't do anything right now, or null when it can.</summary>
    string? NoRender => _capOn ? "Render works on a clip or an edit. Go to View or Edit first." : _helpOn || _queueOn ? "Go to View or Edit to render something." : Editing ? Full ? null : Nothing : _path is null ? "Open a clip first, then you can render it." : null;
    void RenderState() { var no = NoRender; BtnExport.IsEnabled = no is null; BtnExport.ToolTip = no ?? "Render this clip or project  (Ctrl+E)"; }
    void Export_Click(object s, RoutedEventArgs e) { if (NoRender is { } no) { Say(no); return; } if (Editing) ExportEdit(); else ExportView(); }
    void Vol_Changed(object s, RoutedPropertyChangedEventArgs<double> e) { if (!IsInitialized) return; S.Volume = e.NewValue; if (_mute) Mute(); if (Vol is not null) Vol.Value = e.NewValue; if (EditVol is not null) EditVol.Value = e.NewValue; _v?.SetGain(S.Volume); if (Eng is not null) { Eng.Master = S.Volume; if (!Eng.Playing) Eng.RefreshLook(); } }
    static ExportJob J(object s) => (ExportJob)((FrameworkElement)s).DataContext; void JobShow_Click(object s, RoutedEventArgs e) { if (File.Exists(J(s).Output)) Reveal(J(s).Output); } void JobCopy_Click(object s, RoutedEventArgs e) { if (J(s).Done) { CopyFile(J(s).Output); Say("Copied. You can paste it now."); } }
    void JobClear_Click(object s, RoutedEventArgs e) { var j = J(s); if (!j.Done && !j.Failed) { j.Cts.Cancel(); if (j.Status == "Waiting") { j.Failed = true; j.Status = "Cancelled"; } } else Exporter.Jobs.Remove(j); }

    void OnClose(object? s, System.ComponentModel.CancelEventArgs e)
    {
        StopRecording(); _askedNow = true; _tour?.End(false); _askedNow = false; if (!_ending && HoldOpen()) { e.Cancel = true; return; }
        if (!_ending && (Exporter.Jobs.Any(j => !j.Done && !j.Failed) && !Ui.Confirm(this, "Export still running", "Closing now will cancel the export that's in progress.", "Close anyway") || !TrimMayClose() || !MayLeaveAll())) { e.Cancel = true; return; }
        if (_full) FullScreen(false); if (_mini) Mini(false); S.Maximized = (_quietStart ? _wantState : WindowState) == WindowState.Maximized; var r = RestoreBounds; if (!r.IsEmpty) S.Bounds = [r.X, r.Y, r.Width, r.Height]; S.Save(); SaveProject(); Library.I.Flush(); CompositionTarget.Rendering -= Frame; Watch.Why(_ending ? "Windows is shutting down, restarting or signing out" : _quit ? "Quit was chosen, or the recording was finished first" : "the main window was closed"); EndCapture(); _v?.Dispose(); Eng?.Dispose(); FF.KillAll();
    }
}
