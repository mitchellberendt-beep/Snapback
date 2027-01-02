using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Snapback;

public sealed class FileItem : INotifyPropertyChanged
{
    public required string Path { get; init; } public bool IsDir { get; init; } public required string Name { get; init; } public string Title => Head ? Name : Caps.Up(Name); public string Sub { get; init; } = ""; public DateTime When { get; init; } public bool Audio { get; init; } public string Tag { get; init; } = ""; public Brush? TagBrush { get; init; } public List<Brush> Marks { get; init; } = []; public string MarkTip { get; init; } = "";
    /// <summary>A line with a day on it, between the clips of two days.</summary>
    public bool Head { get; init; } public string Star { get; init; } = ""; public string Glyph => IsDir && _t is not null ? "" : IsDir ? "\uE8B7" : Audio ? "\uE8D6" : "\uE714"; /// <summary>The name without the moment Snapback put behind it, and that moment on its own, so it can be quieter.</summary>
    public string Main => Stamp == "" ? Title : Title[..^Stamp.Length].TrimEnd(); public string Stamp { get; init; } = ""; public string Long { get; private set; } = ""; static readonly SemaphoreSlim Two = new(2);
    async Task Lasts()
    {
        if (IsDir || !Paths.IsVideo(Path)) return; try { var r = Library.IsRender(Path) ? null : Library.I.Get(Path); long size = new FileInfo(Path).Length; double s = r is not null && r.SecondsOf == size ? r.Seconds : 0; if (s <= 0) { await Two.WaitAsync(); try { if (r is { SecondsOf: > 0 }) MediaInfo.Forget(Path); s = (await MediaInfo.Probe(Path)).Duration; } finally { Two.Release(); } if (r is not null && s > 0) Library.I.Lasts(r, s, size); } if (s > 0) { Long = Ui.Time(Math.Round(s)); PropertyChanged?.Invoke(this, new(nameof(Long))); } } catch { }
    }
    public Brush GlyphBrush => IsDir ? Ui.B("#E0B45C") : Ui.B("#5C6370");
    ImageSource? _t, _moving; bool _asked;
    /// <summary>Show a frame of the moving preview, or null for the usual picture.</summary>
    public void Show(ImageSource? f) { if (_moving == f) return; _moving = f; PropertyChanged?.Invoke(this, new(nameof(Thumb))); }
    public ImageSource? Thumb { get { if (!_asked && !Audio && !Head) { _asked = true; Load(); } return _moving ?? _t; } }
    async void Load() { _t = IsDir ? await FolderIcons.Get(Path) : await Thumbs.Get(Path, 5) ?? await Thumbs.Get(Path, 0); PropertyChanged?.Invoke(this, new(nameof(Thumb))); if (_t is not null) PropertyChanged?.Invoke(this, new(nameof(Glyph))); await Lasts(); }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>The clip browser on the left. Shared by both tabs.</summary>
public sealed class Explorer : Border
{
    /// <summary>The pane is on Rendered Projects rather than on clips.</summary>
    public bool Renders => _tab == 2; /// <summary>The pane is on Recently captured.</summary>
    public bool Fresh => _tab == 0; int _tab = 1; readonly RadioButton _tabFresh, _tabClips, _tabRenders; readonly UIElement[] _clipOnly; int _unsorted; FileSystemWatcher? _eye;
    public void ShowRenders(bool on) { if (on) ShowTab(2); else if (Renders) ShowTab(1); }
    /// <summary>0 is Recently captured, 1 is the folders, 2 is what was rendered.</summary>
    public void ShowTab(int tab)
    {
        if (tab == _tab) return; _slide = tab > _tab ? 1 : -1; _tab = tab; bool on = tab != 1; Favorites = false; _fav.IsChecked = false; Clear(); _search.Text = ""; EndPeek(); new[] { _tabFresh, _tabClips, _tabRenders }[tab].IsChecked = true; foreach (var u in _clipOnly) u.Visibility = on ? Visibility.Collapsed : Visibility.Visible; ToSort(_unsorted); _hint.Text = tab == 2 ? "Search your renders" : tab == 0 ? "Search your captures" : "Search"; _selectAfter = null; Refresh();
    }
    /// <summary>New renders, and ones deleted or renamed in File Explorer, show up by themselves.</summary>
    void Watch()
    {
        var root = Settings.Current.RenderRoot; if (Renders && _eye?.Path == root) return; _eye?.Dispose(); _eye = null; if (!Renders || !Directory.Exists(root)) return;
        try { void Go(object s, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() => { _later.Stop(); _later.Start(); }); _eye = new FileSystemWatcher(root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName }; _eye.Created += Go; _eye.Deleted += Go; _eye.Renamed += (s, e) => Go(s, e); _eye.EnableRaisingEvents = true; } catch (Exception e) { Log.Write("renders folder: " + e.Message); _eye = null; }
    }
    static (string name, Brush brush) MadeFor(string file) { var n = file.ToLowerInvariant(); return Paths.IsAudio(n) ? (Path.GetExtension(n).TrimStart('.').ToUpperInvariant(), Orange) : n.Contains("_youtube_") ? ("YouTube", Red) : n.Contains("_tiktok_") ? ("TikTok", Teal) : n.Contains("_discord_") ? ("Discord", Blue) : ("", Blue); } static readonly Brush Red = Ui.B("#F0645A"), Teal = Ui.B("#2FC4B2"), Blue = Ui.B("#7C8CFF"), Orange = Ui.B("#F2A33A");
    public string Folder { get; private set; } = Settings.Current.LibraryRoot; public bool Favorites { get; private set; }
    // What the list is narrowed down to. Empty means everything.
    readonly HashSet<string> _games = [], _marks = []; readonly HashSet<GameKind> _kinds = []; string _span = ""; bool _untagged; public bool Filtered => _games.Count + _kinds.Count + _marks.Count + _span.Length > 0 || _untagged; void Clear() { _games.Clear(); _kinds.Clear(); _marks.Clear(); _span = ""; _untagged = false; } void Renew() { if (Favorites) { Favorites = false; _fav.IsChecked = false; } _slide = 1; Refresh(); }
    void Flip<T>(HashSet<T> s, T v) { if (!s.Remove(v)) s.Add(v); Renew(); }
 readonly WrapPanel _chips = new() { Margin = new Thickness(8, 0, 8, 4), Visibility = Visibility.Collapsed }; readonly FolderPeek _peek; readonly System.Windows.Controls.Primitives.ToggleButton _filter;
    public bool Peeking => _peek.Open; public void EndPeek() { _peek.Close(); _clip.Close(); Preview.Over(null); } readonly ClipPeek _clip; public ClipPeek Clip => _clip; public FolderPeek Peek => _peek;
    readonly ObservableCollection<FileItem> _items = []; readonly ListBox _list; readonly TextBlock _where = new() { FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.R("Fg") };
    readonly TextBox _search = new() { FontSize = 12.5, Margin = new Thickness(8, 0, 8, 6), ToolTip = "Search by name or game" }; readonly TextBlock _empty = Ui.Text("", true); readonly Button _sort; readonly System.Windows.Controls.Primitives.ToggleButton _fav; readonly Button _up; readonly TextBlock _hint = new() { Text = "Search", Foreground = Ui.R("Dim"), IsHitTestVisible = false, Margin = new Thickness(20, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
    readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(350) }; Point _press; FileItem? _pressed, _rename; string? _first; int _gen, _slide; string? _selectAfter; readonly Recents _recents;
    /// <summary>The small player was clicked: show the clip full screen, carrying on from there.</summary>
    public event Action<string, double>? FullAt; public event Action<string>? Open; /// <summary>The name itself was double-clicked.</summary>
    public event Action<string>? Rename; public event Action<string>? ContextFor; public event Action? SortAll;
    public string? Current;
    /// <summary>Whether one click opens a clip. Off while editing, where opening adds it to the timeline.</summary>
    public Func<bool> OneClick = () => true;
    public Recents Recent => _recents; internal string Listing() => string.Join(", ", _items.Select(i => i.Name + (i.Tag.Length > 0 ? $" [{i.Tag}]" : "")));
    /// <summary>For testing: a real click event on a row.</summary>
    public string Click(string name, int count = 1, bool onName = false)
    {
        var l = _list; if (name.StartsWith("recent:")) { name = name[7..]; l = _recents.Rows.Select(r => r.List).FirstOrDefault(b => b.Items.OfType<FileItem>().Any(x => x.Name == name)) ?? _list; }
        var i = l.Items.OfType<FileItem>().FirstOrDefault(x => x.Name == name); if (i is null) return "not in list"; l.ScrollIntoView(i); l.UpdateLayout();
        if (l.ItemContainerGenerator.ContainerFromItem(i) is not FrameworkElement row) return "no row"; if (onName) { FrameworkElement? Find(DependencyObject o) { for (int k = 0; k < VisualTreeHelper.GetChildrenCount(o); k++) { var c = VisualTreeHelper.GetChild(o, k); if (c is TextBlock { Name: "N" } t || (t = (Find(c) as TextBlock)!) is not null) return t; } return null; } row = Find(row)!; }
        foreach (var ev in new[] { PreviewMouseLeftButtonDownEvent, PreviewMouseLeftButtonUpEvent })
        {
            var a = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev == PreviewMouseLeftButtonDownEvent ? Mouse.PreviewMouseDownEvent : Mouse.PreviewMouseUpEvent };
            typeof(MouseButtonEventArgs).GetField("_count", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(a, count); row.RaiseEvent(a);
        }
        return "clicked";
    }

    readonly ScaleTransform _scale = new(1, 1); double _z = 1; public bool Typing => _search.IsKeyboardFocusWithin;
    /// <summary>Tiles, pictures and names grow and shrink with the width of the list.</summary>
    public void Scale(double width) { double z = Math.Round(Math.Clamp(0.55 + width / 730, 0.86, 1.5) * 50) / 50; if (z == _z) return; _z = _scale.ScaleX = _scale.ScaleY = z; FitRows(); }
    /// <summary>How many rows of recent clips fit. Worked out from the room there is, never from the height the list ends up with, or the two chase each other.</summary>
    void FitRows() { if (_room > 0) _recents.Fit((int)Math.Clamp((_room / _z - 356) / Recents.RowHeight, 0, 3)); }
    double _room; protected override Size MeasureOverride(Size s) { if (!double.IsInfinity(s.Height) && Math.Abs(s.Height - _room) > 0.5) { _room = s.Height; FitRows(); } return base.MeasureOverride(s); }
    public Explorer()
    {
        Background = Ui.R("Side"); var g = new Grid(); foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.RowDefinitions.Add(new() { Height = h });
        Button Ic(string i, string tip, Action a) { var b = new Button { Content = i, Style = (Style)Application.Current.Resources["Icon"], ToolTip = tip }; b.Click += (_, _) => a(); return b; }
        _fav = new() { Content = "\uE735", Style = (Style)Application.Current.Resources["Icon"], ToolTip = "Show only your favorites" }; _fav.Click += (_, _) => { Favorites = _fav.IsChecked == true; Refresh(); };
        var top = new DockPanel { Margin = new Thickness(4, 6, 4, 4) }; _filter = new() { Content = "\uE71C", Style = (Style)Application.Current.Resources["Icon"], ToolTip = "Filter by game, kind or date" }; _filter.Click += (_, _) => { _filter.IsChecked = Filtered; FilterMenu(); }; _peek = new(Wire, d => Go(d)); _clip = new(p => Open?.Invoke(p), (p, t) => FullAt?.Invoke(p, t), () => !OneClick()); Grid.SetRow(_chips, 3); g.Children.Add(_chips); var home = Ic("\uE80F", "All your clips", () => Go(Settings.Current.LibraryRoot)); _up = Ic("\uE74A", "Up one folder", Up); DockPanel.SetDock(home, Dock.Left); DockPanel.SetDock(_up, Dock.Left);
        var more = Ic("\uE712", "More", More); var upd = Ic("\uE8DE", "Update folders: sort tagged clips into matching folders on your drive", () => SortAll?.Invoke()); DockPanel.SetDock(upd, Dock.Right); DockPanel.SetDock(more, Dock.Right); DockPanel.SetDock(_fav, Dock.Right); DockPanel.SetDock(_filter, Dock.Right); foreach (UIElement u in new UIElement[] { home, _up, more, upd, _fav, _filter, _where }) top.Children.Add(u); _where.Margin = new Thickness(6, 0, 6, 0); Grid.SetRow(top, 1); g.Children.Add(top); top.Margin = new Thickness(6, 0, 6, 4); 
        _recents = new(Wire, d => Go(d)) { Margin = new Thickness(0, 8, 0, 0) }; 
        RadioButton Tb(string t, string tip, bool on, int at) { var b = new RadioButton { Content = t, IsChecked = on, Style = (Style)Application.Current.Resources["TabPill"], ToolTip = tip, Margin = new Thickness(0, 0, 3, 0) }; b.Checked += (_, _) => ShowTab(at); return b; }
        _tabFresh = Tb("Recently captured", "What Snapback recorded, newest first, wherever the files are now", false, 0); _tabClips = Tb("Clips", "Your clips folder", true, 1); _tabRenders = Tb("Rendered Projects", "Everything you have rendered, from your exports folder", false, 2); var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 0, 8) }; tabs.Children.Add(_tabFresh); tabs.Children.Add(_tabClips); tabs.Children.Add(_tabRenders);
        var head = new StackPanel(); head.Children.Add(tabs); SizeChanged += (_, e) => { bool full = e.NewSize.Width / _z > 396; _tabFresh.Content = full ? "Recently captured" : "Recent"; _tabRenders.Content = full ? "Rendered Projects" : "Renders"; }; head.Children.Add(_recents); g.Children.Add(head); _clipOnly = [_recents, home, _up, _fav, _filter, upd]; g.LayoutTransform = _scale;
        Grid.SetRow(_search, 2); Grid.SetRow(_hint, 2); g.Children.Add(_search); g.Children.Add(_hint); _search.TextChanged += (_, _) => { _hint.Visibility = _search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; _later.Stop(); _later.Start(); };
        _search.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { _search.Text = ""; Window.GetWindow(this)?.Focus(); e.Handled = true; } };
        _list = new ListBox { ItemsSource = _items, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, ItemTemplate = (DataTemplate)Ui.Xaml(Row), Padding = new Thickness(0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled); VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling); VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
        var st = new Style(typeof(ListBoxItem)); st.Setters.Add(new Setter(FocusableProperty, false)); var day = new DataTrigger { Binding = new System.Windows.Data.Binding("Head"), Value = true }; day.Setters.Add(new Setter(IsHitTestVisibleProperty, false)); st.Triggers.Add(day); st.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)Ui.Xaml(ItemT))); HoverRow.Pop(st, true); _list.ItemContainerStyle = st;
        Grid.SetRow(_list, 4); g.Children.Add(_list); _empty.Margin = new Thickness(20); _empty.TextAlignment = TextAlignment.Center; _empty.IsHitTestVisible = false; Grid.SetRow(_empty, 4); Grid.SetRow(_blank, 4); g.Children.Add(_blank); Grid.SetRow(_spin, 4); g.Children.Add(_spin); FillStart(); Grid.SetRow(_start, 4); g.Children.Add(_start); _busy.Tick += (_, _) => { _busy.Stop(); _spin.Visibility = Visibility.Visible; };
        _sort = Ui.Btn("", () => SortAll?.Invoke()); _sort.Background = Ui.R("OnG"); _sort.FontWeight = FontWeights.SemiBold; _sort.Margin = new Thickness(8); _sort.Visibility = Visibility.Collapsed; Grid.SetRow(_sort, 5); g.Children.Add(_sort); Child = g;
        Wire(_list);
        _later.Tick += (_, _) => { _later.Stop(); Refresh(); }; Library.I.Changed += () => Dispatcher.BeginInvoke(() => { _later.Stop(); _later.Start(); });
        Loaded += async (_, _) => { Refresh(); if (_seen) return; _seen = true; if (await Task.Run(() => Library.I.Captures().Count > 0) && _tab == 1 && Current is null) ShowTab(0); };
    }
    /// <summary>Clicking, dragging and right-clicking work the same in the file list and the game rows.</summary>
    void Wire(ListBox l)
    {
        // One click opens. The second click of a double-click never opens anything by itself, because the list may have changed under the mouse.
        l.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _press = e.GetPosition(this); var i = At(e); _pressed = _rename = null;
            if (e.ClickCount == 1 || i?.Path != _first) { _pressed = i; _first = i?.Path; }
            else if (e.ClickCount == 2 && i is { IsDir: false } && i.Path == _first)
            {
                if (!i.Audio && e.OriginalSource is TextBlock { Name: "N" or "N2" }) _rename = i; else if (!OneClick()) Activate(i);
            }
        };
        l.PreviewMouseLeftButtonUp += (_, e) => { if (_rename is { } n) { _rename = null; Dispatcher.BeginInvoke(() => Rename?.Invoke(n.Path)); return; } var i = _pressed; _pressed = null; if (i is null || At(e) != i) return; if (!i.IsDir && !OneClick()) { Pick(l, i); return; } Dispatcher.BeginInvoke(() => Activate(i)); };
        l.MouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Released) Hover(l, At(e)); }; l.MouseLeave += (_, _) => Hover(l, null);
        l.PreviewMouseMove += (_, e) => { if (e.LeftButton != MouseButtonState.Pressed || _pressed is null || _pressed.IsDir) return; var d = e.GetPosition(this) - _press; if (Math.Abs(d.X) < 9 && Math.Abs(d.Y) < 9) return; var it = _pressed; _pressed = null; EndPeek(); var ghost = new DragGhost(it, Application.Current.MainWindow); QueryContinueDragEventHandler go = (_, _) => ghost.Follow(); l.QueryContinueDrag += go; var tick = new DispatcherTimer(TimeSpan.FromMilliseconds(12), DispatcherPriority.Render, (_, _) => ghost.Follow(), Dispatcher); try { DragDrop.DoDragDrop(l, new DataObject(DataFormats.FileDrop, new[] { it.Path }), DragDropEffects.Copy); } finally { tick.Stop(); l.QueryContinueDrag -= go; ghost.Close(); } };
        l.PreviewMouseRightButtonUp += (_, e) => { if (At(e) is { } i) { l.SelectedItem = i; if (i.IsDir) Ui.Popup([Ui.Item("\uE838", "Open", null, () => Go(i.Path)), Ui.Item("\uE8DA", "Show in File Explorer", null, () => MainWindow.Reveal(i.Path))]); else ContextFor?.Invoke(i.Path); e.Handled = true; } };
    }
    readonly Spinner _spin = new(26) { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 40, 0, 0), VerticalAlignment = VerticalAlignment.Top }; readonly DispatcherTimer _busy = new() { Interval = TimeSpan.FromMilliseconds(260) };
    /// <summary>What the mouse rests on: a clip plays inside its picture, a folder opens a small window beside it.</summary>
    void Hover(ListBox l, FileItem? i)
    {
        bool mine = Lists.Contains(l); if (mine) _clip.Over(i is { IsDir: false } ? i : null, i is null ? null : l.ItemContainerGenerator.ContainerFromItem(i) as FrameworkElement);
        Preview.Over(i is { IsDir: false } && !mine ? i : null); if (l != _list) return; bool dir = i is { IsDir: true } && Settings.Current.HoverPreview && OneClick(); _peek.Over(dir ? i : null, dir ? l.ItemContainerGenerator.ContainerFromItem(i) as FrameworkElement : null);
    }
    /// <summary>For testing: rest the mouse on a row.</summary>
    public string Rest(string name) { if (name.Length == 0) { _peek.Fake = false; Hover(_list, null); return "off"; } var i = _items.FirstOrDefault(x => x.Name == name); if (i is null) return "not in list"; _peek.Fake = true; _list.ScrollIntoView(i); _list.UpdateLayout(); Hover(_list, i); return "over"; }

    // ---- filters
    /// <summary>Switch one filter on or off. Several games or kinds show clips from any of them; several sub-tags show clips that have them all.</summary>
    public void Narrow(string what, string v) { if (what == "game") Flip(_games, v); else if (what == "kind") Flip(_kinds, Games.Kinds.First(k => k.Name == v)); else if (what == "mark") Flip(_marks, v); else if (what == "when") { _span = v; Renew(); } else { Clear(); Renew(); } }
    static readonly (string id, string name)[] Spans = [("day", "Today"), ("week", "Last 7 days"), ("month", "Last 30 days"), ("year", "Last 12 months")];
    void FilterMenu()
    {
        var mine = Games.Ranked().Where(e => e.Mine).ToList(); var l = new List<object> { Ui.Item("\uE8A9", "All clips", null, () => { Clear(); Renew(); }, true, !Filtered), new Separator() };
        object Game(Games.Entry e) => Games.Pick(e.Name, e.Kind.Brush, () => _games.Contains(e.Name), () => Flip(_games, e.Name));
        l.AddRange(mine.Where(e => e.Last > 0).Take(6).Select(Game)); l.Add(new Separator());
        foreach (var k in Games.Kinds) { var of = mine.Where(e => e.Kind == k).ToList(); if (of.Count == 0) continue; var sub = new List<object> { Games.Pick($"All {k.Name}", k.Brush, () => _kinds.Contains(k), () => Flip(_kinds, k)), new Separator() }; sub.AddRange(of.Select(Game)); l.Add(Games.Dot(Ui.Sub("", k.Name, sub), k, _kinds.Contains(k))); }
        l.Add(new Separator()); l.AddRange(Settings.Current.Marks.Select(m => (object)Games.Pick(m, Games.MarkBrush(m), () => _marks.Contains(m), () => Flip(_marks, m)))); l.Add(new Separator());
        l.Add(Games.Pick("Clips without a game", Ui.B("#97A1B3"), () => _untagged, () => { _untagged = !_untagged; Renew(); }));
        l.Add(Ui.Sub("\uE787", "When", new object[] { Ui.Item("\uE787", "Any time", null, () => Narrow("when", ""), true, _span == "") }.Concat(Spans.Select(s => (object)Ui.Item("\uE787", s.name, null, () => Narrow("when", s.id), true, _span == s.id)))));
        l.Add(Ui.Sub("\uE8CB", "Sort", SortItems())); Ui.Popup(l);
    }
    object[] SortItems() { object S(string id, string icon, string t) => Ui.Item(icon, t, null, () => { Settings.Current.SortBy = id; Settings.Current.Save(); Refresh(); }, true, Settings.Current.SortBy == id); return [S("new", "\uE823", "Newest first"), S("name", "\uE8D2", "By name"), S("kind", "\uE8EC", "Folders by kind of game")]; }
    void Chips()
    {
        _chips.Children.Clear(); _filter.IsChecked = Filtered; _chips.Visibility = Filtered ? Visibility.Visible : Visibility.Collapsed;
        void Add(string t, string color, Action off) { var c = (Color)ColorConverter.ConvertFromString(color); var b = Ui.Btn(t + "   ×", off); b.FontSize = 11.5; b.Padding = new Thickness(9, 3, 9, 4); b.Margin = new Thickness(0, 0, 6, 2); b.Background = new SolidColorBrush(Color.FromArgb(0x48, c.R, c.G, c.B)); b.ToolTip = "Remove this filter"; _chips.Children.Add(b); }
        foreach (var g in _games.ToList()) Add(g, Games.Kind(g).Color, () => Flip(_games, g)); foreach (var k in _kinds.ToList()) Add(k.Name, k.Color, () => Flip(_kinds, k)); foreach (var m in _marks.ToList()) Add(m, Games.MarkColor(m), () => Flip(_marks, m)); if (_untagged) Add("Without a game", "#97A1B3", () => { _untagged = false; Renew(); }); if (_span.Length > 0) Add(Spans.First(s => s.id == _span).name, "#4FA3FF", () => Narrow("when", ""));
    }
    static FileItem? At(RoutedEventArgs e) => (e.OriginalSource as FrameworkElement)?.DataContext is FileItem { Head: false } i ? i : null;
    public FileItem? Selected => Lists.Select(l => l.SelectedItem as FileItem).FirstOrDefault(i => i is not null); IEnumerable<ListBox> Lists => _recents.Rows.Select(r => r.List).Prepend(_list);
    /// <summary>One click while editing: mark the clip and show it in the small player.</summary>
    void Pick(ListBox l, FileItem i) { foreach (var o in Lists) if (o != l) o.SelectedItem = null; l.SelectedItem = i; if (i.Audio) return; Preview.Over(null); _clip.Over(i, l.ItemContainerGenerator.ContainerFromItem(i) as FrameworkElement, true); }
    void Activate(FileItem i) { EndPeek(); if (i.IsDir) Go(i.Path); else Open?.Invoke(i.Path); }
    public void Go(string dir, int slide = 1) { ShowTab(1); _slide = slide; Folder = dir; Favorites = false; _peek.Close(); Clear(); _fav.IsChecked = false; _search.Text = ""; Refresh(); }
    void Up() { if (Favorites || Filtered) { Go(Folder, -1); return; } if (Directory.GetParent(Folder) is { } p) Go(p.FullName, -1); }
    public void Reveal(string path) { _recents.Mark(path); if (Library.IsRender(path)) { ShowRenders(true); _selectAfter = path; Select(path); return; } if (Fresh && _items.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) { Select(path); return; } ShowTab(1); _selectAfter = path; if (!Favorites && !Filtered && Path.GetDirectoryName(path) is { } d && !d.Equals(Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) Go(d); else Select(path); }
    void Select(string path) { if (_items.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } i) { _list.SelectedItem = i; _list.ScrollIntoView(i); _selectAfter = null; } }
    /// <summary>Neighbouring clip in the order shown on screen.</summary>
    public string? Neighbour(string? path, int dir)
    {
        // Renders are followed by renders and clips by clips, whatever the pane shows at the moment.
        if (Fresh && path is not null) { var c = _items.Where(i => !i.IsDir).Select(i => i.Path).ToList(); int j = c.FindIndex(i => i.Equals(path, StringComparison.OrdinalIgnoreCase)); if (j >= 0) { for (j += dir; j >= 0 && j < c.Count; j += dir) if (File.Exists(c[j])) return c[j]; return null; } } bool made = path is not null && Library.IsRender(path); if (path is null) return _items.FirstOrDefault(i => !i.IsDir && !i.Audio)?.Path; var l = _items.Where(i => !i.IsDir && (made || !i.Audio)).Select(i => i.Path).ToList(); int At() => l.FindIndex(i => i.Equals(path, StringComparison.OrdinalIgnoreCase)); int k = made == Renders && !Fresh ? At() : -1;
        if (k < 0) { try { l = (made ? Library.Renders() : new DirectoryInfo(Path.GetDirectoryName(path)!).EnumerateFiles().Where(f => Paths.IsVideo(f.Name)).OrderByDescending(f => f.LastWriteTime).ToList()).Select(f => f.FullName).ToList(); } catch { return null; } k = At(); if (k < 0) return null; }
        for (k += dir; k >= 0 && k < l.Count; k += dir) if (File.Exists(l[k])) return l[k]; return null; // the list may not have caught up with a delete yet
    }
    /// <summary>The button under the list says how many tagged clips are not in their folder yet.</summary>
    public void ToSort(int n) { _unsorted = n; _sort.Visibility = n > 0 && _tab == 1 ? Visibility.Visible : Visibility.Collapsed; _sort.Content = $"Update folders  ·  {n} clip{(n == 1 ? "" : "s")} to sort"; }
    void More() => Ui.Popup(Fresh ? [Ui.Item("\uE7C8", "Open the Capture tab", null, () => (Window.GetWindow(this) as MainWindow)?.OpenCapture()), Ui.Item("\uE8DA", "Open the clips folder in File Explorer", null, () => MainWindow.OpenFolder(Settings.Current.LibraryRoot))] : Renders ? [Ui.Item("\uE8DA", "Open this folder in File Explorer", null, () => MainWindow.OpenFolder(Settings.Current.RenderRoot)), .. SortItems().Take(2)] : [
        Ui.Item("\uE8DE", "Update folders…", null, () => SortAll?.Invoke()),
        Ui.Item("\uE838", "Open another folder…", null, () => { var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Folder }; if (d.ShowDialog() == true) Go(d.FolderName); }),
        Ui.Item("\uE8DA", "Open this folder in File Explorer", null, () => MainWindow.OpenFolder(Folder)),
        .. SortItems(),
        Ui.Item("\uE7FC", "Show recent games", null, () => { Settings.Current.RecentGames = !Settings.Current.RecentGames; Settings.Current.Save(); _recents.Refresh(); }, true, Settings.Current.RecentGames),
        new Separator(), .. DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => (object)Ui.Item("\uEDA2", $"{d.Name.TrimEnd('\\')}  {d.VolumeLabel}", null, () => Go(d.Name)))]);

    public async void Refresh()
    {
        int gen = ++_gen; Watch(); bool made = Renders, caught = Fresh; var going = made ? Exporter.Jobs.Where(j => !j.Done && !j.Failed).Select(j => j.Output).ToHashSet(StringComparer.OrdinalIgnoreCase) : []; string folder = made ? Settings.Current.RenderRoot : Folder, q = _search.Text.Trim(); bool fav = Favorites; string sort = Settings.Current.SortBy; bool byName = sort == "name", filt = Filtered, untagged = _untagged; var only = _games.Select(Games.Id).ToHashSet(); var kinds = _kinds.ToHashSet(); var marks = _marks.ToList(); DateTime since = _span switch { "day" => DateTime.Today, "week" => DateTime.Today.AddDays(-7), "month" => DateTime.Today.AddDays(-30), "year" => DateTime.Today.AddYears(-1), _ => DateTime.MinValue }; Chips(); string root = Settings.Current.LibraryRoot; int sortable = 0, hidden = 0; string? error = null;
        _start.Visibility = Visibility.Collapsed; _where.Text = caught ? "Newest first" : made ? _where.Text.Contains("render") ? _where.Text : "Your renders" : fav ? "Favorites" : filt ? "Filtered clips" : folder.TrimEnd('\\').Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? Caps.Up(Path.GetFileName(root)) : Caps.Up(Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder); _where.ToolTip = fav || caught ? null : folder; _up.IsEnabled = fav || filt || Directory.GetParent(folder) is not null;
        _busy.Stop(); _busy.Start(); var list = await Task.Run(() =>
        {
            var l = new List<FileItem>();
            try
            {
                if (caught)
                {
                    string day = ""; foreach (var (r, at) in Library.I.Captures())
                    {
                        string? game = r.Tag is { Length: > 0 } tg ? tg : r.Title is { Length: > 0 } ti ? ti : r.Played is { } pl ? Recents.Spaced(pl) : null; var f = new FileInfo(r.Path); if (q.Length > 0 && !f.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) && !(game?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)) continue;
                        if (Day(at) is var d && d != day) l.Add(new FileItem { Path = "", Name = day = d, IsDir = true, Head = true }); l.Add(new FileItem { Path = f.FullName, Name = Path.GetFileNameWithoutExtension(f.Name), Stamp = StampOf(f.Name), When = at, Star = r.Favorite ? "\uE735" : "", Sub = $"{at:h:mm tt} · {Exporter.Size(f.Length)}" + (game is null ? "" : " · " + game), Marks = r.Marks.Select(Games.MarkBrush).ToList(), MarkTip = string.Join(", ", r.Marks) });
                    }
                    return l;
                }
                if (made)
                {
                    foreach (var f in Library.Renders()) { if (going.Contains(f.FullName) || q.Length > 0 && !f.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)) continue; var (what, color) = MadeFor(f.Name); l.Add(new FileItem { Path = f.FullName, Name = Path.GetFileNameWithoutExtension(f.Name), Audio = Paths.IsAudio(f.Name), When = f.LastWriteTime, Sub = $"{When(f.LastWriteTime)} · {Exporter.Size(f.Length)}", Tag = what, TagBrush = color }); } return l;
                }
                IEnumerable<FileInfo> files; var di = new DirectoryInfo(folder);
                if (fav) files = Library.I.Favorites().Select(r => new FileInfo(r.Path));
                else if (filt) files = Library.Videos(root);
                else if (q.Length > 0) files = di.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true });
                else
                {
                    files = di.EnumerateFiles();
                    l.AddRange(di.EnumerateDirectories().Where(d => (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).Select(d => (d, k: Games.KindOrNull(d.Name), w: byName ? default : Library.Newest(d))).OrderBy(x => sort != "kind" ? 0 : x.k is null ? 99 : Array.IndexOf(Games.Kinds, x.k)).ThenByDescending(x => x.w).ThenBy(x => x.d.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => new FileItem { Path = x.d.FullName, Name = x.d.Name, IsDir = true, Sub = "Folder", When = x.w, Tag = x.k is { Name: not "Other" } ? x.k.Name : "", TagBrush = x.k?.Brush }));
                }
                var known = !fav && !filt && q.Length == 0 && folder.TrimEnd((char)92).Equals(root.TrimEnd((char)92), StringComparison.OrdinalIgnoreCase) ? Library.I.Captures().Select(c => Path.GetFullPath(c.r.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase) : []; var fl = new List<FileItem>(); var dirs = Library.GameDirs(); bool atRoot = folder.TrimEnd('\\').Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); int seen = 0;
                foreach (var f in files)
                {
                    bool v = Paths.IsVideo(f.Name), a = !v && Paths.IsAudio(f.Name); if (!v && !a) continue; if (q.Length > 0 && ++seen > 20000) break;
                    var r = v ? Library.I.Get(f.FullName) : null; var game = r?.Played; var tag = v ? Games.For(f.FullName, r, dirs) : null; if (filt && (f.LastWriteTime < since || untagged && tag is not null && tag != "Other" || only.Count + kinds.Count > 0 && (tag is null || !only.Contains(Games.Id(tag)) && !kinds.Contains(Games.Kind(tag))) || marks.Count > 0 && (r is null || !marks.All(r.Marks.Contains)))) continue; bool grouped = !Library.IsIn(f.FullName, root);
                    if (q.Length > 0 && !f.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) && !(game?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false) && !(tag?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false) && !(r?.Marks.Any(m => m.Contains(q, StringComparison.CurrentCultureIgnoreCase)) ?? false)) continue;
                    if (v && atRoot && !fav && !filt && q.Length == 0 && game is not null) sortable++; if (known.Contains(f.FullName)) { hidden++; continue; }
                    bool wide = fav || filt || q.Length > 0 || !grouped || r?.Tag is { Length: > 0 };
                    fl.Add(new FileItem { Path = f.FullName, Name = Path.GetFileNameWithoutExtension(f.Name), Audio = a, When = f.LastWriteTime, Star = r?.Favorite == true ? "\uE735" : "", Sub = $"{When(f.LastWriteTime)} · {Exporter.Size(f.Length)}", Marks = r?.Marks.Select(Games.MarkBrush).ToList() ?? [], MarkTip = r is null ? "" : string.Join(", ", r.Marks), Tag = wide ? tag ?? "" : "", TagBrush = wide && tag is not null ? Games.Kind(tag).Brush : null });
                }
                if (fl.Count > 0 && l.Count > 0 && atRoot && !fav && !filt && q.Length == 0) l.Add(new FileItem { Path = "", Name = "Not in a folder", IsDir = true, Head = true }); l.AddRange(byName ? fl.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase) : fl.OrderByDescending(i => i.When));
            }
            catch (Exception e) { error = e is DirectoryNotFoundException or DriveNotFoundException ? "This folder isn't available. Is the drive connected?" : e.Message; }
            return l;
        });
        if (gen != _gen) return; _busy.Stop(); _spin.Visibility = Visibility.Collapsed; var sel = Selected?.Path ?? Current; if (made) _where.Text = list.Count == 0 ? "No renders" : $"{list.Count} render{(list.Count == 1 ? "" : "s")}";
        bool same = list.Count == _items.Count && list.Zip(_items).All(p => p.First.Path == p.Second.Path && p.First.Sub == p.Second.Sub && p.First.Star == p.Second.Star && p.First.Tag == p.Second.Tag && p.First.MarkTip == p.Second.MarkTip);
        if (!same) { EndPeek(); _items.Clear(); foreach (var i in list) _items.Add(i); if (sel is not null) _list.SelectedItem = _items.FirstOrDefault(i => i.Path == sel); }
        if (_slide != 0) { if (_items.Count > 0) _list.ScrollIntoView(_items[0]); Motion.In(_list, 14 * _slide, 0, 140); _slide = 0; }
        if (_selectAfter is { } s) Select(s);
        if (caught && list.Count == 0 && q.Length == 0 && error is null) { _start.Visibility = Visibility.Visible; _blank.Content = null; return; }
        _empty.Text = error ?? (list.Count > 0 ? "" : hidden > 0 ? "Your clips are under Recently captured.\nFolders you make show up here." : made && q.Length == 0 ? "No rendered projects yet.\nEverything you render shows up here." : fav ? "No favorites yet.\nPress B while watching a clip to add it here." : q.Length > 0 || filt ? "Nothing found." : folder.Equals(root, StringComparison.OrdinalIgnoreCase) ? "No clips here yet.\nChoose where your clips are saved in Settings, or open one from its folder." : "No clips in this folder.");
        if (_empty.Text == "") { _blank.Content = null; return; } var say = _empty.Text.Split('\n', 2); _blank.Content = Ui.Empty(error is not null ? "\uE7BA" : fav ? "\uE734" : q.Length > 0 || filt ? "\uE721" : made ? "\uEDE1" : "\uE8B7", say[0].TrimEnd('.'), say.Length > 1 ? say[1] : q.Length > 0 ? "Try another word, or a game's name." : filt ? "Take a filter off to see more." : ""); Motion.In(_blank, 0, 10, 200);

    }
    static string StampOf(string file) => System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(file), @"(?<=\S )\d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d$").Value;
    static string Day(DateTime d) => d.Date == DateTime.Today ? "Today" : d.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : d.Date > DateTime.Today.AddDays(-7) ? d.ToString("dddd, MMMM d") : d.Year == DateTime.Today.Year ? d.ToString("MMMM d") : d.ToString("MMMM d, yyyy");
    bool _seen; readonly StackPanel _start = new() { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20, 36, 20, 0) };
    /// <summary>What Recently captured says before anything was captured.</summary>
    void FillStart() => _start.Children.Add(Ui.Empty("\uE7C8", "Nothing captured yet", "Clips you save or record show up here right away.", Ui.Btn("Set up Capture", () => (Window.GetWindow(this) as MainWindow)?.OpenCapture(), true)));
    readonly ContentControl _blank = new() { Focusable = false, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20, 36, 20, 0) };
    public static string When(DateTime d) => d.Date == DateTime.Today ? "Today " + d.ToString("h:mm tt") : d.Date == DateTime.Today.AddDays(-1) ? "Yesterday " + d.ToString("h:mm tt") : d.Year == DateTime.Today.Year ? d.ToString("MMM d, h:mm tt") : d.ToString("MMM d, yyyy");

    public const string NS = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    const string ItemT = $"<ControlTemplate {NS} TargetType='ListBoxItem'><Grid Background='Transparent'><Border x:Name='B' Background='Transparent' Padding='7,6,10,6' CornerRadius='14' Margin='7,1' BorderThickness='1.5' BorderBrush='Transparent'><ContentPresenter/></Border></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='{{StaticResource Card}}'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='{{StaticResource Accent}}'/><Setter TargetName='B' Property='Background' Value='{{StaticResource SelG}}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
    const string Row = $@"<DataTemplate {NS}><Grid Background='Transparent'><Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
<Border x:Name='Pic' Width='96' Height='54' CornerRadius='11' Background='#1A2231' Margin='0,0,12,0'><Grid><TextBlock Text='{{Binding Glyph}}' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='20' Foreground='{{Binding GlyphBrush}}' HorizontalAlignment='Center' VerticalAlignment='Center'/><Border x:Name='Vid' CornerRadius='11'><Border.Background><ImageBrush ImageSource='{{Binding Thumb}}' Stretch='UniformToFill'/></Border.Background></Border><Image x:Name='Im' Source='{{Binding Thumb}}' Visibility='Collapsed' RenderOptions.BitmapScalingMode='HighQuality'/><Grid x:Name='L' HorizontalAlignment='Right' VerticalAlignment='Bottom' Margin='0,0,5,5'><Border CornerRadius='6' Background='Black' Opacity='0.68'/><TextBlock Text='{{Binding Long}}' Foreground='White' FontSize='11' FontWeight='SemiBold' Margin='6,1,6,2'/></Grid></Grid></Border>
<StackPanel Grid.Column='1' VerticalAlignment='Center'><DockPanel LastChildFill='False'><TextBlock x:Name='N' DockPanel.Dock='Left' Text='{{Binding Main}}' FontWeight='SemiBold' ToolTip='{{Binding Name}}' Foreground='#E8EAED' FontSize='14' TextTrimming='CharacterEllipsis'/><TextBlock x:Name='N2' DockPanel.Dock='Left' Text='{{Binding Stamp}}' ToolTip='{{Binding Name}}' Foreground='#A6B1C6' FontSize='12.5' Margin='8,1,0,0' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/></DockPanel><TextBlock x:Name='S' Text='{{Binding Sub}}' Foreground='#A6B1C6' FontSize='12.5' ToolTip='{{Binding Sub}}' Margin='0,2,0,0' TextTrimming='CharacterEllipsis'/></StackPanel>
<StackPanel Grid.Column='2' Orientation='Horizontal' VerticalAlignment='Center'><ItemsControl ItemsSource='{{Binding Marks}}' ToolTip='{{Binding MarkTip}}' Focusable='False' VerticalAlignment='Center'><ItemsControl.ItemsPanel><ItemsPanelTemplate><StackPanel Orientation='Horizontal'/></ItemsPanelTemplate></ItemsControl.ItemsPanel><ItemsControl.ItemTemplate><DataTemplate><Border Width='8' Height='8' CornerRadius='4' Background='{{Binding}}' Margin='4,0,0,0'/></DataTemplate></ItemsControl.ItemTemplate></ItemsControl><Border x:Name='T' CornerRadius='11' Background='#149DB4DC' Padding='8,2,9,3' Margin='8,0,0,0'><StackPanel Orientation='Horizontal'><Border Width='7' Height='7' CornerRadius='3.5' Background='{{Binding TagBrush}}' Margin='0,1,6,0' VerticalAlignment='Center'/><TextBlock Text='{{Binding Tag}}' Foreground='#B4BDCD' FontSize='12' MaxWidth='120' TextTrimming='CharacterEllipsis'/></StackPanel></Border><TextBlock Text='{{Binding Star}}' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' Foreground='#F2C14E' FontSize='12' VerticalAlignment='Center' Margin='6,0,2,0'/></StackPanel></Grid>
<DataTemplate.Triggers><DataTrigger Binding='{{Binding Long}}' Value=''><Setter TargetName='L' Property='Visibility' Value='Collapsed'/></DataTrigger><DataTrigger Binding='{{Binding Stamp}}' Value=''><Setter TargetName='N2' Property='Visibility' Value='Collapsed'/></DataTrigger><DataTrigger Binding='{{Binding Head}}' Value='True'><Setter TargetName='Pic' Property='Visibility' Value='Collapsed'/><Setter TargetName='N' Property='Margin' Value='2,10,0,2'/><Setter TargetName='N' Property='FontSize' Value='16'/></DataTrigger><DataTrigger Binding='{{Binding Tag}}' Value=''><Setter TargetName='T' Property='Visibility' Value='Collapsed'/></DataTrigger><DataTrigger Binding='{{Binding IsDir}}' Value='True'><Setter TargetName='Pic' Property='Height' Value='40'/><Setter TargetName='Pic' Property='Width' Value='40'/><Setter TargetName='Im' Property='Visibility' Value='Visible'/><Setter TargetName='Vid' Property='Visibility' Value='Collapsed'/><Setter TargetName='Pic' Property='Background' Value='Transparent'/><Setter TargetName='S' Property='Visibility' Value='Collapsed'/></DataTrigger></DataTemplate.Triggers></DataTemplate>";
}
