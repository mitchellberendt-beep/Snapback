using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Snapback;

/// <summary>The three games with the newest clips, each as a strip of thumbnails that scrolls sideways.</summary>
public sealed class Recents : StackPanel
{
    public const double RowHeight = 114; const int PerGame = 40;
    readonly Action<ListBox> _wire; readonly Action<string> _go; readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(400) }; int _gen, _fit = 3; string? _current;
    public Recents(Action<ListBox> wire, Action<string> go)
    {
        _wire = wire; _go = go; _later.Tick += (_, _) => { _later.Stop(); Refresh(); }; Library.I.Changed += () => Dispatcher.BeginInvoke(() => { _later.Stop(); _later.Start(); }); Loaded += (_, _) => Refresh();
    }
    public IEnumerable<GameRow> Rows => Children.OfType<GameRow>();
    /// <summary>Short windows show fewer rows so the file list always keeps some space.</summary>
    public void Fit(int rows) { if (rows == _fit) return; _fit = rows; ShowRows(); }
    void ShowRows() { int i = 0; foreach (var r in Rows) r.Visibility = i++ < _fit && Settings.Current.RecentGames ? Visibility.Visible : Visibility.Collapsed; }
    public void Mark(string? path) { _current = path; foreach (var r in Rows) r.Mark(path); }

    sealed record Game(string Dir, string Title, List<FileInfo> Files);
    public async void Refresh()
    {
        int gen = ++_gen; if (!Settings.Current.RecentGames) { ShowRows(); return; }
        var games = await Task.Run(Scan); if (gen != _gen) return;
        var old = Rows.ToDictionary(r => r.Dir, StringComparer.OrdinalIgnoreCase); bool changed = !Rows.Select(r => r.Dir).SequenceEqual(games.Select(g => g.Dir), StringComparer.OrdinalIgnoreCase);
        if (changed) Children.Clear();
        foreach (var g in games)
        {
            if (!old.TryGetValue(g.Dir, out var row)) { row = new GameRow(g.Dir, _go); _wire(row.List); Motion.In(row, 0, 6, 180); }
            row.Update(g.Title, g.Files); if (changed) Children.Add(row);
        }
        ShowRows(); Mark(_current);
    }
    static List<Game> Scan()
    {
        try
        {
            var root = Settings.Current.LibraryRoot.TrimEnd('\\'); var dirs = Library.GameDirs(); var by = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (!Paths.IsVideo(f.Name)) continue; var rel = Path.GetRelativePath(root, f.FullName); int cut = rel.IndexOf('\\'); string? dir;
                // The game OBS recorded decides, matched to a folder the same way sorting does it. Clips with no known source go by the folder they are in.
                var src = (Library.I.Peek(f.FullName) ?? new ClipRecord { Game = Library.TagOf(f.Name) }) is { Played: not null } r ? Library.FolderFor(r, dirs) : null;
                dir = src is { } s && (s.exists || cut <= 0) ? s.dir : cut > 0 ? Path.Combine(root, rel[..cut]) : null;
                if (dir is null) continue; if (!by.TryGetValue(dir, out var l)) by[dir] = l = []; l.Add(f);
            }
            return by.Select(k => new Game(k.Key, TitleFor(k.Key), k.Value.OrderByDescending(f => f.LastWriteTime).Take(PerGame).ToList())).OrderByDescending(g => g.Files[0].LastWriteTime).Take(3).ToList();
        }
        catch (Exception e) { Log.Write("recent games: " + e.Message); return []; }
    }
    /// <summary>The name OBS gives the game when it is known ("SlayTheSpire2" becomes "Slay the Spire 2"), otherwise the folder's name.</summary>
    static string TitleFor(string dir)
    {
        var tag = Settings.Current.GameFolders.Where(g => g.Value.TrimEnd('\\').Equals(dir, StringComparison.OrdinalIgnoreCase)).Select(g => g.Key).FirstOrDefault(); if (tag is null) return Path.GetFileName(dir);
        return Spaced(tag);
    }
    /// <summary>"SlayTheSpire2" becomes "Slay the Spire 2".</summary>
    public static string Spaced(string tag)
    {
        var s = Regex.Replace(tag.Replace('_', ' '), @"(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])", " "); return Regex.Replace(s, @"(?<=\S )(The|Of|And|In|With|A)(?= )", m => m.Value.ToLowerInvariant()).Trim();
    }
}

public sealed class GameRow : Border
{
    public string Dir { get; } public string Title => _title.Text; public readonly ListBox List; readonly ObservableCollection<FileItem> _items = [];
    readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; readonly Button _l, _r; ScrollViewer? _sv; double _target; bool _moving;

    public GameRow(string dir, Action<string> go)
    {
        Dir = dir; Height = Recents.RowHeight - 6; Margin = new Thickness(6, 0, 6, 6); CornerRadius = new CornerRadius(8); Padding = new Thickness(8, 3, 4, 0); Background = Tint(Color.FromRgb(0x5C, 0x7A, 0x99));
        Button Arrow(string g, string tip, int d) { var b = new Button { Content = g, Style = (Style)Application.Current.Resources["Icon"], FontSize = 11, Padding = new Thickness(7, 6, 7, 6), ToolTip = tip, IsEnabled = false }; b.Click += (_, _) => Page(d); return b; }
        _l = Arrow("\uE76B", "Newer clips", -1); _r = Arrow("\uE76C", "Older clips", 1);
        var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        var name = new DockPanel(); name.Children.Add(icon); name.Children.Add(_title); var open = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = name, Padding = new Thickness(4, 3, 8, 3), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Open this game's folder" }; open.Click += (_, _) => { if (Directory.Exists(dir)) go(dir); };
        var head = new DockPanel { Height = 27, Margin = new Thickness(-4, 0, 0, 2) }; DockPanel.SetDock(_r, Dock.Right); DockPanel.SetDock(_l, Dock.Right); head.Children.Add(_r); head.Children.Add(_l); head.Children.Add(open);
        List = new ListBox { ItemsSource = _items, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Focusable = false, Padding = new Thickness(0), ItemTemplate = (DataTemplate)XamlReader.Parse(Card), ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse($"<ItemsPanelTemplate {Explorer.NS}><VirtualizingStackPanel Orientation='Horizontal'/></ItemsPanelTemplate>") };
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Hidden); ScrollViewer.SetVerticalScrollBarVisibility(List, ScrollBarVisibility.Disabled); VirtualizingPanel.SetIsVirtualizing(List, true); VirtualizingPanel.SetVirtualizationMode(List, VirtualizationMode.Recycling); VirtualizingPanel.SetScrollUnit(List, ScrollUnit.Pixel);
        var st = new Style(typeof(ListBoxItem)); st.Setters.Add(new Setter(FocusableProperty, false)); st.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)XamlReader.Parse(Item))); HoverRow.Pop(st, false); List.ItemContainerStyle = st;
        var g = new DockPanel(); DockPanel.SetDock(head, Dock.Top); g.Children.Add(head); g.Children.Add(List); Child = g;
        PreviewMouseWheel += (_, e) => { Glide(-e.Delta / 120.0 * 156); e.Handled = true; };
        List.Loaded += (_, _) => { if (_sv is not null || (_sv = FindScroll(List)) is null) return; _sv.ScrollChanged += (_, _) => Arrows(); Arrows(); };
        LoadIcon(icon);
    }
    static ScrollViewer? FindScroll(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if ((c as ScrollViewer ?? FindScroll(c)) is { } s) return s; } return null; }
    void Arrows() { if (_sv is null) return; _l.IsEnabled = _sv.HorizontalOffset > 0.5; _r.IsEnabled = _sv.HorizontalOffset < _sv.ScrollableWidth - 0.5; }

    // ---- sideways scrolling
    static readonly DependencyProperty OffProperty = DependencyProperty.Register("Off", typeof(double), typeof(GameRow), new PropertyMetadata(0.0, (d, e) => ((GameRow)d)._sv?.ScrollToHorizontalOffset((double)e.NewValue)));
    public void Page(int dir) => Glide(dir * Math.Max(104, Math.Floor(((_sv?.ViewportWidth ?? 300) - 20) / 104) * 104));
    /// <summary>Quick turns of the wheel add up, so a fast flick travels further.</summary>
    public void Glide(double by)
    {
        if (_sv is null) return; double at = _sv.HorizontalOffset, to = Math.Clamp((_moving ? _target : at) + by, 0, _sv.ScrollableWidth); if (Math.Abs(to - at) < 0.5) return; _target = to;
        if (!Settings.Current.Animations) { _sv.ScrollToHorizontalOffset(to); return; }
        _moving = true; var a = Motion.To(to, 170, at); a.Completed += (_, _) => { if (_target == to) _moving = false; }; BeginAnimation(OffProperty, a);
    }
    public double Offset => _sv?.HorizontalOffset ?? -1;

    public void Update(string title, List<FileInfo> files)
    {
        _title.Text = Caps.Up(title); if (files.Select(f => f.FullName).SequenceEqual(_items.Select(i => i.Path))) return;
        var keep = _items.ToDictionary(i => i.Path); _items.Clear(); foreach (var f in files) _items.Add(keep.GetValueOrDefault(f.FullName) ?? new FileItem { Path = f.FullName, Name = Path.GetFileNameWithoutExtension(f.Name), When = f.LastWriteTime, Sub = Explorer.When(f.LastWriteTime) });
    }
    public void Mark(string? path) => List.SelectedItem = _items.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    // ---- colour
    async void LoadIcon(Image icon) { if (Directory.Exists(Dir) && await FolderIcons.Get(Dir) is BitmapSource b) { icon.Source = b; if (Main(b) is { } c) Background = Tint(c); } else icon.Visibility = Visibility.Collapsed; }
    static Brush Tint(Color c)
    {
        // Lean every game colour toward the navy theme so greys and yellows do not look muddy.
        double k = 0.35 - 0.2 * (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B))) / 255.0; byte M(byte a, int n) => (byte)(a * (1 - k) + n * k); c = Color.FromRgb(M(c.R, 0x2A), M(c.G, 0x5C), M(c.B, 0xD6)); var b = new LinearGradientBrush(Color.FromArgb(0x38, c.R, c.G, c.B), Color.FromArgb(0x0C, c.R, c.G, c.B), new Point(0, 0), new Point(1, 0.7)); b.Freeze(); return b;
    }
    /// <summary>The icon's most noticeable colour, leaning towards vivid pixels over grey ones.</summary>
    static Color? Main(BitmapSource s)
    {
        var f = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; var px = new byte[w * h * 4]; f.CopyPixels(px, w * 4, 0); var sum = new double[12, 4];
        for (int i = 0; i < px.Length; i += 16)
        {
            double b = px[i], g = px[i + 1], r = px[i + 2], max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min; if (px[i + 3] < 128 || max < 40 || d < 24) continue;
            double hue = max == r ? ((g - b) / d + 6) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4, wt = d / max * d; int k = (int)(hue * 2) % 12; sum[k, 0] += r * wt; sum[k, 1] += g * wt; sum[k, 2] += b * wt; sum[k, 3] += wt;
        }
        int best = Enumerable.Range(0, 12).MaxBy(k => sum[k, 3]); double t = sum[best, 3]; return t < 1 ? null : Color.FromRgb((byte)(sum[best, 0] / t), (byte)(sum[best, 1] / t), (byte)(sum[best, 2] / t));
    }

    public const string Item = $"<ControlTemplate {Explorer.NS} TargetType='ListBoxItem'><Border x:Name='B' Padding='2' CornerRadius='7' Margin='0,0,4,0' Background='Transparent' RenderTransformOrigin='0.5,0.5'><Border.RenderTransform><ScaleTransform/></Border.RenderTransform><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='#30FFFFFF'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='B' Property='Background' Value='{{StaticResource AccentG}}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
    public const string Card = $@"<DataTemplate {Explorer.NS}><StackPanel Width='96' Background='Transparent'><StackPanel.ToolTip><TextBlock><Run Text='{{Binding Name, Mode=OneTime}}'/><LineBreak/><Run Text='{{Binding Sub, Mode=OneTime}}'/></TextBlock></StackPanel.ToolTip>
<Border Height='54' CornerRadius='6' Background='#40030510'><Border CornerRadius='6'><Border.Background><ImageBrush ImageSource='{{Binding Thumb}}' Stretch='UniformToFill'/></Border.Background></Border></Border>
<TextBlock x:Name='N' HorizontalAlignment='Left' Text='{{Binding Title}}' Foreground='#D5D9DF' FontSize='11' Margin='3,1,3,0' TextTrimming='CharacterEllipsis'/></StackPanel></DataTemplate>";
}
