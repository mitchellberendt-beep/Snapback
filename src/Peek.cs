using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Snapback;

/// <summary>Plays a few short moments of a clip inside its own picture while the mouse is over it.</summary>
public static class Preview
{
    const int H = 136, Fps = 12, Keep = 12;
    sealed class Reel { public readonly List<BitmapSource> Frames = []; public volatile bool Done; public CancellationTokenSource Stop = new(); }
    static readonly Dictionary<string, Reel> Reels = new(StringComparer.OrdinalIgnoreCase); static readonly List<string> Order = [];
    static readonly DispatcherTimer Wait = new() { Interval = TimeSpan.FromMilliseconds(220) }, Run = new() { Interval = TimeSpan.FromMilliseconds(1000.0 / Fps) };
    static FileItem? _on; static Reel? _reel; static int _at; public static int Shown { get; private set; }
    static Preview() { Wait.Tick += (_, _) => { Wait.Stop(); Begin(); }; Run.Tick += (_, _) => Next(); }

    public static void Over(FileItem? i)
    {
        if (i == _on) return; Off(); if (i is null || i.IsDir || i.Audio || !Settings.Current.HoverPreview || FF.Ffmpeg is null) return; _on = i; Wait.Start();
    }
    static void Off()
    {
        Wait.Stop(); Run.Stop(); _on?.Show(null); _on = null; if (_reel is { Done: false } r) { r.Stop.Cancel(); foreach (var k in Reels.Where(x => x.Value == r).Select(x => x.Key).ToList()) { Reels.Remove(k); Order.Remove(k); } } _reel = null;
    }
    static void Begin()
    {
        if (_on is not { } i) return; _at = -1; Shown = 0; if (!Reels.TryGetValue(i.Path, out var r))
        {
            Reels[i.Path] = r = new(); Order.Add(i.Path); while (Order.Count > Keep) { Reels.Remove(Order[0]); Order.RemoveAt(0); } var reel = r; var p = i.Path; _ = Task.Run(() => Load(p, reel));
        }
        _reel = r; Run.Start();
    }
    static void Next()
    {
        if (_on is null || _reel is not { } r) return; BitmapSource? f; lock (r.Frames) { int n = r.Frames.Count; if (n == 0) return; if (_at + 1 < n) _at++; else if (r.Done) _at = 0; else return; f = r.Frames[_at]; } Shown++; _on.Show(f);
    }
    static async Task Load(string path, Reel r)
    {
        try
        {
            var m = await MediaInfo.Probe(path); if (!m.HasVideo || m.Duration <= 0) return; int w = Math.Clamp((int)Math.Round((double)H * m.Width / m.Height / 2) * 2, 2, 480), size = w * H * 3; double d = m.Duration;
            var parts = d < 6 ? new[] { (0.0, Math.Min(d, 4)) } : new[] { 0.12, 0.36, 0.6, 0.84 }.Select(k => (d * k, 1.3)).ToArray();
            foreach (var (at, len) in parts)
            {
                if (r.Stop.IsCancellationRequested) return; var p = FF.Start(FF.Ffmpeg!, ["-v", "error", "-threads", "3", "-ss", Mpv.N(at), "-t", Mpv.N(len), "-i", path, "-an", "-sn", "-vf", $"fps={Fps},scale={w}:{H}:flags=fast_bilinear", "-f", "rawvideo", "-pix_fmt", "bgr24", "-"], ProcessPriorityClass.Idle);
                using var kill = r.Stop.Token.Register(() => { try { p.Kill(true); } catch { } });
                try
                {
                    _ = p.StandardError.ReadToEndAsync(); var s = p.StandardOutput.BaseStream; var buf = new byte[size];
                    while (await s.ReadAtLeastAsync(buf, size, false) == size) { var b = BitmapSource.Create(w, H, 96, 96, PixelFormats.Bgr24, null, buf, w * 3); b.Freeze(); lock (r.Frames) r.Frames.Add(b); }
                }
                finally { FF.Done(p); }
            }
        }
        catch (Exception e) { if (!r.Stop.IsCancellationRequested) Log.Write("preview: " + e.Message); }
        finally { r.Done = true; }
    }
}

/// <summary>A small window beside a folder with its newest clips, shown while the mouse rests on it.</summary>
public sealed class FolderPeek
{
    const int Max = 6;
    readonly Popup _pop = new() { AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Right, HorizontalOffset = -4, VerticalOffset = -8 }; readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(380) }, _watch = new() { Interval = TimeSpan.FromMilliseconds(90) };
    readonly ListBox _list; readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis }, _sub = Ui.Text("", true, 11); readonly Image _icon = new() { Width = 26, Height = 26, Margin = new Thickness(0, 0, 9, 0) }; readonly Border _box; readonly Action<string> _go;
    FileItem? _dir; FrameworkElement? _row; int _away, _gen; public bool Fake;
    public bool Open => _pop.IsOpen; public int Count => _list.Items.Count;
    public FolderPeek(Action<ListBox> wire, Action<string> go)
    {
        _go = go; _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Focusable = false, Padding = new Thickness(0), ItemTemplate = (DataTemplate)XamlReader.Parse(GameRow.Card), ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse($"<ItemsPanelTemplate {Explorer.NS}><UniformGrid Columns='3'/></ItemsPanelTemplate>") };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled); ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Disabled); var st = new Style(typeof(ListBoxItem)); st.Setters.Add(new Setter(UIElement.FocusableProperty, false)); st.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)XamlReader.Parse(GameRow.Item))); _list.ItemContainerStyle = st; wire(_list);
        RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality); var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(_title); words.Children.Add(_sub); var head = new DockPanel { Margin = new Thickness(2, 0, 2, 8) }; head.Children.Add(_icon); head.Children.Add(words); head.Background = Brushes.Transparent; head.Cursor = System.Windows.Input.Cursors.Hand; head.ToolTip = "Open this folder"; head.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_dir is { } d) { Close(); _go(d.Path); } };
        var all = new StackPanel(); all.Children.Add(head); all.Children.Add(_list); _box = new Border { Background = Ui.R("Card"), BorderBrush = Ui.B("#3E5478"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(11, 10, 7, 8), Margin = new Thickness(6), Child = all, MinWidth = 210 };
        TextOptions.SetTextFormattingMode(_box, TextFormattingMode.Ideal); _pop.Child = _box; _pop.Opened += (_, _) => Ui.Behind(_pop); _wait.Tick += (_, _) => { _wait.Stop(); Show(); }; _watch.Tick += (_, _) => Watch();
    }
    public void Over(FileItem? i, FrameworkElement? row)
    {
        if (i == _dir) return; if (i is null) { if (!Open) { _wait.Stop(); _dir = null; } return; } _dir = i; _row = row; _wait.Stop(); _wait.Interval = TimeSpan.FromMilliseconds(Open ? 130 : 380); _wait.Start();
    }
    public void Close() { _wait.Stop(); _watch.Stop(); _dir = null; _gen++; _pop.IsOpen = false; }
    async void Show()
    {
        if (_dir is not { } d || _row is not { IsVisible: true } row) return; int gen = ++_gen; List<FileInfo> l; int n;
        try { (l, n) = await Task.Run(() => { var all = Library.Videos(d.Path).OrderByDescending(f => f.LastWriteTime).ToList(); return (all.Take(Max).ToList(), all.Count); }); } catch { return; } if (gen != _gen || _dir != d) return;
        _title.Text = d.Title; _sub.Text = n == 0 ? "No clips yet" : $"{n:N0} clip{(n == 1 ? "" : "s")}, newest {Explorer.When(l[0].LastWriteTime)}"; _icon.Source = d.Thumb; _icon.Visibility = d.Thumb is null ? Visibility.Collapsed : Visibility.Visible;
        _list.ItemsSource = l.Select(f => new FileItem { Path = f.FullName, Name = Path.GetFileNameWithoutExtension(f.Name), When = f.LastWriteTime, Sub = Explorer.When(f.LastWriteTime) }).ToList(); _list.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        bool was = Open; if (_pop.PlacementTarget != row) { _pop.IsOpen = false; _pop.PlacementTarget = row; } _away = 0; _pop.IsOpen = true; _watch.Start(); if (!was) Motion.In(_box, -10, 0, 140);
    }
    void Watch()
    {
        if (Fake) return; bool on = _row is { IsVisible: true, IsMouseOver: true } || _box.IsMouseOver || Ui.MenuOpen; _away = on ? 0 : _away + 1; if (_away >= 3 || _row is not { IsVisible: true }) Close();
    }
}
