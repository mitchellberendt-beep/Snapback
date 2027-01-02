using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace Snapback;

/// <summary>One card of the tour. Target is what it points at. Done, when there is one, watches for the user doing it.</summary>
public sealed record Step(string Part, string Title, string Text, Func<Rect>? Target = null, string? Try = null, Func<bool>? Done = null, Action? Enter = null, Action<StackPanel>? Extra = null);

/// <summary>The dimmed sheet over the window with a hole around one real control. The hole is truly see-through, so the control under it can be used.</summary>
public sealed class Tour : Window
{
    readonly MainWindow _main; readonly List<Step> _steps; readonly Path _dim = new() { Fill = Ui.B("#C2060910") }; readonly Border _ring = new() { BorderBrush = Ui.B("#FF9A5C"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(9), IsHitTestVisible = false };
    readonly Border _card = new() { Width = 372, CornerRadius = new CornerRadius(14), BorderBrush = Ui.B("#5A7FB8"), BorderThickness = new Thickness(1), Background = Ui.B("#141C2C"), Padding = new Thickness(20, 16, 20, 16) }; readonly Canvas _sheet = new(); readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(80) };
    int _at = -1; bool _did; long _next; Rect _hole = Rect.Empty; string _sig = ""; TextBlock? _try; bool _over;
    public int At => _at; public int Count => _steps.Count; public string Now => _steps[_at].Title; public bool Did => _did; public Rect Hole => _hole; public Rect Card => new(Canvas.GetLeft(_card), Canvas.GetTop(_card), _card.ActualWidth, _card.ActualHeight);
    public event Action<bool>? Ended;

    public Tour(MainWindow main, List<Step> steps)
    {
        _main = main; _steps = steps; Owner = main; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; ThemeMode = ThemeMode.None; FontFamily = Caps.Font; Foreground = Ui.R("Fg"); Title = "Snapback tour"; UseLayoutRounding = true;
        _sheet.Children.Add(_dim); _sheet.Children.Add(_ring); _sheet.Children.Add(_card); Content = _sheet; _tick.Tick += (_, _) => Tick(); _dim.MouseLeftButtonDown += (_, e) => { if (e.GetPosition(_sheet).Y < 52) _main.DragWindow(); }; main.LocationChanged += (_, _) => { if (!_over) Fit(); }; Loaded += (_, _) => { Go(0); _tick.Start(); }; PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; End(false); } }; Closed += (_, _) => { _tick.Stop(); if (!_over) { _over = true; Ended?.Invoke(false); } }; Fit();
    }
    void Fit()
    {
        if (_main.WindowState == WindowState.Minimized || PresentationSource.FromVisual(_main) is not { CompositionTarget: { } ct } || _main.Content is not FrameworkElement f) return;
        var p = ct.TransformFromDevice.Transform(f.PointToScreen(new Point())); if (Math.Abs(Left - p.X) > 0.4 || double.IsNaN(Left)) Left = p.X; if (Math.Abs(Top - p.Y) > 0.4 || double.IsNaN(Top)) Top = p.Y; if (Math.Abs(Width - f.ActualWidth) > 0.4 || double.IsNaN(Width)) Width = f.ActualWidth; if (Math.Abs(Height - f.ActualHeight) > 0.4 || double.IsNaN(Height)) Height = f.ActualHeight;
    }
    public void Go(int i)
    {
        if (_over) return; if (i >= _steps.Count) { End(true); return; } _at = Math.Max(0, i); _did = false; _next = 0; var s = _steps[_at]; try { s.Enter?.Invoke(); } catch (Exception e) { Log.Write("tour: " + e); } Draw(s); _sig = ""; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Tick);
    }
    void Draw(Step s)
    {
        var p = new StackPanel(); var top = new DockPanel(); var x = new Button { Style = (Style)FindResource("Icon"), Content = "\uE711", FontSize = 10, Padding = new Thickness(6), Margin = new Thickness(0, -6, -8, 0), ToolTip = "Close the tour  (Esc)", Focusable = false }; x.Click += (_, _) => End(false); DockPanel.SetDock(x, Dock.Right); top.Children.Add(x);
        var part = Ui.Text(s.Part, false, 12); part.Foreground = Ui.R("Accent"); part.FontWeight = FontWeights.SemiBold; part.VerticalAlignment = VerticalAlignment.Center; top.Children.Add(part); p.Children.Add(top);
        var t = Ui.Text(s.Title, false, 19); t.FontWeight = FontWeights.Bold; t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 4, 0, 6); p.Children.Add(t); var b = Ui.Text(s.Text, false, 13.5); b.TextWrapping = TextWrapping.Wrap; b.LineHeight = 20; b.Foreground = Ui.B("#C9D1DF"); p.Children.Add(b); s.Extra?.Invoke(p); _try = null;
        if (s.Try is { } y) { _try = new TextBlock { Text = y, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Ui.B("#FFB07C") }; p.Children.Add(new Border { Background = Ui.B("#22FF9A5C"), CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 12, 0, 0), Child = _try }); }
        // How far along it is
        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; for (int i = 0; i < _steps.Count; i++) dots.Children.Add(new Border { Width = i == _at ? 14 : 5, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 4, 0), Background = i <= _at ? Ui.R("Accent") : Ui.B("#3A475F") });
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; void B(string n, Action a, bool main) { var q = Ui.Btn(n, a, main); q.Focusable = false; btns.Children.Add(q); }
        bool last = _at == _steps.Count - 1; if (_at == 0 && !last) B("Skip", () => End(false), false); else if (_at > 0) B("Back", () => Go(_at - 1), false); B(last ? "Done" : _at == 0 ? "Start" : "Next", () => Go(_at + 1), true);
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) }; DockPanel.SetDock(btns, Dock.Right); foot.Children.Add(btns); foot.Children.Add(dots); p.Children.Add(foot); if (_at > 0 && !last) { var skip = new TextBlock { Text = "Skip the rest", FontSize = 12, Foreground = Ui.R("Dim"), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 9, 4, -4) }; skip.MouseLeftButtonUp += (_, _) => End(false); p.Children.Add(skip); }
        _card.Child = p; _card.UpdateLayout(); Motion.In(_card, 0, 8, 150);
    }
    void Tick()
    {
        if (_over || _at < 0) return; bool hide = _main.WindowState == WindowState.Minimized; if (hide) { return; } Fit(); var s = _steps[_at]; var w = new Rect(0, 0, Math.Max(1, Width), Math.Max(1, Height)); var r = Rect.Empty; try { if (s.Target is not null) r = s.Target(); } catch { }
        if (!r.IsEmpty && r.Width > 2 && r.Height > 2) { r.Inflate(5, 5); r.Intersect(w); } else r = Rect.Empty; _card.Measure(new Size(_card.Width, double.PositiveInfinity)); double ch = Math.Max(_card.ActualHeight, _card.DesiredSize.Height); var sig = $"{r}|{w}|{ch:0}|{_at}"; if (sig != _sig) { _sig = sig; Place(r, w, ch); }
        if (s.Done is null || _did && _next == 0) return;
        if (!_did) { bool ok = false; try { ok = s.Done(); } catch { } if (!ok) return; _did = true; _next = Environment.TickCount64 + 1100; if (_try is not null) { _try.Text = "✓  Nice, that's it."; _try.Foreground = Ui.B("#7FE0A8"); ((Border)_try.Parent).Background = Ui.B("#224FD08A"); } return; }
        // Never move on in the middle of a drag.
        if (Environment.TickCount64 >= _next && Mouse.LeftButton == MouseButtonState.Released) { _next = 0; Go(_at + 1); }
    }
    void Place(Rect r, Rect w, double ch)
    {
        _hole = r; Geometry g = new RectangleGeometry(w); if (!r.IsEmpty) g = new CombinedGeometry(GeometryCombineMode.Exclude, g, new RectangleGeometry(r, 9, 9)); _dim.Data = g; _ring.Visibility = r.IsEmpty ? Visibility.Collapsed : Visibility.Visible; double cw = _card.Width, x, y;
        if (r.IsEmpty) { x = (w.Width - cw) / 2; y = (w.Height - ch) / 2; }
        else
        {
            Canvas.SetLeft(_ring, r.X - 2); Canvas.SetTop(_ring, r.Y - 2); _ring.Width = r.Width + 4; _ring.Height = r.Height + 4; double cx = r.X + r.Width / 2 - cw / 2, cy = r.Y + r.Height / 2 - ch / 2; const double G = 16;
            if (w.Height - r.Bottom >= ch + G * 2) (x, y) = (cx, r.Bottom + G); else if (r.Top >= ch + G * 2) (x, y) = (cx, r.Top - ch - G); else if (w.Width - r.Right >= cw + G * 2) (x, y) = (r.Right + G, cy); else if (r.Left >= cw + G * 2) (x, y) = (r.Left - cw - G, cy); else (x, y) = (w.Width - cw - G, G + 50);
        }
        Canvas.SetLeft(_card, Math.Clamp(x, 10, Math.Max(10, w.Width - cw - 10))); Canvas.SetTop(_card, Math.Clamp(y, 10, Math.Max(10, w.Height - ch - 10)));
    }
    public void End(bool finished) { if (_over) return; _over = true; _tick.Stop(); Hide(); Ended?.Invoke(finished); Close(); }
}

public partial class MainWindow
{
    Tour? _tour; Open1? _practice; bool _practiceView;
    static string Sample => System.IO.Path.Combine(AppContext.BaseDirectory, "sample", "Practice clip.mp4");
    static bool IsSample(string? p) => p is not null && p.Equals(Sample, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a control is, in window coordinates.</summary>
    Rect Where(FrameworkElement e, double height = double.NaN) { if (!e.IsVisible || e.ActualWidth < 2) return Rect.Empty; var f = (FrameworkElement)base.Content; return new Rect(e.TranslatePoint(new Point(), f), new Size(e.ActualWidth, double.IsNaN(height) ? e.ActualHeight : height)); }

    /// <summary>The first time Snapback is opened by itself. Someone who double-clicked a clip wants to watch it, so then it waits for the next time.</summary>
    void MaybeTour() { if (S.TourDue && IsVisible && !_openedWithClip && _tour is null) StartTour("all"); }
    public void StartTour(string part)
    {
        if (_tour is not null) return; if (WindowState != WindowState.Maximized && (ActualWidth < 1120 || ActualHeight < 720) && ShowActivated) { Width = Math.Max(ActualWidth, 1180); Height = Math.Max(ActualHeight, 760); }
        if (_full) FullScreen(false); if (_mini) Mini(false); _files.EndPeek(); var l = new List<Step>(); bool all = part == "all"; if (all) l.AddRange(StepsStart()); if (all || part == "watch") l.AddRange(StepsWatch()); if (all || part == "edit") l.AddRange(StepsEdit()); if (all || part == "render") l.AddRange(StepsRender()); if (part == "capture") l.AddRange(StepsCapture()); if (all && !Off("capture")) l.Add(new("Capture", "Record your games", "Save what just happened, or record everything. It starts empty: pick what to record here, then add sounds on the right. Show me how, beside the Audio Mixer, goes through it step by step.", () => Where(_cap!.StagePart), null, null, GoCapture));
        l.Add(new("All set", all ? "That's the tour" : "That's it", "The Help tab has every instruction, and you can replay the tour or just one part of it there any time. If you only want to watch or only want to edit, Settings can switch the View or Edit tab off.", () => Where(TabHelp)));
        _tour = new Tour(this, l); _tour.Ended += done => { if (all && !done) _askedNow2 = true; /* skipped: one question is enough now, so the one about the video player waits for the next start */ S.TourDue = false; S.Save(); _tour = null; Side(); bool was = _practice is not null; EndPractice(); if (all && was && !_leaving && !Full) TabView.IsChecked = true; ApplyModes(); if (ShowActivated) { Activate(); Refocus(); } Questions(); }; ApplyModes(); Side(); _tour.Show();
    }
    /// <summary>Practice happens on a clip that comes with Snapback, in a project of its own, so nothing real can be changed.</summary>
    void PracticeView()
    {
        StopRecording(); LeaveQueue(); if (_final) Swap(false); if (Editing) { _quiet = true; TabView.IsChecked = true; _quiet = false; SwitchTab(false); } if (_path is not null && _info is { HasVideo: true } || !File.Exists(Sample)) return; if (_practiceView) return; _practiceView = true; Show(Sample, new Spot(Sample, 0, null, null, [true, false, false, false, false]));
    }
    async void PracticeEdit()
    {
        LeaveQueue(); if (!Editing) { _quiet = true; TabEdit.IsChecked = true; _quiet = false; var keep = _path; _path = null; SwitchTab(true); _path = keep; HideAsk(); } if (_practice is not null && _practice == _tab || !File.Exists(Sample)) return;
        if (_practice is not null && _tabs.Contains(_practice)) { SwitchTo(_practice); return; }
        try { var c = await Project.NewClip(Sample); if (_tour is null) return; LoadProject(new Project { Name = "Practice", Clips = [c], TrackOn = [true, false, false] }); Park(); _practice = _tab; _hold = true; HideAsk(); Eng?.Seek(2); Line.SetPosition(2, true); } catch (Exception e) { Log.Write("practice: " + e.Message); }
    }
    void EndPractice()
    {
        if (_practice is { } t && _tabs.Contains(t))
        {
            if (_tab != t) SwitchTo(t); if (_tool.Length > 0) SetTool(""); Eng?.Pause(); _hold = true; var id = _p.Id; int i = _tabs.IndexOf(t); _tabs.RemoveAt(i); if (_tabs.Count == 0) { var n = new Open1(); _tabs.Add(n); } Use(_tabs[Math.Min(i, _tabs.Count - 1)]); Project.Forget(id);
        }
        _practice = null; if (_practiceView && IsSample(_path)) { _final = false; Put(null); } _practiceView = false; if (_spotView is { } s && IsSample(s.Path)) _spotView = null;
    }

    List<Step> StepsStart() =>
    [
        new("Welcome", "Welcome to Snapback", "Watch your game clips, cut them down and share them. This takes about two minutes, and you try each thing as you go. It uses a practice clip, so nothing of yours is touched."),
        new("Welcome", "Where are your clips?", "Pick the folder your recordings are saved in. You can change it later in Settings.", null, null, null, null, p =>
        {
            var at = Caps.Note(Ui.Text(Settings.FirstRun ? "Nothing chosen yet. Until you do, Snapback uses your Videos folder." : S.LibraryRoot, true, 13)); at.TextWrapping = TextWrapping.Wrap; at.Margin = new Thickness(0, 12, 0, 8); p.Children.Add(at); var row = new WrapPanel { Margin = new Thickness(-6, 0, 0, 0) }; p.Children.Add(row);
            void Set(string d) { S.LibraryRoot = d; S.Save(); SettingsChanged(true); FirstScreen(); at.Text = "✓  " + d; }
            row.Children.Add(Ui.Btn("Choose folder…", () => { var f = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = S.LibraryRoot }; if (f.ShowDialog(_tour) == true) Set(f.FolderName); })); if (Setup.ObsFolder() is { } obs && !obs.TrimEnd('\\').Equals(S.LibraryRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) row.Children.Add(Ui.Btn("Use my OBS folder", () => Set(obs)));
        }),
        .. (Trial.Shy || Setup.IsPlayer() ? Array.Empty<Step>() : [new("Welcome", "Make Snapback your video player", "Then double-clicking a clip opens it here. Windows asks you to confirm: on the page that opens, set .mp4 to Snapback. You can also do it later in Settings.", null, null, null, null, p => { S.AskedPlayer = true; var b = Ui.Btn("Make this my video player…", () => Setup.Register(this)); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 12, 0, 0); p.Children.Add(b); if (Trial.New) { var n = Ui.Text(Trial.Nothing, true, 12.5); n.Margin = new Thickness(0, 8, 0, 0); p.Children.Add(n); } })])
    ];
    List<Step> StepsWatch()
    {
        double at = 0; bool paused = true;
        return
        [
            new("Watching", "Your clips are on the left", "Recently captured has everything Snapback recorded, newest first, wherever the files are. Clips has your folders. One click opens a clip, and resting the mouse on one shows a small preview.", () => Where(FileSlot), null, null, PracticeView),
            new("Watching", "Play and pause", "Space works too, and so does clicking the picture. The comma and period keys step one frame at a time.", () => Where(PlayRow), "Try it: press play", () => _v is { } v && v.Paused != paused, () => { PracticeView(); paused = _v?.Paused ?? true; }),
            new("Watching", "Find the moment", "Drag along the bar to move through the clip.", () => Where(Bar), "Try it: drag along the bar", () => _barMoved && _v is { } v && Math.Abs(v.Time - at) > 1, () => { PracticeView(); _barMoved = false; at = _v?.Time ?? 0; }),
            new("Watching", "Choose what you hear", "Each button is one sound track of the clip, such as the game or your mic. Only the ones that are on end up in what you export.", () => Where(TrackRow), null, null, PracticeView, p => p.Children.Add(new Border { Background = Ui.B("#1FF0BC4B"), CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 12, 0, 0), Child = new TextBlock { Text = "Your voice, the game and chat can only be separated if the clip was recorded with each on its own audio track, in Snapback or in OBS. Clips with one track can't be split up afterwards. The Help tab shows how to set it up.", FontSize = 12.5, LineHeight = 18, TextWrapping = TextWrapping.Wrap, Foreground = Ui.B("#F7CE6E") } })),
            new("Watching", "Trim a clip", "Click Trim to cut off the start, the end or a part in the middle. Once it's split, drag the pieces into any order. Ctrl+click or Shift+click picks several at once. It keeps the quality, and the original goes to the Recycle Bin.", () => Where(_trimBtn), null, null, PracticeView),
            new("Watching", "Tag, star and share", "Tag the game with a click. On the right you can star, rename, take a screenshot or copy the clip for Discord.", () => { var r = Where(TagDock); r.Union(Where(ClipBtns)); return r; }, null, null, PracticeView)
        ];
    }
    List<Step> StepsEdit()
    {
        double at = 0; int n = 1;
        return
        [
            new("Editing", "Open the Edit tab", "The clip you were watching goes straight onto the timeline.", () => Where(TabEdit), "Try it: click Edit", () => Editing, PracticeView),
            new("Editing", "Move through the edit", "The orange line is where you are. Drag it to scrub. It lights up under the mouse.", () => Where(LineBox), "Try it: drag the orange line", () => Eng is { } g && _practice is not null && Math.Abs(g.Position - at) > 0.4 && Line.Range is null, () => { PracticeEdit(); at = 2; if (Eng is { } g && _practice is not null) { Line.Range = null; at = g.Position; } }),
            new("Editing", "Highlight a part", "Drag across the time ruler, the sound or any blank spot.", () => Where(LineBox), "Try it: drag across the sound", () => Line.Range is { } r && r.b - r.a > 0.3, () => { PracticeEdit(); Light(null); }),
            new("Editing", "Do something with it", "Cut it out, keep only it, make it slow motion, zoom in or fade it. It's all here, and on a right-click.", () => Where(PropPane), null, null, () => { PracticeEdit(); if (Line.Range is null && _practice is not null) Light((3, 6)); }),
            new("Editing", "Split and trim", "S cuts at the orange line. Drag the edge of a clip's picture to trim it. Delete removes a piece and closes the gap. Ctrl+Z undoes anything.", () => Where(LineBox), "Try it: press S", () => _p.Clips.Count != n, () => { PracticeEdit(); Light(null); n = _p.Clips.Count; if (Eng is { } g && _p.Length > 4) { double t = _p.Length / 2; g.Seek(t); Line.SetPosition(t, true); } if (ShowActivated) { Activate(); Refocus(); } }),
            new("Editing", "Select several pieces", "Ctrl+click picks pieces one at a time. Shift+click picks everything in between, on other tracks too. Then drag, delete or change them together. Zooming with the mouse wheel always stays on the orange line.", () => Where(LineBox), "Try it: click one piece, then Ctrl+click another", () => Line.Many, () => { PracticeEdit(); Light(null); Line.Selected = null; if (_practice is not null && _p.Clips.Count < 3 && _p.Length > 3) { _p.SplitAt(_p.Length / 3); _p.SplitAt(_p.Length * 2 / 3); Commit(); } else Line.InvalidateVisual(); }),
            new("Editing", "Import music and sounds", "Import opens a normal Windows file window, so you can get to any folder or drive. Music and sounds land at the orange line, and videos go after your last clip. Rest the mouse on it for sounds you used before.", () => Where(_tb["Import"]), null, null, PracticeEdit),
            new("Editing", "Record your voice", "Click the microphone, or press R, and talk. It works with or without a video. It starts at the orange line and turns red while it records. Click it again to stop, and your voice is on the timeline like any other sound. Right-click it to choose the microphone.", () => Where(_tb["Mic"]), null, null, PracticeEdit),
            new("Editing", "Crop, transitions and effects", "Click one and everything shows live as you change it. Crops and effects can also change over time: keyframes make a crop glide or an effect build up. Animate switches them on for an effect.", () => Where(EditTools), null, null, PracticeEdit)
        ];
    }
    List<Step> StepsRender() =>
    [
        new("Sharing", "Turn it into a video", "The logos make a video for YouTube or TikTok. MP3 and WAV save only the sound. Copy for Discord makes a version small enough to paste into a chat. Custom render lets you choose everything.", () => Where(RenderPane), null, null, PracticeEdit),
        new("Sharing", "Watch the progress", "The Render Queue shows what is rendering, how long is left, and everything you rendered before.", () => Where(TabQueue), null, null, PracticeEdit),
        new("Sharing", "Find finished videos", "They're under Rendered Projects, apart from your clips. Your originals are never changed.", () => { var r = Where(FileSlot, 46); return r; }, null, null, () => { PracticeEdit(); if (FileSlot.IsVisible && _pinned == false) Fly(true); })
    ];
}
