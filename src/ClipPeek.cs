using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Snapback;

/// <summary>A small player that pops out beside a clip in the list. Moving the mouse along its time bar scrubs through it; the picture itself never does.</summary>
public sealed class ClipPeek
{
    const double VW = 416, VH = 234;
    readonly Action<string> _add; readonly Action<string, double> _full; readonly Func<bool> _edit; Button _go = null!; /// <summary>True while the main player or the timeline is running, which keeps this one silent.</summary>
    public Func<bool> Busy = () => false; /// <summary>The right edge of the list on screen while it lies over the window, and whether the window is smaller than the screen.</summary>
    public Func<double?> Edge = () => null; public Func<bool> Small = () => false; bool _slim; bool _mute = true; readonly DispatcherTimer _wait = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) }, _watch = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(40) };
    Window? _win; VideoHost _host = null!; Mpv? _v; TextBlock _name = null!, _time = null!; Button _snd = null!; Border _fill = null!, _dot = null!; Grid _bar = null!, _track = null!; Border _rail = null!; TextBlock _hint = null!, _arrows = null!;
    FileItem? _want, _on; FrameworkElement? _row; int _away; readonly System.Diagnostics.Stopwatch _rest = new(); PT _at; int _need = 10; bool _armed; PT? _fakeAt; double? _next, _aim; bool? _sound; bool _stopped; public bool Fake; public int Seeks { get; private set; }
    public bool Open => _on is not null; public string State => $"open={Open} clip={_on?.Name} t={_v?.Time:0.00}/{_v?.Duration:0.00} paused={_v?.Paused} mute={_mute} seeks={Seeks}"; public IntPtr Handle => _win is null ? 0 : new WindowInteropHelper(_win).Handle;
    public ClipPeek(Action<string> add, Action<string, double> full, Func<bool> edit) { _add = add; _full = full; _edit = edit; _wait.Tick += (_, _) => { _wait.Stop(); Show(); }; _watch.Tick += (_, _) => Watch(); }

    /// <summary>The mouse is over a row, or over none. It has to rest there for half a second, unless the row was clicked.</summary>
    public void Over(FileItem? i, FrameworkElement? row, bool now = false)
    {
        if (now) { _want = i; _row = row; _wait.Stop(); Show(); return; }
        if (i == _want) return; _wait.Stop(); _want = i; if (i is null || i == _on || i.Audio || !Settings.Current.HoverPreview) return; _row = row; _wait.Start();
    }
    public void Close() { _wait.Stop(); _watch.Stop(); _want = _on = null; _next = _late = null; if (_win is { IsVisible: true }) { _win.Hide(); _v?.Unload(); } }
    TextBlock _say = null!; StackPanel _all = null!; internal string Box(Window o) { GetWindowRect(Handle, out var r); var c = (FrameworkElement)o.Content; var a = c.PointToScreen(new Point()); var b = c.PointToScreen(new Point(c.ActualWidth, c.ActualHeight)); var l = _row!.PointToScreen(new Point(_row.ActualWidth, 0)); return $"{r.R - r.L}x{r.B - r.T} picture={_host.ActualWidth:0}x{_host.ActualHeight:0} window={b.X - a.X:0}x{b.Y - a.Y:0} inside={r.L >= a.X && r.T >= a.Y && r.R <= b.X && r.B <= b.Y} clear={r.L >= (Edge() ?? l.X)}"; }

    void Build(Window owner)
    {
        Button B(string icon, string tip, Action a) { var b = new Button { Style = (Style)Application.Current.Resources["Icon"], Content = icon, FontSize = 14, ToolTip = tip, Focusable = false }; b.Click += (_, _) => a(); return b; }
        _host = new VideoHost { Width = VW, Height = VH, Grab = true, CursorFor = _ => 32649 }; _host.Press += _ => { if (Add2()) return; Go(); };
        _host.Ready += h => { _v = new Mpv(h, o => { o("demuxer-max-bytes", "96MiB"); o("demuxer-max-back-bytes", "48MiB"); o("demuxer-readahead-secs", "3"); o("loop-file", "inf"); o("mute", "yes"); }); _v.Restarted += Seek; if (_on is { } i) Load(i); };
        _fill = new Border { Background = Ui.R("Accent"), HorizontalAlignment = HorizontalAlignment.Left, Height = 4, CornerRadius = new CornerRadius(2) }; _dot = new Border { Background = Brushes.White, Width = 11, Height = 11, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left };
        // The strip for scrubbing looks like a control of its own, and says what it does.
        _bar = new Grid { Height = 38, Cursor = System.Windows.Input.Cursors.SizeWE }; _track = new Grid { Height = 16, Margin = new Thickness(11, 0, 11, 3), VerticalAlignment = VerticalAlignment.Bottom }; _rail = new Border { Background = Ui.B("#3A465C"), Height = 4, CornerRadius = new CornerRadius(2) }; _track.Children.Add(_rail); _track.Children.Add(_fill); _track.Children.Add(_dot);
        _arrows = new TextBlock { Text = "\uE8AB", FontFamily = Ui.Icons, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) }; _hint = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }; var say = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(11, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top, Children = { _arrows, _hint } }; _bar.Children.Add(say); _bar.Children.Add(_track); Light();
        _bar.MouseEnter += (_, _) => { if (!_bar.IsMouseCaptured) Rearm(10); Light(); }; _bar.MouseLeave += (_, _) => { if (!_bar.IsMouseCaptured) _armed = false; Light(); }; _bar.MouseMove += (_, _) => OnBar();
        _bar.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (!_edit()) { OpenAt(BarAt()); return; } _bar.CaptureMouse(); _armed = true; _at = _tap = Cur(); _slid = false; ScrubTo(BarAt()); Light(); }; _bar.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!_bar.IsMouseCaptured) return; ScrubTo(BarAt()); _bar.ReleaseMouseCapture(); BarUp(); };
        _name = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = Ui.R("Fg"), TextTrimming = TextTrimming.CharacterEllipsis }; _time = Ui.Text("", true, 11.5); _time.TextTrimming = TextTrimming.CharacterEllipsis; _time.TextWrapping = TextWrapping.NoWrap; _hint.TextTrimming = TextTrimming.CharacterEllipsis; var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 8, 0) }; words.Children.Add(_name); words.Children.Add(_time);
        _snd = B("\uE74F", "Sound on or off", () => { _sound = _mute; Sound(); }); var add = new Button { Style = (Style)Application.Current.Resources["Primary"], Content = "Add to timeline", FontSize = 12.5, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(5, 0, 10, 0), Focusable = false }; _go = add; add.Click += (_, _) => { if (_on is { } i) { Close(); _add(i.Path); } };
        var foot = new DockPanel { Margin = new Thickness(0, 2, 0, 9) }; DockPanel.SetDock(add, Dock.Right); DockPanel.SetDock(_snd, Dock.Right); foot.Children.Add(add); foot.Children.Add(_snd); foot.Children.Add(words);
        // A click anywhere opens the clip. While editing, two clicks add it to the timeline.
        foot.Margin = new Thickness(0); foot.Background = Brushes.Transparent; foot.Cursor = System.Windows.Input.Cursors.Hand; words.Margin = new Thickness(11, 2, 8, 9); _snd.Margin = new Thickness(0, 2, 0, 9); add.Margin = new Thickness(5, 2, 10, 9); foot.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (Add2()) return; if (_edit()) Resume(); else Go(); }; _foot = foot;
        var all = new StackPanel { Width = VW }; _all = all; all.Children.Add(_host); all.Children.Add(_bar); all.Children.Add(foot); _say = Caps.Note(Ui.Text("", true, 11.5)); _say.TextTrimming = TextTrimming.CharacterEllipsis; _say.TextWrapping = TextWrapping.NoWrap; all.Children.Add(new Border { BorderBrush = Ui.B("#26334A"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(11, 4, 11, 6), Child = _say });
        _win = new Window { Owner = owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight, Background = Ui.B("#121826"), FontFamily = owner.FontFamily, Foreground = owner.Foreground, Title = "Snapback preview", Content = new Border { BorderBrush = Ui.B("#3E5478"), BorderThickness = new Thickness(1), Child = all } };
        TextOptions.SetTextFormattingMode(_win, TextFormattingMode.Ideal); var h = new WindowInteropHelper(_win).EnsureHandle(); SetWindowLongPtrW(h, -20, (IntPtr)(GetWindowLongPtrW(h, -20).ToInt64() | 0x08000000 | 0x80)); int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4); _win.Closed += (_, _) => { _v?.Dispose(); _v = null; }; owner.SizeChanged += (_, _) => { if (_on is null) return; owner.Dispatcher.BeginInvoke(() => { if (_on is null) return; if (_row is { IsVisible: true } q && PresentationSource.FromVisual(q) is not null) Place(q, owner); else Close(); }, DispatcherPriority.Loaded); }; owner.Deactivated += (_, _) => { if (!Fake) Close(); }; HwndSource.FromHwnd(h)!.AddHook(Direct);
    }
    /// <summary>Heard only while nothing else is playing, unless the speaker button says otherwise.</summary>
    void Sound() { _mute = !(_sound ?? !Busy()); _snd.Content = _mute ? "\uE74F" : "\uE767"; _v?.Set("mute", _mute ? "yes" : "no"); _v?.SetGain(Settings.Current.Volume); }
    /// <summary>A click on the picture: open it in the player at this spot in the View tab, play or stop in the Edit tab.</summary>
    public void Go() { if (_on is not { } i) return; if (_edit()) { if (_v is { Paused: true }) Resume(); else { _stopped = true; _v?.Pause(true); } return; } double t = _next ?? (_v is { Seeking: true, Loaded: true } ? _aim : null) ?? _v?.Time ?? 0; Close(); _full(i.Path, t); }
    /// <summary>For testing: the repeated mouse events Windows sends while the mouse rests on the bar.</summary>
    internal async Task Nag(int ms) { for (int i = 0; i < ms / 20; i++) { _bar.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent }); await Task.Delay(20); } }
    DockPanel _foot = null!; /// <summary>Play on from here at once. The mouse can drift a little afterwards without scrubbing again.</summary>
    void Resume() { if (_v is not { Loaded: true } v || _on is null) return; if (_next is not null) Seek(); _stopped = false; _rest.Reset(); Rearm(28); v.Pause(false); }
    PT Cur() { if (_fakeAt is { } f) return f; GetCursorPos(out var p); return p; }
    void Rearm(int need) { _armed = false; _need = need; _at = Cur(); }
    double BarAt() { var p = Cur(); return _track.PointFromScreen(new Point(p.X, p.Y)).X / Math.Max(1, _track.ActualWidth); }
    /// <summary>The mouse moved on the bar. Moving along it scrubs. Crossing it, on the way to the buttons or out of the window, leaves the clip where it is.</summary>
    void OnBar()
    {
        if (_bar.IsMouseCaptured) { if (Math.Abs(Cur().X - _tap.X) > 4) _slid = true; ScrubTo(BarAt()); return; } var p = Cur(); int dx = Math.Abs(p.X - _at.X), dy = Math.Abs(p.Y - _at.Y); if (dx == 0 && dy == 0) return;
        if (!_armed) { if (dx < _need || dx < dy * 1.5) return; _armed = true; Light(); } else if (dx <= dy) { if (dy > 5) _at = p; return; }
        _at = p; ScrubTo(BarAt());
    }
    PT _tap; bool _slid; long _last; [DllImport("user32")] static extern uint GetDoubleClickTime();
    /// <summary>Clicks are taken straight from Windows, like on the picture. The window never asks to be activated, because that makes the main window think it was left and closes this one before the click counts.</summary>
    IntPtr Direct(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        if (m == 0x21) { handled = true; return 3; } if (m is not (0x201 or 0x203) || _edit() || _on is null || HwndSource.FromHwnd(h)?.CompositionTarget is not { } ct) return 0;
        var p = ct.TransformFromDevice.Transform(new Point((short)(l.ToInt64() & 0xFFFF), (short)((l.ToInt64() >> 16) & 0xFFFF))); bool bar = false; for (var o = _win!.InputHitTest(p) as DependencyObject; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o)) { if (o is System.Windows.Controls.Primitives.ButtonBase) return 0; if (o == _bar) bar = true; }
        handled = true; double f = _win.TranslatePoint(p, _track).X / Math.Max(1, _track.ActualWidth); Log.Write($"preview click bar={bar} at={f:0.000} loaded={_v?.Loaded} clip={_on.Name}"); if (bar) OpenAt(f); else Go(); return 0;
    }
    double? _late;
    /// <summary>View tab: pressing the bar opens the clip at that spot, at once, so a hand that moves a little never turns the click into a drag. Pressed before the clip has loaded, it opens as soon as it has.</summary>
    void OpenAt(double f) { if (_on is not { } i) return; if (_v is not { Loaded: true, Duration: > 0 } v) { _late = f; return; } double t = Math.Clamp(f, 0, 1) * Math.Max(0, v.Duration - 0.05); Close(); _full(i.Path, t); }
    /// <summary>For testing: rest on the bar, press, slide some pixels, let go.</summary>
    internal string BarSpot() { var a = _track.PointToScreen(new Point(0, _track.ActualHeight / 2)); var b = _track.PointToScreen(new Point(_track.ActualWidth, 0)); return $"bar={a.X:0},{a.Y:0},{b.X:0}"; } internal async Task Press(double f, int slide, bool glide) { if (glide) await Glide(Math.Max(0, f - 0.2), 0.6, f, 0.6, true); else { var q = _track.PointToScreen(new Point(f * _track.ActualWidth, 0)); _fakeAt = new PT { X = (int)q.X, Y = (int)q.Y }; } void Do(RoutedEvent r) => _bar.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = r }); Do(UIElement.MouseLeftButtonDownEvent); var a = _fakeAt!.Value; _fakeAt = new PT { X = a.X + slide, Y = a.Y }; if (Open) OnBar(); await Task.Delay(60); Do(UIElement.MouseLeftButtonUpEvent); _fakeAt = null; }
    /// <summary>Edit tab: the bar was let go. Two quick clicks add the clip, anything else plays on from here.</summary>
    void BarUp() { if (!_slid && Add2()) return; Resume(); Light(); }
    /// <summary>While editing, the second of two quick clicks adds the clip to the timeline.</summary>
    bool Add2() { if (!_edit() || _on is not { } i) return false; long now = Environment.TickCount64; if (now - _last > GetDoubleClickTime()) { _last = now; return false; } _last = 0; Close(); _add(i.Path); return true; }
    internal void TapBar(double f) { if (!_edit()) { OpenAt(f); return; } _tap = Cur(); _slid = false; ScrubTo(f); BarUp(); }
    /// <summary>The bar grows and lights up while the mouse is on it.</summary>
    void Light()
    {
        bool on = _bar.IsMouseOver || _bar.IsMouseCaptured || _fakeAt is not null, go = _armed && on; _bar.Background = Ui.B(on ? "#22395A" : "#1A2334"); double h = on ? 7 : 4, d = on ? 15 : 11; _rail.Height = _fill.Height = h; _rail.CornerRadius = _fill.CornerRadius = new CornerRadius(h / 2); _dot.Width = _dot.Height = d; _dot.CornerRadius = new CornerRadius(d / 2);
        _arrows.Foreground = _hint.Foreground = on ? Brushes.White : Ui.B("#A9B6CC"); _hint.Text = _slim ? _edit() ? "Move to scrub" : "Click to open there" : _edit() ? go ? "Scrubbing" : "Move along this bar to scrub" : go ? "Click to open it here" : "Move to scrub, click to open there"; Draw();
    }
    /// <summary>For testing: move the mouse from one spot to another. Across is 0 to 1 along the bar, down is 0 to 1 through its strip.</summary>
    internal async Task Glide(double x0, double y0, double x1, double y1, bool stay)
    {
        for (int i = 0; i <= 20; i++) { double f = i / 20.0; var q = _track.PointToScreen(new Point((x0 + (x1 - x0) * f) * _track.ActualWidth, 0)); var y = _bar.PointToScreen(new Point(0, (y0 + (y1 - y0) * f) * _bar.ActualHeight)); _fakeAt = new PT { X = (int)q.X, Y = (int)y.Y }; if (i == 0) { Rearm(10); Light(); } else OnBar(); await Task.Delay(12); }
        if (!stay) { _fakeAt = null; _armed = false; Light(); }
    }
    /// <summary>For testing: a click on the blank space.</summary>
    internal void ClickBlank() => _foot.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
    void Load(FileItem i) { _stopped = false; _sound = null; _next = _aim = _late = null; _go.Content = _edit() ? "Add to timeline" : "Open"; _say.Text = _edit() ? _slim ? "Double-click to add" : "Double-click to add to the timeline" : "Click anywhere to open"; _go.ToolTip = _edit() ? "Or double-click the clip" : "Or click the clip in the list"; _rest.Reset(); Rearm(10); Light(); Sound(); _v?.Load(i.Path, 0, true); }
    void Show()
    {
        if (_want is not { IsDir: false, Audio: false } i || _row is not { IsVisible: true } row || Window.GetWindow(row) is null && PresentationSource.FromVisual(row) is null || Application.Current.MainWindow is not { } owner) return; if (i == _on) return;
        if (_win is null) Build(owner); _on = i; _name.Text = Caps.Up(i.Name); _time.Text = ""; Place(row, owner); Load(i); _away = 0; if (!_win!.IsVisible) { _win.Show(); Motion.In((FrameworkElement)_bar.Parent, 0, 0, 120); } _watch.Start();
    }
    /// <summary>Just beside the list, level with the clip, and always inside the window.</summary>
    void Place(FrameworkElement row, Window owner)
    {
        double k = VisualTreeHelper.GetDpi(owner).DpiScaleX; var a = row.PointToScreen(new Point(row.ActualWidth, 0)); var root = (FrameworkElement)owner.Content; var tl = root.PointToScreen(new Point()); var br = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
        double W = (br.X - tl.X) / k, H = (br.Y - tl.Y) / k, x = a.X / k + 2, y = a.Y / k - 30;
        // The size follows the window: full size in a large one, smaller in a small one, and never wider than the room beside the list.
        bool small = Small(); if (Edge() is { } side) x = Math.Max(x, side / k + 4); double s = Math.Min(1, Math.Min(W / 1240, H / 700)), room = br.X / k - x, w = Math.Min(VW * s, room - 10); if (small) w = Math.Max(120, Math.Min(Math.Clamp(Math.Min(W * 0.24, H * 0.42), 150, 300), room - 10)); else { w = Math.Min(Math.Max(w, 210), Math.Min(W - 20, (H - 14 - 122) * VW / VH)); } w = Math.Round(Math.Max(w, 120));
        if (_host.Width != w) { _host.Width = _all.Width = w; _host.Height = Math.Round(w * VH / VW); _snd.Visibility = w < 300 ? Visibility.Collapsed : Visibility.Visible; _slim = w < 250; _go.Visibility = _slim ? Visibility.Collapsed : Visibility.Visible; Light(); } var box = (FrameworkElement)_win!.Content; box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); double h = box.DesiredSize.Height; x = Math.Min(x, Math.Max(tl.X / k, br.X / k - w - 10)); y = Math.Clamp(y, tl.Y / k + 6, Math.Max(tl.Y / k + 6, br.Y / k - h - 8)); _win.Left = x; _win.Top = y; Dispatcher.CurrentDispatcher.BeginInvoke(() => { if (_win is { IsVisible: true }) { SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x13); Draw(); } }, DispatcherPriority.Loaded);
    }
    public void ScrubTo(double f) { if (_v is not { Loaded: true, Duration: > 0 } v) return; _stopped = false; _rest.Restart(); _next = Math.Clamp(f, 0, 1) * Math.Max(0, v.Duration - 0.05); if (!v.Paused) v.Pause(true); if (!v.Seeking) Seek(); Draw(); }
    /// <summary>One jump at a time, always to the newest spot, so fast moves never pile up.</summary>
    void Seek() { if (_next is not { } t || _v is null) return; _next = null; _aim = t; Seeks++; _v.Seek(t); }
    void Draw() { if (_v is not { Duration: > 0 } v) return; double t = _next ?? v.Time, w = _track.ActualWidth; double x = Math.Clamp(t / v.Duration, 0, 1) * w; _fill.Width = x; _dot.Margin = new Thickness(Math.Clamp(x - _dot.Width / 2, 0, Math.Max(0, w - _dot.Width)), 0, 0, 0); var s = Ui.Time(t) + " / " + Ui.Time(v.Duration) + ""; if (_time.Text != s) _time.Text = s; }
    void Watch()
    {
        if (_late is { } f0 && _v is { Loaded: true, Duration: > 0 }) { OpenAt(f0); return; } Draw(); if (_mute != !(_sound ?? !Busy())) Sound(); if (_v is { Paused: true, Loaded: true } && !_stopped && _next is null && !_v.Seeking && !_bar.IsMouseCaptured && _rest.ElapsedMilliseconds > 320) { _rest.Reset(); Rearm(5); _v.Pause(false); Light(); } // carry on playing once the mouse rests
        if (Fake || _bar.IsMouseCaptured) return; if (_row is not { IsVisible: true }) { Close(); return; } GetCursorPos(out var p); GetWindowRect(Handle, out var r); const int m = 14; bool on = _row.IsMouseOver || p.X >= r.L - m && p.X <= r.R + m && p.Y >= r.T - m && p.Y <= r.B + m || OnWay(p, r) || Ui.MenuOpen; _away = on ? 0 : _away + 1; if (_away >= 10) Close();
    }
    /// <summary>On the way across the list from the clip to its preview.</summary>
    bool OnWay(PT p, RC r) { if (Edge() is null || PresentationSource.FromVisual(_row!) is null) return false; var a = _row!.PointToScreen(new Point()); var b = _row.PointToScreen(new Point(_row.ActualWidth, _row.ActualHeight)); return p.X >= a.X && p.X <= r.L && p.Y >= a.Y - 6 && p.Y <= b.Y + 6; }
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; } [StructLayout(LayoutKind.Sequential)] struct RC { public int L, T, R, B; }
    [DllImport("user32")] static extern bool GetCursorPos(out PT p); [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f); [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RC r); [DllImport("user32")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int i); [DllImport("user32")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v); [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
}
