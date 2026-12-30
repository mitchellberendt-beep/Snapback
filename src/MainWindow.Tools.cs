using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>Crop, transitions and effects.</summary>
public partial class MainWindow
{
    string _tool = ""; bool _fxAll; string? _fxOne; bool _keepShape = true; readonly List<Action> _follow = []; readonly Dictionary<string, ToggleButton> _toolBtn = new(); readonly Dictionary<string, DateTime> _last = new();
    KeyStrip Strip = null!; TextBlock _cropName = null!; Button _easeBtn = null!, _delKey = null!, _keysDone = null!; ToggleButton _segClip = null!, _segAll = null!;

    /// <summary>Do something now, but no more often than every few milliseconds, and always finish on the newest value.</summary>
    void Live(string key, Action a, int ms = 33) { if (!_last.TryGetValue(key, out var t) || (DateTime.Now - t).TotalMilliseconds >= ms) { _last[key] = DateTime.Now; a(); } Soon(key, () => { _last[key] = DateTime.Now; a(); }, ms); }
    /// <summary>Remember a change that only affects how things look, without disturbing the players.</summary>
    void Touch() { _p.Edited = true; Eng?.Redraw(); Line.InvalidateVisual(); Strip.InvalidateVisual(); Soon("touch", () => { _h.Commit(_p); SaveProject(); }, 350); }

    void SetTool(string t)
    {
        if (t != "fx") _fxOne = null; if (t.Length == 0 && _tool.Length > 0 && Eng is not null) { Eng.Compare = false; Eng.Redraw(); } if (_tool == "crop" && t != "crop") CloseCrop(); if (_tool == "fx" && t != "fx") { _fx = null; if (t != "crop") CropBar.Visibility = Visibility.Collapsed; } if (t != "trans" && Line.Selected is TransSel) Line.Selected = null; _tool = t; foreach (var (k, b) in _toolBtn) b.IsChecked = k == t; if (t == "crop" && Eng?.CropTarget is null) OpenCrop(null); BuildProps(); Motion.In(Props, 12, 0, 150);
    }
    void ToggleTool(string t) { if (_tool == t) { SetTool(""); return; } if (_p.Clips.Count == 0 && t != "trans") { Say("Add a clip to the timeline first."); SetTool(""); return; } _fxOne = null; if (t == "fx") _fxAll = Line.Selected is not Snapback.Clip; SetTool(t); }
    /// <summary>The clip a tool should work on: the selected one, or the one under the red line.</summary>
    Clip? Here => Line.Selected is Clip { Gap: false } c ? c : _p.Clips.Count > 0 && _p.Clips[Math.Max(0, _p.IndexAt(Eng?.Position ?? 0))] is { Gap: false } h ? h : null;

    // ------------------------------------------------------------ crop
    object? CropOf => Eng?.CropTarget; List<CropKey> CropKeys => CropOf is Clip c ? c.Crop : _p.Crop;
    // The key strip serves the crop box and any effect that is animated.
    Fx? _fx; int _fxI = -1; Clip? _fxClip; bool FxOn => _tool == "fx" && _fx is not null; bool KeysOpen => CropOf is not null || FxOn; Clip? KeyClip => FxOn ? _fxAll ? null : _fxClip : CropOf as Clip; IReadOnlyList<Pin> KeyList => FxOn ? _fx!.Keys : CropKeys;
    double KeyNow { get { double t = Eng?.Position ?? 0; return KeyClip is { } c ? c.KeyTime(Math.Clamp(t - _p.StartOf(_p.Clips.IndexOf(c)), 0, c.Length)) : t; } }
    double KeyFps => (KeyClip ?? _p.Clips.Find(c => !c.Gap))?.Fps ?? 60;
    Pin? KeyHere { get { double n = KeyNow, tol = 0.45 / KeyFps * (KeyClip is { Freeze: 0 } c ? c.Speed : 1); return KeyList.FirstOrDefault(k => Math.Abs(k.T - n) <= tol); } }
    CropBox BoxNow => CropOf is Clip c && c.Crop.Count == 0 ? c.ZoomBox : CropKey.At(CropKeys, KeyNow);

    void InitTools()
    {
        void Seg(ref ToggleButton b, string icon, string text, string tip, Action a, Panel to) { b = new ToggleButton { Style = (Style)FindResource("Flat"), Content = Ui.Tool(icon, text, "#C77DFF", "#6A3DE8", 20, 12.5), Padding = new Thickness(7, 4, 9, 4), Margin = new Thickness(0, 0, 3, 0), ToolTip = tip }; b.Click += (_, _) => a(); to.Children.Add(b); }
        var bar = new DockPanel { LastChildFill = false, Margin = new Thickness(8, 5, 8, 3) }; var left = new StackPanel { Orientation = Orientation.Horizontal }; bar.Children.Add(left);
        Seg(ref _segAll, "\uE81E", "Whole video", "Crop laid over the entire timeline, across every clip", () => OpenCrop(null), left); Seg(ref _segClip, "\uE7A8", "One clip", "Crop only the clip under the red line", () => { if (Here is { } c) OpenCrop(c); else { Say("Move the red line onto a clip first."); BuildCropBar(); } }, left);
        _cropName = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.R("Dim"), FontSize = 12, Margin = new Thickness(6, 0, 0, 0), MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis }; left.Children.Add(_cropName);
        var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); bar.Children.Add(right);
        Button Ic(string icon, string tip, Action a) { var b = new Button { Style = (Style)FindResource("Icon"), Content = icon, FontSize = 16, ToolTip = tip }; b.Click += (_, _) => a(); right.Children.Add(b); return b; }
        Ic("\uE892", "Previous key", () => JumpKey(-1)); var add = new Button { Style = (Style)FindResource("Primary"), Content = new TextBlock { Text = "◆  Add key", FontWeight = FontWeights.SemiBold }, FontSize = 12.5, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(2, 0, 2, 0), ToolTip = "Pin the settings as they are right here  (A)" }; add.Click += (_, _) => AddKey(); right.Children.Add(add); Ic("\uE893", "Next key", () => JumpKey(1)); _delKey = Ic("\uE74D", "Remove this key  (Delete)", DeleteKey);
        _easeBtn = new Button { Style = (Style)FindResource("Flat"), FontSize = 12, Margin = new Thickness(4, 0, 4, 0), ToolTip = "How it moves on to the next key" }; _easeBtn.Click += (_, _) => EaseMenu(); right.Children.Add(_easeBtn); Ic("\uE71F", "Show more time  (mouse wheel)", () => Strip.Zoom(1 / 1.8)); Ic("\uE8A3", "Zoom in, down to single frames  (mouse wheel)", () => Strip.Zoom(1.8)); Ic("\uE9A6", "Show the whole length", () => Strip.Fit());
        _keysDone = Ui.Btn("Done", () => SetTool("")); right.Children.Add(_keysDone);
        Strip = new KeyStrip(); Strip.Scrub += Drag; Strip.Changed += Touch; Strip.Picked += BuildCropBar; Strip.Menu += _ => EaseMenu(); Strip.Add += t => { Eng?.Scrub(t, true); AddKey(); };
        var grip = new Thumb { Height = 7, Cursor = Cursors.SizeNS, ToolTip = "Drag to make the keyframe strip taller or shorter", Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Thumb'><Grid Background='#1C2433'><Border Width='44' Height='3' CornerRadius='1.5' Background='#5B7299'/></Grid></ControlTemplate>") }; Strip.Height = Math.Clamp(Settings.Current.StripHeight, 56, 260);
        grip.DragDelta += (_, e) => Strip.Height = Math.Clamp(Strip.Height - e.VerticalChange, 56, Math.Max(56, Math.Min(260, EditStage.ActualHeight - 330))); grip.DragCompleted += (_, _) => { S.StripHeight = Strip.Height; S.Save(); }; CropBar.Children.Add(grip); CropBar.Children.Add(bar); CropBar.Children.Add(Strip);
        EditA.Press += CropDown; EditA.MouseMoved += CropMove; EditA.Release += CropUp; EditA.Wheel += (_, d) => { if (CropOf is null) return; var b = BoxNow; double f = Math.Pow(0.9993, d); SetBox(Sized(b, b.W * f, b.H * f)); }; EditA.CursorFor = CropCursor;
        Line.ClipTool += (c, t) => { if (t == "crop") { if (_tool == "crop" && CropOf == c) { SetTool(""); return; } OpenCrop(c); } else { _fxAll = false; _fxOne = null; if (_tool == "fx") BuildProps(); else SetTool("fx"); } }; Line.OverTool += (t, k) => { if (t == "crop") { OpenCrop(null); Strip.Selected = k as Pin; BuildCropBar(); return; }
            var f = k as Fx ?? _p.Fx.Find(x => k is FxKey q && x.Keys.Contains(q)); _fxAll = true; if (_tool == "crop") SetTool(""); _fxOne = f?.Type; Line.Selected = k as Pin; if (_tool != "fx") SetTool("fx"); if (f is { Keys.Count: > 0 }) { _fx = f; BuildProps(); FxBar(true); Strip.Selected = k as Pin; BuildCropBar(); } else BuildProps(); };
    }
    void OpenCrop(Clip? c)
    {
        if (Eng is null) return; _fx = null; if (_p.NoCrop) { _p.NoCrop = false; Say("Crops are back on"); } if (Eng.Playing) Eng.Pause(); if (c is not null)
        {
            Line.Selected = c; int i = _p.Clips.IndexOf(c); double a = _p.StartOf(i), b = a + c.Length; if (Eng.Position < a || Eng.Position >= b - 0.5 / c.Fps) Eng.Scrub(Math.Min(a + c.Over, b), true);
            if (c.Crop.Count == 0 && c.Zoom > 1.001) { c.Crop.Add(new CropKey { T = c.In, Box = c.ZoomBox }); c.Zoom = 1; }
        }
        Eng.CropTarget = (object?)c ?? _p; Line.CropOn = Eng.CropTarget; Line.ShowOver = c is null; EditA.Grab = true; CropBar.Visibility = Visibility.Visible; Strip.Selected = null; BindStrip(); Strip.Fit(); Line.Refresh(); BuildHeads(); if (_tool != "crop") SetTool("crop"); else BuildProps(); BuildCropBar();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Strip.Fit);
    }
    void CloseCrop() { if (Eng is not null) Eng.CropTarget = null; Line.CropOn = null; Line.ShowOver = false; EditA.Grab = false; CropBar.Visibility = Visibility.Collapsed; if (Line.Selected is CropKey) Line.Selected = null; Line.Refresh(); BuildHeads(); }
    void BindStrip()
    {
        if (FxOn) Strip.Use(_fx!.Keys); else Strip.Use(CropKeys); Strip.Fps = KeyFps; if (KeyClip is { } c) { double a = _p.StartOf(_p.Clips.IndexOf(c)); Strip.Fps = c.Fps / (c.Freeze > 0 ? 1 : 1); Strip.From = a; Strip.To = a + c.Length; Strip.ToTime = k => a + c.KeyLocal(k); Strip.ToKey = t => c.KeyTime(t - a); } else { Strip.From = 0; Strip.To = _p.Length; Strip.ToTime = k => k; Strip.ToKey = t => t; }
        Strip.Position = Eng?.Position ?? 0; Strip.InvalidateVisual();
    }
    /// <summary>After undo or a different project, point the crop tools at the matching clip again.</summary>
    void Rebind(object? was, int index) { if (_tool != "crop") return; if (was is Snapback.Clip) { if (index >= 0 && index < _p.Clips.Count && !_p.Clips[index].Gap) Eng!.CropTarget = _p.Clips[index]; else { SetTool(""); return; } } else Eng!.CropTarget = _p; Line.CropOn = Eng.CropTarget; BindStrip(); BuildCropBar(); }
    void BuildCropBar()
    {
        if (!KeysOpen) return; bool one = CropOf is Snapback.Clip; _segAll.IsChecked = !one; _segClip.IsChecked = one; _segAll.Visibility = _segClip.Visibility = FxOn || _cw is not null ? Visibility.Collapsed : Visibility.Visible; _cropName.Visibility = _cw is null || FxOn ? Visibility.Visible : Visibility.Collapsed; _keysDone.Visibility = _cw is null ? Visibility.Visible : Visibility.Collapsed; _cropName.FontWeight = FxOn ? FontWeights.SemiBold : FontWeights.Normal; _cropName.Text = FxOn ? FxDef.Of(_fx!.Type)!.Name + (_fxAll ? ", whole video" : ", this clip") : CropOf is Clip c ? Caps.Up(System.IO.Path.GetFileNameWithoutExtension(c.Path)) : ""; var k = Strip.Selected ?? KeyHere; _delKey.IsEnabled = k is not null; _delKey.Opacity = k is null ? 0.35 : 1;
        var g = k ?? KeyList.LastOrDefault(x => x.T <= KeyNow); _easeBtn.IsEnabled = g is not null; _easeBtn.Content = g is null ? "Movement" : CropKey.Name(g.Ease) + "  ▾"; Strip.InvalidateVisual();
    }
    void EaseMenu() { var k = Strip.Selected ?? KeyHere ?? KeyList.LastOrDefault(x => x.T <= KeyNow); if (k is null) return; Ui.Popup(Enum.GetValues<Ease>().Select(e => (object)Ui.Item("", CropKey.Name(e), null, () => { k.Ease = e; Touch(); BuildCropBar(); }, true, k.Ease == e)).Append(new Separator()).Append(Ui.Item("\uE74D", "Remove this key", "Del", () => { Strip.Selected = k; DeleteKey(); }))); }
    Pin AddKey()
    {
        if (KeyHere is { } h) { Strip.Selected = h; BuildCropBar(); return h; } var prev = KeyList.LastOrDefault(x => x.T <= KeyNow); if (FxOn) { var (a, b) = _fx!.At(KeyNow); var n = new FxKey { T = KeyNow, A = a, B = b, Ease = prev?.Ease ?? Ease.Smooth }; _fx.Keys.Add(n); _fx.Keys.Sort((x, y) => x.T.CompareTo(y.T)); Strip.Selected = n; Touch(); BuildCropBar(); Soon("props", BuildProps, 300); return n; } var k = new CropKey { T = KeyNow, Box = BoxNow, Ease = prev?.Ease ?? Ease.Smooth }; if (CropOf is Clip c && c.Zoom > 1.001) c.Zoom = 1; CropKeys.Add(k); CropKeys.Sort((a, b) => a.T.CompareTo(b.T)); Strip.Selected = k; Touch(); if (CropKeys.Count == 1) { Line.Refresh(); BuildHeads(); } BuildCropBar(); return k;
    }
    void DeleteKey() { var k = Strip.Selected ?? KeyHere; if (k is null) { Say("Click a key first, then delete it."); return; } Settle(); if (FxOn && k is FxKey fk) { if (_fx!.Keys.Count == 1) (_fx.A, _fx.B) = (fk.A, fk.B); _fx.Keys.Remove(fk); Strip.Selected = null; Commit(); return; } CropKeys.Remove((CropKey)k); Strip.Selected = null; if (Line.Selected == k) Line.Selected = null; Touch(); Settle(); Line.Refresh(); BuildHeads(); BuildCropBar(); BuildProps(); }
    void JumpKey(int dir) { double n = KeyNow, e = 0.6 / KeyFps; var k = dir < 0 ? KeyList.LastOrDefault(x => x.T < n - e) : KeyList.FirstOrDefault(x => x.T > n + e); if (k is null) return; if (Eng!.Playing) Eng.Pause(); Eng.Scrub(Strip.ToTime(k.T), true); Strip.Selected = k; BuildCropBar(); }
    /// <summary>Change the crop at the red line. That moves the key there, or makes one.</summary>
    void SetBox(CropBox b)
    {
        if (Eng is null || CropOf is null) return; if (Eng.Playing) Eng.Pause(); var k = (CropKey)(KeyHere ?? AddKey()); if (Math.Abs(b.Angle) < 0.01) b = b with { X = Math.Clamp(b.X, b.W / 2, 1 - b.W / 2), Y = Math.Clamp(b.Y, b.H / 2, 1 - b.H / 2) }; else b = b with { X = Math.Clamp(b.X, 0, 1), Y = Math.Clamp(b.Y, 0, 1) };
        k.Box = b; Strip.Selected = k; Touch(); foreach (var f in _follow) f();
    }
    static CropBox Sized(CropBox b, double w, double h) { double k = Math.Max(1, Math.Max(w, h)); w /= k; h /= k; k = Math.Min(1, Math.Min(w, h) / 0.04); if (k < 1) { w /= k; h /= k; } return b with { W = Math.Min(1, w), H = Math.Min(1, h) }; }

    // ---- dragging the box on the picture
    enum G { None, Move, Size, Turn } G _g; int _gx, _gy; CropBox _b0; Point _p0;
    (double x, double y, double w, double h) CropPane()
    {
        var (w, h) = Eng!.Stage.Window; var s = Eng.Moment(); var (ow, oh) = s.Out; double ea = (double)s.W / s.H; if (CropOf is Clip c && c.H > 0) ea = (double)c.W / c.H; else if (s.Vertical && s.A is { } a) ea = a.W * a.Box.W / (a.H * a.Box.H); return Comp.Layout(w, h, ea, (double)ow / oh, true).edit;
    }
    static Point Rot(double x, double y, double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new(x * c - y * s, x * s + y * c); }
    (G g, int x, int y) CropHit(Point p)
    {
        if (CropOf is null) return default; var e = CropPane(); var b = BoxNow; var q = Rot(p.X - e.x - b.X * e.w, p.Y - e.y - b.Y * e.h, -b.Angle); double hw = b.W * e.w / 2, hh = b.H * e.h / 2, dx = Math.Abs(q.X) - hw, dy = Math.Abs(q.Y) - hh; int sx = Math.Sign(q.X), sy = Math.Sign(q.Y);
        if (Math.Abs(dx) < 13 && Math.Abs(dy) < 13) return (G.Size, sx, sy); if (Math.Abs(dx) < 8 && dy < 0) return (G.Size, sx, 0); if (Math.Abs(dy) < 8 && dx < 0) return (G.Size, 0, sy); if (dx < 0 && dy < 0) return (G.Move, 0, 0); if (dx < 46 && dy < 46) return (G.Turn, 0, 0); return default;
    }
    int CropCursor(Point p) { var (g, x, y) = _g == G.None ? CropHit(p) : (_g, _gx, _gy); return g switch { G.Move => 32646, G.Size => x == 0 ? 32645 : y == 0 ? 32644 : x == y ? 32642 : 32643, G.Turn => 32649, _ => 32512 }; }
    void CropDown(Point p) { Refocus(); Settle(); if (Eng?.Playing == true) Eng.Pause(); (_g, _gx, _gy) = CropHit(p); _b0 = BoxNow; _p0 = p; }
    void CropMove(Point p)
    {
        if (_g == G.None || CropOf is null) return; var e = CropPane(); bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt); double dx = (p.X - _p0.X) / e.w, dy = (p.Y - _p0.Y) / e.h; var b = _b0;
        if (_g == G.Move) { b = b with { X = b.X + dx, Y = b.Y + dy }; if (Math.Abs(b.X - 0.5) * e.w < 7) b = b with { X = 0.5 }; if (Math.Abs(b.Y - 0.5) * e.h < 7) b = b with { Y = 0.5 }; }
        else if (_g == G.Turn) { double cx = e.x + b.X * e.w, cy = e.y + b.Y * e.h, a = b.Angle + (Math.Atan2(p.Y - cy, p.X - cx) - Math.Atan2(_p0.Y - cy, _p0.X - cx)) * 180 / Math.PI; a = (a + 540) % 360 - 180; foreach (var q in new[] { -180, -90, 0, 90, 180 }) if (Math.Abs(a - q) < 2) a = q; b = b with { Angle = Math.Round(a, 1) }; }
        else
        {
            var q = Rot(p.X - _p0.X, p.Y - _p0.Y, -b.Angle); double w = b.W * e.w, h = b.H * e.h, m = alt ? 2 : 1, nw = _gx == 0 ? w : Math.Max(8, w + _gx * q.X * m), nh = _gy == 0 ? h : Math.Max(8, h + _gy * q.Y * m); if (_keepShape != ctrl) { double k = _gx == 0 ? nh / h : _gy == 0 ? nw / w : Math.Max(nw / w, nh / h); nw = w * k; nh = h * k; }
            var s = Sized(b, nw / e.w, nh / e.h); if (!(_keepShape != ctrl)) s = b with { W = Math.Clamp(nw / e.w, 0.04, 1), H = Math.Clamp(nh / e.h, 0.04, 1) }; var shift = alt ? new Point() : Rot(_gx * (s.W * e.w - w) / 2, _gy * (s.H * e.h - h) / 2, b.Angle); b = s with { X = b.X + shift.X / e.w, Y = b.Y + shift.Y / e.h };
        }
        SetBox(b);
    }
    void CropUp(Point p) { if (_g == G.None) return; _g = G.None; BuildCropBar(); }

    // ------------------------------------------------------------ side panels
    Panel _box = null!; // where the next row of a panel goes
    void Back(string title, string icon, string a, string b)
    {
        if (_box == _cwBox) return; var d = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; var x = new Button { Style = (Style)FindResource("Icon"), Content = "\uE711", FontSize = 13, ToolTip = "Close  (Esc)" }; x.Click += (_, _) => SetTool(""); DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); d.Children.Add(Ui.Tool(icon, title, a, b, 28, 16)); _box.Children.Add(d);
    }
    UniformGrid Tiles<T>(IEnumerable<T> l, Func<T, (string icon, string name, string a, string b, bool on, string tip)> f, Action<T> click)
    {
        var g = new UniformGrid { Columns = _box == Props || _box == _cwBox ? Math.Clamp((int)((_box.ActualWidth > 0 ? _box.ActualWidth : 560) / 80), 2, 8) : 3, Margin = new Thickness(-2, 2, -2, 0) }; foreach (var it in l)
        {
            var (icon, name, a, b, on, tip) = f(it); var s = new StackPanel(); var i = Ui.Badge(icon, a, b, 30); i.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(i); s.Children.Add(new TextBlock { Text = name, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            var t = new ToggleButton { Style = (Style)FindResource("Flat"), Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), Content = s, IsChecked = on, Margin = new Thickness(2), Padding = new Thickness(1, 7, 1, 6), ToolTip = tip }; t.Click += (_, _) => { t.IsChecked = on; click(it); }; g.Children.Add(t);
        }
        _box.Children.Add(g); return g;
    }
    double KeyTimeOf(Clip? c) { double t = Eng?.Position ?? 0; return _fxAll || c is null || _p.Clips.IndexOf(c) is var i && i < 0 ? t : c.KeyTime(Math.Clamp(t - _p.StartOf(i), 0, c.Length)); }
    TextBlock Note(string s, double top = 4) { var t = Ui.Text(s, true, 12); t.Margin = new Thickness(0, top, 0, 4); _box.Children.Add(t); return t; }
    void Wide(string text, Action a, double top = 8) { var b = new Button { Style = (Style)FindResource("Flat"), Background = Ui.R("Raised"), Content = text, FontSize = 12.5, Margin = new Thickness(0, top, 0, 0) }; b.Click += (_, _) => a(); _box.Children.Add(b); }
    void Follow(Slider s, TextBlock v, Func<double> get, Func<double, string> fmt) => _follow.Add(() => { double x = get(); if (s.IsMouseCaptureWithin || Math.Abs(s.Value - x) < 1e-6) return; bool was = _building; _building = true; s.Value = x; v.Text = fmt(x); _building = was; });

    void CropPanel()
    {
        Back("Crop", "\uE7A8", "#C77DFF", "#6A3DE8"); Note(CropOf is Snapback.Clip ? "Drag the box on the main picture, or use these. Only this clip changes." : "Drag the box on the picture. This lies over the whole video, across every cut.", 0);
        (Slider, TextBlock) S(string label, double min, double max, Func<double> get, Func<double, string> fmt, Action<double> set, double? snap, double reset) { var r = Slide(label, min, max, get(), fmt, v => set(v), snap, reset, false); Follow(r.Item1, r.Item2, get, fmt); return r; }
        S("Zoom", 1, 8, () => 1 / Math.Max(BoxNow.W, BoxNow.H), v => v <= 1.004 ? "Whole picture" : $"{v:0.00}×", v => { var b = BoxNow; double k = 1 / v / Math.Max(b.W, b.H); SetBox(b with { W = Math.Min(1, b.W * k), H = Math.Min(1, b.H * k) }); }, null, 1);
        S("Left / right", 0, 1, () => BoxNow.X, v => $"{v * 100:0}%", v => SetBox(BoxNow with { X = v }), 0.5, 0.5); S("Up / down", 0, 1, () => BoxNow.Y, v => $"{v * 100:0}%", v => SetBox(BoxNow with { Y = v }), 0.5, 0.5); S("Rotate", -180, 180, () => BoxNow.Angle, v => $"{v:0.0}°", v => SetBox(BoxNow with { Angle = v }), 0, 0);
        var ks = new CheckBox { Content = "Keep the picture's shape", IsChecked = _keepShape, FontSize = 13, Margin = new Thickness(0, 12, 0, 0), Focusable = false, ToolTip = "Turn off to pull the sides separately. The picture then gets black bars. Holding Ctrl while dragging does the opposite." }; ks.Click += (_, _) => _keepShape = ks.IsChecked == true; _box.Children.Add(ks);
        Wide("Show the whole picture here", () => SetBox(CropBox.Full), 12); if (CropKeys.Count > 0) Wide("Remove all keys", () => { CropKeys.Clear(); Strip.Selected = null; Commit(); BindStrip(); }, 5);
        Note("Scrub to a moment, move the box, and a key is made there. The crop glides between keys. Scroll the mouse wheel over the keyframe strip to zoom in to single frames.", 14);
    }

    // ---- transitions
    int _cut = -1;
    /// <summary>The cut a transition would go on: the picked one, the selected clip's start, or the nearest to the red line.</summary>
    int CutHere()
    {
        if (Line.Selected is TransSel t) return _p.Clips.IndexOf(t.B); bool Ok(int i) => i > 0 && i < _p.Clips.Count && !_p.Clips[i].Gap && !_p.Clips[i - 1].Gap; double at = Eng?.Position ?? 0; return Enumerable.Range(0, _p.Clips.Count).Where(Ok).OrderBy(i => Math.Abs(_p.StartOf(i) + _p.Clips[i].Over / 2 - at)).Cast<int?>().FirstOrDefault() ?? -1;
    }
    void SampleCut(int i) { if (Eng is null || i < 1 || i >= _p.Clips.Count) return; double a = _p.StartOf(i); Eng.Sample(a - 0.6, a + _p.Clips[i].Over + 0.6); }
    void AddTrans(string id, int i = -1)
    {
        if (i < 0) i = _cut = CutHere(); if (i < 1) { Say("A transition goes between two clips that touch. Split a clip or add another one first."); return; } var b = _p.Clips[i]; bool was = b.Over > 0; bool quick = was && b.Trans == "fastfade" && b.Over < 0.2; double len = Trans.Of(id).Length; if (!_p.Join(i, id, !was || quick || id == "fastfade" ? len : 0)) { Say("These clips are too short for a transition."); return; }
        Line.Selected = new TransSel(b); Commit(_p.StartOf(i)); if (_tool != "trans") SetTool("trans"); SampleCut(i);
    }
    void RemoveTrans(Clip b) { b.Over = 0; b.Trans = "fade"; b.Sound = null; Line.Selected = null; Commit(_p.StartOf(_p.Clips.IndexOf(b))); }
    void TransPanel()
    {
        Back("Transitions", "\uE8AB", "#FF8A5B", "#E0336B"); _cut = CutHere(); bool can = _cut > 0; var b = can ? _p.Clips[_cut] : null!; bool has = can && b.Over > 0;
        Note(!can ? "Put two clips side by side, then pick one of these to join them. They overlap by themselves for half a second." : has ? $"At {Ui.Time(_p.StartOf(_cut), true)}. Pick a different one any time." : $"Pick one for the cut at {Ui.Time(_p.StartOf(_cut), true)}. You can also drag one clip over another.", 0);
        if (has)
        {
            Slide("Length", 0.05, 2, b.Over, v => $"{v:0.00} s", v => { b.Over = Math.Max(1, Math.Round(v * b.Fps)) / b.Fps; Live("trans", () => { _p.Tidy(); Eng?.Rebuild(); Eng?.Scrub(_p.StartOf(_p.Clips.IndexOf(b)) + b.Over / 2, false); Line.Refresh(); }); }, null, Trans.Of(b.Trans).Length);
            var now = b.Sound ?? Trans.Of(b.Trans).Sound; var w = new WrapPanel { Margin = new Thickness(-2, 3, 0, 0) }; var h = Ui.Text("Sound", false, 12.5); h.Margin = new Thickness(0, 9, 0, 0); _box.Children.Add(h);
            foreach (var (id, name) in new[] { ("", "None"), ("whoosh", "Whoosh"), ("deep", "Deep whoosh"), ("soft", "Soft swish"), ("flip", "Double flip"), ("hit", "Hit"), ("glitch", "Glitch") }) { var t = new ToggleButton { Style = (Style)FindResource("Flat"), Content = name, IsChecked = now == id, FontSize = 12, Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(1) }; t.Click += (_, _) => { b.Sound = id; Commit(); SampleCut(_p.Clips.IndexOf(b)); }; w.Children.Add(t); } _box.Children.Add(w);
            if (now.Length > 0) Slide("Sound volume", 0, 1.5, b.SoundVol, v => $"{v * 100:0}%", v => b.SoundVol = v, 0.8, 0.8);
            var row = new UniformGrid { Columns = 2, Margin = new Thickness(-2, 9, -2, 4) }; Button B(string s, Action a) { var x = new Button { Style = (Style)FindResource("Flat"), Background = Ui.R("Raised"), Content = s, FontSize = 12.5, Margin = new Thickness(2) }; x.Click += (_, _) => a(); return x; } row.Children.Add(B("Play it", () => SampleCut(_p.Clips.IndexOf(b)))); row.Children.Add(B("Remove", () => RemoveTrans(b))); _box.Children.Add(row);
        }
        Tiles(Trans.All, t => (t.Icon, t.Name, t.From, t.To, has && b.Trans == t.Id, t.Sound.Length > 0 ? t.Name + ", with sound" : t.Name), t => AddTrans(t.Id));
        if (has && _p.Clips.Count > 2) Wide("Use this one at every cut", () => { for (int i = 1; i < _p.Clips.Count; i++) if (_p.Clips[i] != b && _p.Join(i, b.Trans, 0)) { _p.Clips[i].Sound = b.Sound; _p.Clips[i].SoundVol = b.SoundVol; } Commit(); });
    }

    // ---- effects
    /// <summary>Put the red line on the clip whose effect is being animated.</summary>
    void EnterClip() { if (Eng is null || KeyClip is not { } c) return; double a = _p.StartOf(_p.Clips.IndexOf(c)), b = a + c.Length; if (Eng.Position < a || Eng.Position >= b - 0.5 / c.Fps) Eng.Scrub(Math.Min(a + c.Over, b), true); }
    /// <summary>Change an effect. Once it has keys, the change goes into the key at the red line, or a new one there.</summary>
    void SetFx(Fx f, double? a, double? b)
    {
        if (_p.NoFx) { _p.NoFx = false; BuildHeads(); Say("Effects are back on"); } if (f.Keys.Count == 0) { f.A = a ?? f.A; f.B = b ?? f.B; return; } if (Eng?.Playing == true) Eng.Pause(); if (_fx != f) { _fx = f; FxBar(true); Soon("props", BuildProps, 300); } EnterClip();
        var k = (FxKey)(KeyHere ?? AddKey()); k.A = a ?? k.A; k.B = b ?? k.B; Strip.Selected = k; BuildCropBar();
    }
    void Animate(Fx f) { Settle(); if (Eng?.Playing == true) Eng.Pause(); _fx = f; EnterClip(); AddKey(); Commit(); FxBar(true); Say("First key set. Move the red line, then change a slider."); }
    void StopAnimating(Fx f) { Settle(); _fx = f; (f.A, f.B) = f.At(KeyNow); f.Keys.Clear(); Strip.Selected = null; Commit(); }
    void FxBar(bool fit = false)
    {
        if (!FxOn) { if (CropOf is null) CropBar.Visibility = Visibility.Collapsed; return; } fit |= CropBar.Visibility != Visibility.Visible; CropBar.Visibility = Visibility.Visible; BindStrip(); BuildCropBar(); if (fit) { Strip.Fit(); Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Strip.Fit); }
    }
    void FxPanel()
    {
        var one = _fxAll && _fxOne is not null ? _p.Fx.Find(f => f.Type == _fxOne) : null; if (one is null) _fxOne = null; if (one is not null) { var od = FxDef.Of(one.Type)!; Back(od.Name, od.Icon, od.From, od.To); Note("Over the whole video", 0); } else Back("Effects", "\uE790", "#FFB04B", "#E0336B"); var c = Here; if (c is null) _fxAll = true; var seg = new UniformGrid { Columns = 2, Margin = new Thickness(-2, 0, -2, 4) };
        foreach (var (all, t, tip) in new[] { (false, "This clip", "Only the selected clip"), (true, "Whole video", "Laid over every clip, like an adjustment layer") }) { var b = new ToggleButton { Style = (Style)FindResource("Flat"), Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), Content = new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, FontSize = 12.5 }, IsChecked = _fxAll == all, Margin = new Thickness(2), ToolTip = tip, IsEnabled = all || c is not null }; b.Click += (_, _) => { _fxAll = all; BuildProps(); }; seg.Children.Add(b); } if (one is null) _box.Children.Add(seg);
        if (!_fxAll && _box != _cwBox) Note(Caps.Up(System.IO.Path.GetFileNameWithoutExtension(c!.Path)), 0).TextTrimming = TextTrimming.CharacterEllipsis; var l = _fxAll ? _p.Fx : c!.Fx; var home = _box;
        // The strip shows the animated effect that was used last.
        var was = _fx; if (one is not null && _fx != one) { _fx = one.Keys.Count > 0 ? one : null; _fxI = l.IndexOf(one); } bool moved = _fxClip != c; _fxClip = c; if (_fx is null || !l.Contains(_fx) || _fx.Keys.Count == 0) { _fx = l.ElementAtOrDefault(_fxI) is { Keys.Count: > 0 } s ? s : one is not null ? null : l.Find(f => f.Keys.Count > 0); Strip.Selected = null; } _fxI = _fx is null ? _fxI : l.IndexOf(_fx); FxBar(_fx != was || moved);
        foreach (var f in one is null ? l.ToList() : [one])
        {
            if (FxDef.Of(f.Type) is not { } d) continue; var card = new StackPanel(); var bd = new Border { Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 7, 9, 9), Margin = new Thickness(0, 4, 0, 2), Child = card }; if (f == _fx) bd.BorderBrush = Ui.B("#E0A458"); home.Children.Add(bd); var top = new DockPanel();
            Button I(string icon, string tip, Action a) { var b = new Button { Style = (Style)FindResource("Icon"), Content = icon, FontSize = 12.5, ToolTip = tip }; b.Click += (_, _) => a(); DockPanel.SetDock(b, Dock.Right); top.Children.Add(b); return b; }
            I("\uE711", "Remove", () => { l.Remove(f); Commit(); }); I(f.On ? "\uE7B3" : "\uED1A", f.On ? "Switch off for a moment" : "Switch on", () => { f.On = !f.On; Commit(); }); if (l.IndexOf(f) > 0) I("\uE74A", "Apply earlier", () => { int i = l.IndexOf(f); (l[i], l[i - 1]) = (l[i - 1], l[i]); Commit(); }); top.Children.Add(Ui.Tool(d.Icon, d.Name, d.From, d.To, 24, 13)); card.Children.Add(top); card.Opacity = f.On ? 1 : 0.5;
            _box = card; double At() => KeyTimeOf(c); var r1 = Slide(d.A.Label, d.A.Min, d.A.Max, f.At(At()).a, d.A.Fmt, v => SetFx(f, v, null), d.A.Min < 0 ? 0 : null, d.A.Def); Follow(r1.Item1, r1.Item2, () => f.At(At()).a, d.A.Fmt); if (d.B is { } p2) { var r2 = Slide(p2.Label, p2.Min, p2.Max, f.At(At()).b, p2.Fmt, v => SetFx(f, null, v), null, p2.Def); Follow(r2.Item1, r2.Item2, () => f.At(At()).b, p2.Fmt); }
            var kr = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false }; Button K(string t, string tip, Action a, bool right = false) { var b = new Button { Style = (Style)FindResource("Flat"), Background = Ui.R("Raised"), Content = t, FontSize = 12, Padding = new Thickness(9, 3, 9, 4), ToolTip = tip }; b.Click += (_, _) => a(); if (right) DockPanel.SetDock(b, Dock.Right); kr.Children.Add(b); return b; }
            if (f.Keys.Count == 0) K("◆  Animate", "Let this effect change over time with keyframes", () => Animate(f)); else { var kb = K($"◆  {f.Keys.Count} key{(f.Keys.Count == 1 ? "" : "s")}", "Show these keys on the strip under the picture", () => { _fx = f; BuildProps(); FxBar(true); }); kb.Foreground = Ui.B("#F0BC78"); K("Stop animating", "Remove the keys and keep the look at the red line", () => StopAnimating(f), true); } card.Children.Add(kr); _box = home;
        }
        if (one is not null) { Wide("All effects on the whole video", () => { _fxOne = null; BuildProps(); }, 12); return; } var add = Ui.Text(l.Count == 0 ? "Pick an effect" : "Add another", false, 13); add.FontWeight = FontWeights.SemiBold; add.Margin = new Thickness(0, 12, 0, 0); _box.Children.Add(add);
        Tiles(FxDef.All, d => (d.Icon, d.Name, d.From, d.To, l.Any(f => f.Type == d.Id), d.Name), d => { if (l.Find(f => f.Type == d.Id) is { } have) l.Remove(have); else { l.Add(d.New()); Used(d.Id); _p.NoFx = false; } Commit(); });
        if (l.Count > 0) Wide("Remove all effects here", () => { l.Clear(); Commit(); });
    }
}
