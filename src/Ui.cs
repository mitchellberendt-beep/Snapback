using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Snapback;

public static class Ui
{
    /// <summary>A colour that follows the theme.</summary>
    public static Brush B(string hex) { if (Application.Current?.Dispatcher.CheckAccess() != true) return Fix(hex); if (_follow.TryGetValue(hex, out var k)) return k; var b = new SolidColorBrush(); System.Windows.Data.BindingOperations.SetBinding(b, SolidColorBrush.ColorProperty, new System.Windows.Data.Binding("C") { Source = Tone.Of(hex) }); return _follow[hex] = b; }
    static readonly Dictionary<string, Brush> _follow = [];
    /// <summary>Read a template written as text, with its colours made to follow the theme.</summary>
    public static object Xaml(string x) => System.Windows.Markup.XamlReader.Parse(System.Text.RegularExpressions.Regex.Replace(x, "(Foreground|Background|BorderBrush|Value|Fill)='(#[0-9A-Fa-f]{6,8})'", m => { string k = "hue" + m.Groups[2].Value[1..]; var r = Application.Current.Resources; if (!r.Contains(k)) r[k] = B(m.Groups[2].Value); return $"{m.Groups[1].Value}='{{StaticResource {k}}}'"; }));
    /// <summary>A colour that stays the same in every theme, for things drawn on video, on clips, or as a signal.</summary>
    public static Brush Fix(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFrom(hex)!; b.Freeze(); return b; }
    public static Brush R(string key) => (Brush)Application.Current.Resources[key];
    public static readonly Brush[] TrackColor = [B("#7F9CF5"), B("#58B889"), B("#E0A458"), B("#C27FD8"), B("#E07A6B"), B("#8A93A3"), B("#8A93A3"), B("#8A93A3")];
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static string Time(double t, bool ms = false) { if (double.IsNaN(t) || t < 0) t = 0; int h = (int)(t / 3600), m = (int)(t / 60) % 60, s = (int)t % 60; var r = h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}"; return ms ? r + $".{(int)(t * 100) % 100:00}" : r; }

    public static MenuItem Item(string icon, string text, string? key, Action? act, bool enabled = true, bool check = false)
    {
        var m = new MenuItem { Header = text, InputGestureText = key ?? "", IsEnabled = enabled && (act is not null), Icon = new TextBlock { Text = check ? "\uE73E" : icon, FontFamily = Icons, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center } };
        if (act is not null) m.Click += (_, _) => act(); return m;
    }
    public static MenuItem Sub(string icon, string text, IEnumerable<object> items) { var m = Item(icon, text, null, () => { }); foreach (var i in items) m.Items.Add(i); return m; }
    /// <summary>During automated checks, keep small windows behind whatever the user is doing.</summary>
    public static void Behind(Popup p) { if (Environment.GetEnvironmentVariable("SNAPBACK_TEST") == "1" && p.Child is { } c && PresentationSource.FromVisual(c) is HwndSource s) { SetWindowPos(s.Handle, -2, 0, 0, 0, 0, 0x13); SetWindowPos(s.Handle, 1, 0, 0, 0, 0, 0x13); } }
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint f);
    public static bool MenuOpen { get; private set; }
    public static void Popup(IEnumerable<object> items) { var c = new ContextMenu(); foreach (var i in items) c.Items.Add(i); c.Placement = PlacementMode.MousePoint; c.Opened += (_, _) => Motion.In(c, 0, -5, 110); c.Closed += (_, _) => MenuOpen = false; MenuOpen = true; c.IsOpen = true; }

    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
    public static void DarkTitle(Window w) { var h = new WindowInteropHelper(w).EnsureHandle(); var c = Theme.Bg; int on = Theme.IsLight ? 0 : 1, col = c.B << 16 | c.G << 8 | c.R; DwmSetWindowAttribute(h, 20, ref on, 4); DwmSetWindowAttribute(h, 35, ref col, 4); }

    public static Window Dialog(Window owner, string title, double width)
    {
        var w = new Window { Owner = owner, Title = title, Width = width, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.CanResize, MinWidth = width * 0.75, MinHeight = 170, MaxHeight = SystemParameters.WorkArea.Height, FontFamily = Caps.Font, ShowInTaskbar = false, Background = R("Bg"), Foreground = R("Fg") };
        w.SourceInitialized += (_, _) => { DarkTitle(w); if (w.Content is FrameworkElement { Tag: not "pinned" } c and not ScrollViewer) { w.Content = null; w.Content = new ScrollViewer { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; } }; w.Loaded += (_, _) => Motion.In(w.Content as FrameworkElement, 0, 10, 140); w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); }; return w;
    }
    public static Button Btn(string text, Action a, bool primary = false) { var b = new Button { Content = text, Style = (Style)Application.Current.Resources[primary ? "Primary" : "Flat"], Margin = new Thickness(6, 0, 0, 0) }; if (!primary) b.Background = R("Raised"); if (text == "···") { b.Content = Mark("\uE712", "", 14); Say(b, "More"); } else if (text.StartsWith('+')) { b.Content = Mark("\uE710", text[1..].Trim()); Say(b, text[1..].Trim()); } b.Click += (_, _) => a(); return b; }
    static void Say(DependencyObject o, string name) => System.Windows.Automation.AutomationProperties.SetName(o, name);
    /// <summary>An icon with a word behind it.</summary>
    public static StackPanel Mark(string icon, string text, double size = 12) { var s = new StackPanel { Orientation = Orientation.Horizontal }; s.Children.Add(new TextBlock { Text = icon, FontFamily = Icons, FontSize = size, VerticalAlignment = VerticalAlignment.Center }); if (text != "") s.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(size * 0.55, 0, 0, 0) }); return s; }
    static readonly Dictionary<string, Brush> _badge = new();
    /// <summary>A vivid icon tile that marks a real tool, as opposed to a small convenience button.</summary>
    public static Border Badge(string icon, string from, string to, double size = 24)
    {
        if (!_badge.TryGetValue(from + to, out var b)) { b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), 45); b.Freeze(); _badge[from + to] = b; }
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28), Background = b, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = icon, FontFamily = Icons, FontSize = size * 0.58, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    }
    public static StackPanel Tool(string icon, string text, string from, string to, double size = 24, double font = 14)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal }; var b = Badge(icon, from, to, size); b.Margin = new Thickness(0, 0, 8, 0); s.Children.Add(b); s.Children.Add(new TextBlock { Text = text, FontSize = font, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center }); return s;
    }
    public static TextBlock Text(string s, bool dim = false, double size = 14) => new() { Text = s, Foreground = R(dim ? "Dim" : "Fg"), FontSize = Math.Max(12.5, size), FontFamily = size >= 16 ? Big : Caps.Font, TextWrapping = TextWrapping.Wrap };
    /// <summary>The same letters, drawn for large sizes.</summary>
    public static readonly FontFamily Big = new("Segoe UI Variable Display, Segoe UI");
    /// <summary>What an empty place says: a picture, a title, what will show up there, and a button when there is something to do.</summary>
    public static StackPanel Empty(string icon, string title, string text, Button? go = null)
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center }; var ring = new Border { Width = 104, Height = 104, CornerRadius = new CornerRadius(52), Background = R("Card"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16), Child = new Border { Width = 70, Height = 70, CornerRadius = new CornerRadius(35), Background = R("OnG"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = icon, FontFamily = Icons, FontSize = 28, Foreground = R("Fg"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } }; s.Children.Add(ring);
        var a = Text(title, false, 18); a.FontWeight = FontWeights.SemiBold; var b = Text(text, true); foreach (var x in new[] { a, b }) { x.TextAlignment = TextAlignment.Center; x.Margin = new Thickness(0, 0, 0, 5); s.Children.Add(x); } if (text == "") b.Visibility = Visibility.Collapsed; if (go is not null) { go.HorizontalAlignment = HorizontalAlignment.Center; go.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(go); } return s;
    }

    /// <summary>Ask for a line of text. Returns null if cancelled.</summary>
    public static string? Ask(Window owner, string title, string label, string value)
    {
        string? result = null; var w = Dialog(owner, title, 460); var box = new TextBox { Text = value, Margin = new Thickness(0, 8, 0, 14), FontSize = 14 };
        var s = new StackPanel { Margin = new Thickness(18) }; s.Children.Add(Text(label, true)); s.Children.Add(box);
        var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; void Ok() { result = box.Text; w.Close(); }
        r.Children.Add(Btn("Cancel", w.Close)); r.Children.Add(Btn("Save", Ok, true)); s.Children.Add(r); w.Content = s;
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ok(); } }; w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); }; w.ShowDialog(); return result;
    }
    public static bool Confirm(Window owner, string title, string text, string yes)
    {
        bool ok = false; var w = Dialog(owner, title, 430); var s = new StackPanel { Margin = new Thickness(18) }; s.Children.Add(Text(text));
        var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) }; var y = Btn(yes, () => { ok = true; w.Close(); }, true); y.IsDefault = true;
        r.Children.Add(Btn("Cancel", w.Close)); r.Children.Add(y); s.Children.Add(r); w.Content = s; w.ShowDialog(); return ok;
    }
}

/// <summary>The little picture that follows the mouse along the scrub bar.</summary>
public sealed class HoverPreview
{
    readonly Popup _p; readonly Image _img = new() { Width = 192, Height = 108, Stretch = Stretch.Uniform }; readonly TextBlock _t = new() { Foreground = Brushes.White, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
    string? _path; double _want = -1;
    public HoverPreview(UIElement target)
    {
        var s = new StackPanel(); s.Children.Add(_img); s.Children.Add(_t);
        _p = new Popup { PlacementTarget = target, Placement = PlacementMode.Relative, AllowsTransparency = true, IsHitTestVisible = false, Child = new Border { Background = Ui.B("#0B0E15"), BorderBrush = Ui.B("#3C4860"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = s } };
    }
    public void Show(string? path, double t, double dur, double x, double width)
    {
        _t.Text = Ui.Time(t, true); _p.HorizontalOffset = Math.Clamp(x - 97, 0, Math.Max(0, width - 194)); _p.VerticalOffset = -140; _p.IsOpen = true;
        if (path is null || !Paths.IsVideo(path)) { _img.Visibility = Visibility.Collapsed; _p.VerticalOffset = -32; return; }
        _img.Visibility = Visibility.Visible; double step = Math.Max(0.5, dur / 90), q = Math.Min(Math.Round(t / step) * step, Math.Max(0, dur - 0.1));
        if (path == _path && q == _want) return; if (path != _path) _img.Source = null; _path = path; _want = q; Load(path, q);
    }
    async void Load(string path, double q) { var b = await Thumbs.Get(path, q); if (_path == path && _want == q && b is not null) _img.Source = b; }
    public void Hide() => _p.IsOpen = false;
}

/// <summary>Playback position bar with a selectable range.</summary>
public sealed class ScrubBar : FrameworkElement
{
    public string? Path; double _dur, _pos; bool _drag; readonly HoverPreview _hover; double _hx = -1;
    public double? In, Out;
    public event Action<double, bool>? Scrub; public event Action<double>? Menu;
    public ScrubBar() { _hover = new(this); Cursor = Cursors.Hand; Height = 30; ClipToBounds = false; }
    public void Update(double pos, double dur) { if (Math.Abs(pos - _pos) * ActualWidth / Math.Max(1, dur) < 0.3 && dur == _dur) return; _pos = pos; _dur = dur; InvalidateVisual(); }
    double T(double x) => Math.Clamp((x - 8) / Math.Max(1, ActualWidth - 16), 0, 1) * _dur; double X(double t) => 8 + (_dur > 0 ? t / _dur : 0) * (ActualWidth - 16);
    static readonly Brush Back = Ui.B("#262E3E"), Fill = Ui.R("AccentG"), Sel = Ui.B("#E0A458"), Knob = Ui.B("#FFFFFF");
    protected override void OnRender(DrawingContext d)
    {
        d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); double y = ActualHeight / 2, h = IsMouseOver ? 6 : 4, w = Math.Max(0, ActualWidth - 16);
        d.DrawRoundedRectangle(Back, null, new Rect(8, y - h / 2, w, h), 2, 2); d.DrawRoundedRectangle(Fill, null, new Rect(8, y - h / 2, Math.Max(0, X(_pos) - 8), h), 2, 2);
        if (In is not null || Out is not null) { double a = X(In ?? 0), b = X(Out ?? _dur); d.DrawRectangle(Sel, null, new Rect(a, y + 6, Math.Max(1, b - a), 3)); d.DrawRectangle(Sel, null, new Rect(a - 1, y - 8, 2, 17)); d.DrawRectangle(Sel, null, new Rect(b - 1, y - 8, 2, 17)); }
        d.DrawEllipse(Knob, null, new Point(X(_pos), y), 6.5, 6.5);
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (_dur <= 0) return; _drag = true; CaptureMouse(); Scrub?.Invoke(T(e.GetPosition(this).X), false); }
    protected override void OnMouseMove(MouseEventArgs e) { double x = e.GetPosition(this).X; if (x == _hx) return; _hx = x; if (_dur <= 0) return; _hover.Show(Path, T(x), _dur, x, ActualWidth); if (_drag) Scrub?.Invoke(T(x), false); InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!_drag) return; _drag = false; ReleaseMouseCapture(); Scrub?.Invoke(T(e.GetPosition(this).X), true); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hx = -1; _hover.Hide(); InvalidateVisual(); }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { _hover.Hide(); Menu?.Invoke(T(e.GetPosition(this).X)); e.Handled = true; }
}
