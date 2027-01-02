using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Snapback;

/// <summary>One colour that follows the theme. Everything painted with it changes at once.</summary>
public sealed class Tone(string hex, string role) : INotifyPropertyChanged
{
    readonly Color _from = (Color)ColorConverter.ConvertFromString(hex); Color? _c; public Color C => _c ??= Theme.Map(_from, role); public event PropertyChangedEventHandler? PropertyChanged;
    static readonly Dictionary<string, Tone> All = []; static readonly Lock L = new();
    public static Tone Of(string hex, string role = "") { lock (L) { if (!All.TryGetValue(hex + role, out var t)) All[hex + role] = t = new(hex, role); return t; } }
    public static void Redo() { Tone[] l; lock (L) l = [.. All.Values]; foreach (var t in l) { var n = Theme.Map(t._from, t.Role); if (t._c == n) continue; t._c = n; t.PropertyChanged?.Invoke(t, new(nameof(C))); } }
    string Role => role;
}
/// <summary>A theme colour in XAML: a tone for a gradient stop, or a whole brush.</summary>
public sealed class ToneExtension : MarkupExtension { public string Hex { get; set; } = "#000000"; public string Role { get; set; } = ""; public override object ProvideValue(IServiceProvider s) => Tone.Of(Hex, Role); }
public sealed class HueExtension : MarkupExtension { public string Hex { get; set; } = "#000000"; public override object ProvideValue(IServiceProvider s) => Ui.B(Hex); }

/// <summary>
/// The colours of the whole program. Every colour is written down once, as it looks in the standard theme, and turned into the chosen theme from there:
/// greys go onto a scale from the background to the text, the blues take the accent, and other colours keep their hue. Text is nudged until it is readable.
/// </summary>
public static class Theme
{
    public sealed record Look(string Id, string Name, string Bg, string Accent);
    public static readonly Look[] Dark = [new("", "Snapback", "#0A0E17", "#4FB3D9"), new("graphite", "Graphite", "#17181B", "#A9B8CC"), new("violet", "Violet", "#120D20", "#A78BFA"), new("forest", "Forest", "#0B1510", "#4CC38A"), new("ember", "Ember", "#1A100C", "#FF8A5B"), new("black", "Pitch black", "#000000", "#5CC4F0"), new("contrast", "High contrast", "#000000", "#FFD400")];
    public static readonly Look[] Light = [new("day", "Daylight", "#F3F6FB", "#1C7FC0"), new("paper", "Paper", "#F6F0E4", "#B5622B"), new("mint", "Mint", "#EFF7F2", "#1E8A5C"), new("rose", "Rose", "#FBF0F4", "#C43E74")];
    public static IEnumerable<Look> Looks => Dark.Concat(Light);
    static Color Hex(string s) => (Color)ColorConverter.ConvertFromString(s); static readonly Color BgD = Hex("#0A0E17"), AcD = Hex("#4FB3D9");
    static bool _plain = true; public static Color Bg { get; private set; } = BgD; public static Color Accent { get; private set; } = AcD; public static Color Fg { get; private set; } = Hex("#E8EAED"); public static bool IsLight { get; private set; }

    public static (string bg, string accent) Chosen(Settings s) => s.Theme == "custom" ? (s.ThemeBg, s.ThemeAccent) : Looks.FirstOrDefault(l => l.Id == s.Theme) is { } k ? (k.Bg, k.Accent) : (Dark[0].Bg, Dark[0].Accent);
    public static void Start(Settings s) { var (b, a) = Chosen(s); Set(b, a); }
    public static void Apply(Settings s) { Start(s); Show(); }
    public static void Show(string bg, string accent) { Set(bg, accent); Show(); }
    static void Show()
    {
        Tone.Redo(); Mode(); foreach (Window w in Application.Current.Windows) { Ui.DarkTitle(w); foreach (var v in Drawn(w)) v.InvalidateVisual(); }
    }
    static IEnumerable<FrameworkElement> Drawn(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is Timeline or KeyStrip or ScrubBar) yield return (FrameworkElement)c; foreach (var x in Drawn(c)) yield return x; } }
#pragma warning disable WPF0001
    public static void Mode() { var m = IsLight ? ThemeMode.Light : ThemeMode.Dark; if (Application.Current.ThemeMode != m) Application.Current.ThemeMode = m; }
#pragma warning restore WPF0001
    static void Set(string bg, string accent)
    {
        try { Bg = Hex(bg); Accent = Hex(accent); } catch { Bg = BgD; Accent = AcD; } Bg = Color.FromRgb(Bg.R, Bg.G, Bg.B); Accent = Color.FromRgb(Accent.R, Accent.G, Accent.B); _plain = Bg == BgD && Accent == AcD;
        Color pale = Hex("#E8EAED"), ink = Hex("#14171D"); if (_plain) { Fg = pale; IsLight = false; return; } if (Bg == Colors.Black) pale = Hex("#F2F4F7"); IsLight = Contrast(Bg, ink) > Contrast(Bg, pale); Fg = IsLight ? ink : pale; if (Contrast(Fg, Bg) < 7) Fg = IsLight ? Colors.Black : Colors.White;
    }

    public static Color Map(Color c, string role)
    {
        if (_plain) return role == "onpri" ? Colors.White : c; var (h, s, l) = Hsl(c); byte a = c.A;
        if (role == "onpri") return Contrast(Colors.White, Blue(Hex("#1F93C4"))) >= Contrast(Hex("#101318"), Blue(Hex("#1F93C4"))) ? Colors.White : Hex("#101318");
        if (role == "pri") { var on = Map(c, "onpri"); return Nudge(Blue(c), on == Colors.White ? Colors.Black : Colors.White, on, 4.5); }
        if (role == "text") return Nudge(Blue(c), Fg, Bg, 4.5);
        if (role == "on" && IsLight) return Nudge(Mix(Bg, Blue(Hex(c.R < 0x30 ? "#4FB3D9" : "#7F9CF5")), 0.34), Bg, Fg, 7); if (role == "on") return Nudge(Mix(Bg, Blue(c), IsLight ? 0.3 : 0.45), Bg, Fg, 5.5);
        if (role == "sel" && IsLight) { var t = Mix(Bg, Blue(Hex("#4FB3D9")), a > 0x50 ? 0.36 : 0.16); return t; } if (role is "tint" or "sel") { var t = Blue(c); return Color.FromArgb(a, t.R, t.G, t.B); }
        if (role == "card" && IsLight) return Color.FromArgb(a > 0x18 ? (byte)0xF6 : (byte)0xD0, 255, 255, 255);
        if (role == "edge" && IsLight) return Color.FromArgb(a > 0x18 ? (byte)0x18 : (byte)0x3A, 0x1E, 0x2A, 0x40);
        int chroma = Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)); bool grey = chroma < 14 || chroma <= 72 && h is >= 195 and <= 242; Color r;
        if (grey)
        {
            double t = (l - 0.065) / 0.855; if (IsLight && t is > 0 and < 0.6) t = t < 0.3 ? t * 0.62 : 0.186 + (t - 0.3) * 1.38; if (t < 0) { if (a < 255) return IsLight ? Color.FromArgb((byte)(a * 0.18), 0, 0, 0) : c; r = Mix(Bg, IsLight ? Colors.White : Colors.Black, Math.Min(1, -t * 9) * (IsLight ? 0.4 : 1)); }
            else { r = Mix(Bg, Fg, Math.Min(1, t)); if (t < 0.6) r = Mix(r, Accent, 0.05); if (t > 0.6 && a == 255) r = Nudge(r, Fg, Bg, 4.6); } return Color.FromArgb(a, r.R, r.G, r.B);
        }
        if (a < 255) return IsLight ? Color.FromArgb((byte)Math.Min(255, a * 1.9), c.R, c.G, c.B) : c; if (l < 0.25) return Mix(Bg, FromHsl(h, 0.7, 0.5), 0.2); if (IsLight && l > 0.66) { for (double q = 0.5; q > 0.1; q -= 0.01) if (Contrast(FromHsl(h, Math.Min(s, 0.95), q), Mix(Bg, c, 0.35)) >= 4.8) return FromHsl(h, Math.Min(s, 0.95), q); return Fg; } return Nudge(c, Fg, Bg, l > 0.66 ? 7 : 3.2); // the pale ones are used for words
    }
    /// <summary>One of the standard blues, moved to the accent. The step between two blues becomes the same step between two accents.</summary>
    static Color Blue(Color c) { var (h, s, l) = Hsl(c); var (ah, a_s, al) = Hsl(Accent); return FromHsl((ah + (h - 197) * 0.8 + 360) % 360, Math.Clamp(s * a_s / 0.64, 0, 1), Math.Clamp(l + (al - 0.58) * 0.7, 0.05, 0.95)); }
    static Color Nudge(Color c, Color to, Color against, double want) { for (int i = 0; i <= 20; i++) { var x = Mix(c, to, i / 20.0); if (Contrast(x, against) >= want) return x; } return to; }
    public static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
    public static double Contrast(Color a, Color b) { static double Y(Color c) { static double F(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B); } double p = Y(a), q = Y(b); return (Math.Max(p, q) + 0.05) / (Math.Min(p, q) + 0.05); }
    public static (double h, double s, double l) Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn, l = (mx + mn) / 2; if (d < 1e-6) return (0, 0, l);
        double h = mx == r ? (g - b) / d + (g < b ? 6 : 0) : mx == g ? (b - r) / d + 2 : (r - g) / d + 4; return (h * 60, d / (1 - Math.Abs(2 * l - 1)), l);
    }
    public static Color FromHsl(double h, double s, double l) { double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2; var (r, g, b) = ((int)(h / 60) % 6) switch { 0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x) }; byte B(double v) => (byte)Math.Round(Math.Clamp(v + m, 0, 1) * 255); return Color.FromRgb(B(r), B(g), B(b)); }
    public static string Str(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    /// <summary>What the user should know about two colours, or nothing when they work well together.</summary>
    public static string Warn(string bg, string accent)
    {
        Color b, a; try { b = Hex(bg); a = Hex(accent); } catch { return "That isn't a colour. Use # and six letters or digits, like #4FB3D9."; }
        double text = Math.Max(Contrast(b, Colors.Black), Contrast(b, Colors.White)), c = Contrast(a, b);
        return c < 3 ? "These two colors are close, so buttons and highlights will be hard to see. Text in the accent color is adjusted to stay readable." : text < 6 ? "This mid-tone background leaves little contrast, so text will be less crisp. A darker or lighter one reads better." : "";
    }
}

/// <summary>Settings, Colors: ready-made themes and your own two colours, shown live in the whole program while you choose.</summary>
public sealed class ColorsWindow
{
    readonly Window _w; readonly Settings _s = Settings.Current; string _id, _bg, _ac; bool _keep, _quiet; readonly List<(Border b, string id)> _tiles = []; readonly TextBlock _warn; readonly Picker _pb, _pa;
    public static ColorsWindow? Now;
    public ColorsWindow(Window owner)
    {
        Now = this; _id = _s.Theme; (_bg, _ac) = Theme.Chosen(_s); _w = Ui.Dialog(owner, "Colors", 640); var p = new StackPanel { Margin = new Thickness(18) };
        void Group(string name, IEnumerable<Theme.Look> looks) { var t = Ui.Text(name, false, 14); t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(0, p.Children.Count > 0 ? 14 : 0, 0, 6); p.Children.Add(t); var g = new WrapPanel(); p.Children.Add(g); foreach (var l in looks) g.Children.Add(Tile(l)); }
        Group("Dark", Theme.Dark); Group("Light", Theme.Light); var h = Ui.Text("Your own", false, 14); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 14, 0, 6); p.Children.Add(h);
        var two = new Grid(); two.ColumnDefinitions.Add(new()); two.ColumnDefinitions.Add(new() { Width = new GridLength(16) }); two.ColumnDefinitions.Add(new()); _pb = new("Background", _bg, c => Own(c, _ac)); _pa = new("Accent", _ac, c => Own(_bg, c)); Grid.SetColumn(_pa, 2); two.Children.Add(_pb); two.Children.Add(_pa); p.Children.Add(two);
        _warn = Ui.Text("", false, 12.5); _warn.Foreground = Ui.B("#F7CE6E"); _warn.Margin = new Thickness(0, 10, 0, 0); _warn.MinHeight = 34; p.Children.Add(_warn);
        var note = Ui.Text("The green, yellow and red of the sound levels never change. The colors of the replay and recording signs are in Settings, under Capture.", true, 12); p.Children.Add(note);
        var d = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false }; var reset = Ui.Btn("Back to the standard look", () => Pick("")); reset.Margin = new Thickness(0); d.Children.Add(reset); var ok = Ui.Btn("Save", Save, true); DockPanel.SetDock(ok, Dock.Right); var no = Ui.Btn("Cancel", _w.Close); DockPanel.SetDock(no, Dock.Right); d.Children.Add(ok); d.Children.Add(no); p.Children.Add(d); _w.Content = p; Mark();
        _w.Closed += (_, _) => { Now = null; if (!_keep) Theme.Apply(_s); };
    }
    public void Ask() => _w.ShowDialog(); public void Save() { _keep = true; _s.Theme = _id; if (_id == "custom") (_s.ThemeBg, _s.ThemeAccent) = (_bg, _ac); _s.Save(); _w.Close(); } public void Close() => _w.Close(); public FrameworkElement Page => (FrameworkElement)_w.Content;
    Border Tile(Theme.Look l)
    {
        Color bg = (Color)ColorConverter.ConvertFromString(l.Bg), ac = (Color)ColorConverter.ConvertFromString(l.Accent), fg = Theme.Contrast(bg, Colors.White) > Theme.Contrast(bg, Colors.Black) ? Colors.White : Colors.Black; static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        var s = new StackPanel(); s.Children.Add(new TextBlock { Text = l.Name, Foreground = B(fg), FontSize = 12.5, FontWeight = FontWeights.SemiBold }); var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) }; bar.Children.Add(new Border { Width = 34, Height = 9, CornerRadius = new CornerRadius(4.5), Background = B(ac) }); bar.Children.Add(new Border { Width = 46, Height = 9, CornerRadius = new CornerRadius(4.5), Background = B(Theme.Mix(bg, fg, 0.25)), Margin = new Thickness(5, 0, 0, 0) }); s.Children.Add(bar);
        var t = new Border { Width = 136, Padding = new Thickness(10, 8, 10, 10), Margin = new Thickness(0, 0, 10, 8), CornerRadius = new CornerRadius(9), Background = B(bg), BorderThickness = new Thickness(2), Child = s, Cursor = Cursors.Hand, Focusable = true }; t.MouseLeftButtonUp += (_, _) => Pick(l.Id); t.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Pick(l.Id); e.Handled = true; } }; _tiles.Add((t, l.Id)); return t;
    }
    public void Pick(string id) { var l = Theme.Looks.First(x => x.Id == id); _id = id; (_bg, _ac) = (l.Bg, l.Accent); _quiet = true; _pb.Show(_bg); _pa.Show(_ac); _quiet = false; Theme.Show(_bg, _ac); Mark(); }
    public void Own(string bg, string ac) { if (_quiet) return; _id = "custom"; _bg = bg; _ac = ac; Theme.Show(bg, ac); Mark(); }
    void Mark() { foreach (var (b, id) in _tiles) b.BorderBrush = id == _id ? Ui.R("Accent") : Ui.R("CardLine"); _warn.Text = Theme.Warn(_bg, _ac); }

    /// <summary>One colour: a field for how strong and how bright, a strip for the hue, and the code for exact colours.</summary>
    internal sealed class Picker : StackPanel
    {
        readonly Action<string> _say; double _h, _s, _v; readonly Border _sw; readonly TextBox _box; readonly Area _f, _b; bool _own;
        public Picker(string name, string at, Action<string> say)
        {
            _say = say; var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; _sw = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) }; top.Children.Add(_sw); var t = Ui.Text(name); t.VerticalAlignment = VerticalAlignment.Center; _box = new TextBox { Width = 104, FontSize = 12.5 }; DockPanel.SetDock(_box, Dock.Right); top.Children.Add(_box); top.Children.Add(t); Children.Add(top);
            _f = new Area(d => { double w = _f!.ActualWidth, h = _f.ActualHeight; var r = new Rect(0, 0, w, h); d.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, Hsv(_h, 1, 1), 0), null, r, 6, 6); d.DrawRoundedRectangle(new LinearGradientBrush(Colors.Transparent, Colors.Black, 90), null, r, 6, 6); d.DrawEllipse(null, new Pen(Brushes.Black, 3), new Point(_s * w, (1 - _v) * h), 6, 6); d.DrawEllipse(null, new Pen(Brushes.White, 1.6), new Point(_s * w, (1 - _v) * h), 6, 6); }, (x, y) => { _s = x; _v = 1 - y; Tell(); }) { Height = 104 }; Children.Add(_f);
            _b = new Area(d => { double w = _b!.ActualWidth, h = _b.ActualHeight; var g = new LinearGradientBrush { EndPoint = new Point(1, 0) }; for (int i = 0; i <= 6; i++) g.GradientStops.Add(new(Hsv(i * 60 % 360, 1, 1), i / 6.0)); d.DrawRoundedRectangle(g, null, new Rect(0, 0, w, h), 6, 6); d.DrawRectangle(Brushes.White, new Pen(Brushes.Black, 1), new Rect(Math.Clamp(_h / 360 * w - 2, 0, w - 4), 0, 4, h)); }, (x, _) => { _h = Math.Min(359.9, x * 360); Tell(); }) { Height = 16, Margin = new Thickness(0, 8, 0, 0) }; Children.Add(_b);
            _box.TextChanged += (_, _) => { if (_own) return; try { var c = (Color)ColorConverter.ConvertFromString(_box.Text.Trim()); Take(c); Draw(); _say(Theme.Str(c)); } catch { } }; _box.LostFocus += (_, _) => Put(); Show(at);
        }
        public void Show(string c) { Take((Color)ColorConverter.ConvertFromString(c)); Draw(); Put(); }
        void Take(Color c) { double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)); var h = Theme.Hsl(c).h; if (mx - mn > 0.001) _h = h; _s = mx == 0 ? 0 : (mx - mn) / mx; _v = mx; }
        void Tell() { Draw(); Put(); _say(Theme.Str(Hsv(_h, _s, _v))); } void Put() { _own = true; _box.Text = Theme.Str(Hsv(_h, _s, _v)); _own = false; } void Draw() { _sw.Background = new SolidColorBrush(Hsv(_h, _s, _v)); _f.InvalidateVisual(); _b.InvalidateVisual(); }
        static Color Hsv(double h, double s, double v) { double l = v * (1 - s / 2); return Theme.FromHsl(h, l is <= 0 or >= 1 ? 0 : (v - l) / Math.Min(l, 1 - l), l); }
        sealed class Area(Action<DrawingContext> draw, Action<double, double> at) : FrameworkElement
        {
            protected override void OnRender(DrawingContext d) => draw(d); void Go(MouseEventArgs e) { var p = e.GetPosition(this); at(Math.Clamp(p.X / ActualWidth, 0, 1), Math.Clamp(p.Y / ActualHeight, 0, 1)); }
            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Go(e); } protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Go(e); } protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
        }
    }
}
