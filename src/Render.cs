using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>Every choice in the render window. One of these is kept per format when it is saved as the default.</summary>
public sealed class RenderSet
{
    /// <summary>Short side of the picture. 0 keeps the clip's own size, or the format's usual one.</summary>
    public int Size { get; set; } /// <summary>0 keeps the clip's frame rate.</summary>
    public double Fps { get; set; }
    public string Codec { get; set; } = "h264"; public string Encoder { get; set; } = "gpu"; public string Speed { get; set; } = "balanced"; public string Format { get; set; } = "mp4";
    /// <summary>"quality", "vbr" or "cbr".</summary>
    public string Rate { get; set; } = "quality"; public int Quality { get; set; } = 17; public double Mbps { get; set; } = 40; public double Max { get; set; } = 60;
    public bool Sound { get; set; } = true; public int AudioK { get; set; } = 320; public int Hz { get; set; } = 48000; public bool Mono { get; set; } public bool Loud { get; set; } public double MB { get; set; } = 10;
    public RenderSet Copy() => (RenderSet)MemberwiseClone();

    /// <summary>What each format uses until it is changed.</summary>
    public static RenderSet Default(string id) => id switch
    {
        "tiktok" => new() { Quality = 18, Mbps = 16, Max = 24 }, "audio" => new() { Format = "mp3" }, "soundboard" => new() { Format = "mp3", AudioK = 256, Loud = true },
        "discord" => new() { MB = Settings.Current.DiscordMB }, "gif" => new() { Size = 360, Fps = 20 }, _ => new()
    };
    public static RenderSet For(string id) => Settings.Current.RenderSets.TryGetValue(id, out var s) ? s.Copy() : Default(id);
    public static Kind KindOf(string id) => id switch { "tiktok" => Kind.Vertical, "audio" => Kind.Mp3, "soundboard" => Kind.Soundboard, "discord" => Kind.Discord, "gif" => Kind.Gif, "lossless" => Kind.Lossless, _ => Kind.Original };
    public ExportOptions Options(string id, string name, (double a, double b)? range, string folder = "") => new() { Kind = KindOf(id), Preset = id is "youtube" or "tiktok" ? id : null, Name = name, Range = range, Folder = folder, Set = this, DiscordMB = MB };
}

/// <summary>Opens on the format that was clicked with its usual settings filled in, so Render can be pressed right away.</summary>
public sealed class RenderWindow
{
    static readonly (string id, string icon, string name, string sub, string a, string b)[] Formats =
    [
        ("youtube", "\uE768", "YouTube", "Best quality at the clip's own size", "#FF5A4F", "#D3123E"), ("tiktok", "\uE8EA", "TikTok / Shorts", "Upright, with your TikTok framing", "#25D9E8", "#F0336B"), ("both", "\uE8C8", "Both", "One file for each, named to match", "#35B6D8", "#6C5CF2"),
        ("audio", "\uE8D6", "Audio only", "Just the sound, as an MP3", "#F7B955", "#E0653A"), ("video", "\uE714", "Standard video", "A plain video file for anything else", "#5AA9FF", "#3466E0"), ("discord", "\uE8F2", "Discord", "Shrinks to fit a file size", "#7C8CFF", "#4A55D8"),
        ("soundboard", "\uE767", "Soundboard", "Sound only, volume evened out", "#4FD39A", "#159A7A"), ("gif", "\uE8B9", "GIF", "Short silent loop", "#D77BFF", "#8A45E0"), ("lossless", "\uE8C6", "Lossless trim", "Instant copy of a single plain clip", "#9AA7BD", "#5D6A82")
    ];
    /// <summary>The one that is open, for automated checks.</summary>
    public static RenderWindow? Now; public string Summary => _sum.Text + " | " + _to.Text + " | " + _warn.Text;
    readonly Project _p; readonly (double a, double b)? _range; readonly Window _w; readonly StackPanel _list = new(), _opts = new(); readonly Dictionary<string, RenderSet> _sets = []; string _id = "youtube", _side = "youtube", _folder = "";
    readonly TextBox _name; readonly CheckBox _only; readonly TextBlock _sum = Ui.Text("", false, 13), _to = Ui.Text("", true, 12), _warn = Ui.Text("", true, 12.5), _note = Caps.Note(Ui.Text("", true, 12)); List<ExportOptions> _go = []; Grid _grid = new(); readonly Button _render, _reset; bool _busy;
    string Cur => _id == "both" ? _side : _id; RenderSet Set => _sets.TryGetValue(Cur, out var s) ? s : _sets[Cur] = RenderSet.For(Cur);
    public static List<ExportOptions> Ask(Window owner, Project p, string name, (double a, double b)? range, string start) { var x = new RenderWindow(owner, p, name, range, start); Now = x; x._w.ShowDialog(); Now = null; return x._go; }

    bool Can(string id) => id == "both" ? p0 : id is "audio" ? true : Exporter.Allowed(_p, RenderSet.KindOf(id)); bool p0 => _p.Clips.Count > 0;
    double Len => _only.IsChecked == true && _range is { } r ? r.b - r.a : p0 ? _p.Length - _p.ContentStart : _p.Audio.Count > 0 ? _p.Audio.Max(a => a.End) - _p.ContentStart : 0;

    RenderWindow(Window owner, Project p, string name, (double a, double b)? range, string start)
    {
        _p = p; _range = range; _w = Ui.Dialog(owner, "Render", 860); _w.ShowActivated = owner.ShowActivated;
        _name = new TextBox { Text = name, FontSize = 13.5 }; _name.TextChanged += (_, _) => Sum();
        _only = new CheckBox { Content = range is { } r ? $"Only the highlighted part, {Ui.Time(r.a, true)} to {Ui.Time(r.b, true)}" : "", IsChecked = range is not null, Visibility = range is null ? Visibility.Collapsed : Visibility.Visible, Margin = new Thickness(0, 6, 0, 0) }; _only.Click += (_, _) => Sum();
        _render = Ui.Btn("Render", Go, true); _render.IsDefault = true; _render.MinWidth = 110; _reset = Ui.Btn("Reset", Reset); _reset.ToolTip = "Go back to the settings this format came with"; _reset.Margin = new Thickness(6, 0, 0, 0);
        var keep = Ui.Btn("Save as my default", Keep); keep.ToolTip = "Start with these settings every time you pick this format"; keep.Margin = new Thickness(0);
        var root = new Grid { Margin = new Thickness(14, 14, 18, 16) }; root.ColumnDefinitions.Add(new() { Width = new GridLength(238) }); root.ColumnDefinitions.Add(new()); root.RowDefinitions.Add(new()); root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.Children.Add(_list); _opts.Margin = new Thickness(20, 0, 0, 0); _opts.MinHeight = 470; Grid.SetColumn(_opts, 1); root.Children.Add(_opts);
        var foot = new StackPanel { Margin = new Thickness(20, 12, 0, 0) }; Grid.SetColumn(foot, 1); Grid.SetRow(foot, 1); foot.Children.Add(new Border { Height = 1, Background = Ui.R("Line"), Margin = new Thickness(0, 0, 0, 10) }); _sum.FontWeight = FontWeights.SemiBold; foot.Children.Add(_sum); _to.Margin = new Thickness(0, 3, 0, 0); foot.Children.Add(_to); _warn.Margin = new Thickness(0, 5, 0, 0); foot.Children.Add(_warn);
        var b = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 14, 0, 0) }; var right = new StackPanel { Orientation = Orientation.Horizontal }; right.Children.Add(Ui.Btn("Cancel", _w.Close)); right.Children.Add(_render); DockPanel.SetDock(right, Dock.Right); b.Children.Add(right); var left = new StackPanel { Orientation = Orientation.Horizontal }; left.Children.Add(keep); left.Children.Add(_reset); DockPanel.SetDock(left, Dock.Left); b.Children.Add(left); _note.Margin = new Thickness(12, 0, 8, 0); _note.VerticalAlignment = VerticalAlignment.Center; b.Children.Add(_note); foot.Children.Add(b); root.Children.Add(foot);
        _w.Content = root; Pick(Can(start) ? start : p0 ? "video" : "audio");
    }
    public void Keep() { Settings.Current.RenderSets[Cur] = Set.Copy(); Settings.Current.Save(); _note.Text = $"{Title(Cur)} will open like this from now on"; }
    public void Reset() { Settings.Current.RenderSets.Remove(Cur); Settings.Current.Save(); _sets[Cur] = RenderSet.Default(Cur); Build(); _note.Text = "Back to the original settings"; }
    static string Title(string id) => Formats.First(f => f.id == id).name;

    public void Pick(string id)
    {
        if (!Can(id)) return; _id = id; _note.Text = ""; _list.Children.Clear();
        foreach (var (k, icon, name, sub, a, b) in Formats)
        {
            bool ok = Can(k); var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold }); var s = Ui.Text(ok ? sub : k == "lossless" ? "Needs a single unedited clip" : "Needs a clip with a picture", true, 11.5); t.Children.Add(s);
            var d = new DockPanel(); var badge = Ui.Badge(icon, a, b, 28); badge.Margin = new Thickness(0, 0, 10, 0); d.Children.Add(badge); d.Children.Add(t);
            var x = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = d, IsEnabled = ok, Opacity = ok ? 1 : 0.45, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 8, 7), Margin = new Thickness(0, 0, 0, 3), BorderThickness = new Thickness(1), BorderBrush = k == id ? Ui.R("Accent") : Brushes.Transparent }; if (k == id) x.Background = Ui.R("Raised"); x.Click += (_, _) => Pick(k); _list.Children.Add(x);
        }
        Build();
    }

    // ------------------------------------------------------------ the options
    void Head(string t) { var h = Ui.Text(t, false, 14.5); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, _opts.Children.Count == 0 ? 0 : 12, 0, 4); _opts.Children.Add(h); _grid = new Grid(); _grid.ColumnDefinitions.Add(new() { Width = new GridLength(136) }); _grid.ColumnDefinitions.Add(new()); _opts.Children.Add(_grid); }
    void Row(string label, FrameworkElement c, string? tip = null) { int r = _grid.RowDefinitions.Count; _grid.RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 37 }); var t = Ui.Text(label, true, 13); t.VerticalAlignment = VerticalAlignment.Center; t.ToolTip = c.ToolTip = tip; Grid.SetRow(t, r); Grid.SetRow(c, r); Grid.SetColumn(c, 1); c.VerticalAlignment = VerticalAlignment.Center; _grid.Children.Add(t); _grid.Children.Add(c); }
    void Pickr<T>(string label, (T v, string t)[] items, T now, Action<T> set, bool rebuild = false, string? tip = null)
    {
        int at = Array.FindIndex(items, i => Equals(i.v, now)); if (at < 0) { at = 0; set(items[0].v); } var c = new ComboBox { ItemsSource = items.Select(i => i.t).ToList(), SelectedIndex = at, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Left, Width = 330 };
        c.SelectionChanged += (_, _) => { if (_busy || c.SelectedIndex < 0) return; set(items[c.SelectedIndex].v); if (rebuild) c.Dispatcher.BeginInvoke(Build); else Sum(); }; Row(label, c, tip);
    }
    TextBox Num(double v, Action<double> set, double lo, double hi) { var x = new TextBox { Text = v.ToString("0.##"), Width = 74, FontSize = 13 }; x.TextChanged += (_, _) => { if (double.TryParse(x.Text, out var n) && n >= lo && n <= hi) { set(n); x.ClearValue(Control.ForegroundProperty); } else x.Foreground = Ui.B("#F0897E"); Sum(); }; x.LostFocus += (_, _) => { if (!double.TryParse(x.Text, out var n)) x.Text = v.ToString("0.##"); else if (n < lo || n > hi) x.Text = Math.Clamp(n, lo, hi).ToString("0.##"); }; return x; }
    static StackPanel Line(params object[] items) { var s = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var i in items) s.Children.Add(i as UIElement ?? new TextBlock { Text = (string)i, Foreground = Ui.R("Dim"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 7, 0) }); return s; }
    CheckBox Tick(string t, bool on, Action<bool> set, bool rebuild = false) { var c = new CheckBox { Content = t, IsChecked = on }; c.Click += (_, _) => { set(c.IsChecked == true); if (rebuild) c.Dispatcher.BeginInvoke(Build); else Sum(); }; return c; }
    static string Words(int q) => q <= 14 ? "Nearly perfect" : q <= 18 ? "Very high" : q <= 22 ? "High" : q <= 27 ? "Medium" : "Small file";

    void Build()
    {
        _busy = true; _opts.Children.Clear(); var s = Set; string id = Cur;
        if (_id == "both") { var two = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) }; foreach (var k in new[] { "youtube", "tiktok" }) { var x = Ui.Btn(k == "youtube" ? "YouTube file" : "TikTok file", () => { _side = k; Build(); }, k == _side); x.IsDefault = false; x.Margin = new Thickness(0, 0, 6, 0); two.Children.Add(x); } _opts.Children.Add(two); }
        int src = p0 ? _p.Clips.Max(c => Math.Min(c.W, c.H)) : 0; double fps = p0 ? Exporter.SourceFps(_p) : 0;
        (int, string)[] Sizes(string same, params int[] l) => [(0, same), .. l.Where(h => h < src).Select(h => (h, h == 2160 ? "4K (2160p)" : h + "p"))];
        (double, string)[] Rates(params double[] l) => [(0, $"Same as the clip ({fps:0.##})"), .. l.Where(f => f < fps - 0.5).Select(f => (f, f.ToString("0")))];
        if (id is "youtube" or "tiktok" or "video")
        {
            Head("Video");
            if (id == "tiktok") Pickr("Size", [(0, "1080 × 1920"), (720, "720 × 1280")], s.Size, v => s.Size = v); else { var (w, h) = Exporter.Frame(_p, 99999); Pickr("Size", Sizes($"Same as the clip ({w} × {h})", 2160, 1440, 1080, 720, 480), s.Size, v => s.Size = v, false, "Sizes bigger than your clip aren't listed, because they only make the file larger"); }
            Pickr("Frame rate", Rates(120, 60, 50, 30, 25, 24), s.Fps, v => s.Fps = v);
            Pickr("File type", [("mp4", "MP4 (works everywhere)"), ("mov", "MOV (editing programs)"), ("mkv", "MKV")], s.Format, v => s.Format = v);
            Pickr("Video codec", [("h264", "H.264 (works everywhere)"), ("hevc", "HEVC / H.265 (smaller file)"), ("av1", "AV1 (smallest file)")], s.Codec, v => s.Codec = v);
            Pickr("Encode with", [("gpu", "Graphics card (fast)"), ("cpu", "Processor (slower, a little smaller)")], s.Encoder, v => s.Encoder = v);
            Pickr("Encoding effort", [("fast", "Fast"), ("balanced", "Balanced"), ("best", "Best quality (slower)")], s.Speed, v => s.Speed = v);
            Pickr("Bitrate", [("quality", "Automatic, by quality"), ("vbr", "Variable (VBR)"), ("cbr", "Constant (CBR)")], s.Rate, v => s.Rate = v, true, "Automatic gives busy scenes more data and quiet ones less");
            if (s.Rate == "quality") { var t = Ui.Text(Words(s.Quality), false, 13); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(12, 0, 0, 0); var sl = new Slider { Minimum = 0, Maximum = 24, Value = 36 - s.Quality, Width = 220, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center }; sl.ValueChanged += (_, _) => { if (_busy) return; s.Quality = 36 - (int)sl.Value; t.Text = Words(s.Quality); Sum(); }; Row("Quality", Line(sl, t), "Further right looks better and makes a bigger file"); }
            else if (s.Rate == "vbr") Row("Megabits a second", Line(Num(s.Mbps, v => s.Mbps = v, 0.5, 300), "average", Num(s.Max, v => s.Max = v, 0.5, 400), "at most"));
            else Row("Megabits a second", Line(Num(s.Mbps, v => s.Mbps = v, 0.5, 300)));
            Head("Sound"); Row("Include sound", Tick("The tracks you have switched on", s.Sound, v => s.Sound = v, true)); if (s.Sound) Audio(s, "aac");
        }
        else if (id is "audio" or "soundboard")
        {
            Head("Sound"); Pickr("File type", [("mp3", "MP3 (works everywhere)"), ("wav", "WAV (full quality, large file)"), ("m4a", "M4A (AAC)"), ("flac", "FLAC (full quality, smaller than WAV)")], s.Format, v => s.Format = v, true); Audio(s, s.Format);
            Row("Volume", Tick("Even out the volume", s.Loud, v => s.Loud = v), "Brings quiet clips up and loud ones down to a comfortable level"); var n = Caps.Note(Ui.Text("Uses the audio tracks you have switched on, plus any music you added, with your cuts, fades and speed changes. Your clip isn't changed.", true, 12.5)); n.Margin = new Thickness(0, 10, 0, 0); _opts.Children.Add(n);
        }
        else if (id == "discord")
        {
            Head("Video"); TextBox mb = Num(s.MB, v => s.MB = v, 1, 5000); Row("Largest file", Line(mb, "MB", Ui.Btn("10 free", () => mb.Text = "10"), Ui.Btn("50 Nitro Basic", () => mb.Text = "50"), Ui.Btn("500 Nitro", () => mb.Text = "500"))); Pickr("Frame rate", Rates(30, 24), s.Fps, v => s.Fps = v);
        }
        else if (id == "gif") { Head("Picture"); Pickr("Size", [.. new[] { 240, 360, 480, 540 }.Where(h => h <= Math.Max(240, src)).Select(h => (h, h + "p"))], s.Size, v => s.Size = v); Pickr("Frame rate", [(20.0, "20"), (25.0, "25 (smoother, bigger file)"), (15.0, "15"), (10.0, "10 (smallest file)")], s.Fps, v => s.Fps = v); }
        else { Head("Lossless trim"); _opts.Children.Add(Ui.Text("Copies the clip exactly as it was recorded, with every audio track, so there is nothing to choose. The start may land slightly early.", true, 13)); }
        Head("Output"); (_name.Parent as Panel)?.Children.Remove(_name); (_only.Parent as Panel)?.Children.Remove(_only); Row("Name", _name);
        var where = Ui.Text(_folder.Length > 0 ? _folder : "Your exports folder", false, 13); where.TextTrimming = TextTrimming.CharacterEllipsis; where.TextWrapping = TextWrapping.NoWrap; where.VerticalAlignment = VerticalAlignment.Center; where.ToolTip = _folder.Length > 0 ? _folder : Settings.Current.RenderRoot;
        var fd = new DockPanel(); var ch = Ui.Btn("Choose…", () => { var f = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = _folder.Length > 0 ? _folder : Settings.Current.RenderRoot }; if (f.ShowDialog(_w) == true) { _folder = f.FolderName; Build(); } }); DockPanel.SetDock(ch, Dock.Right); fd.Children.Add(ch); fd.Children.Add(where); Row("Folder", fd); _opts.Children.Add(_only); _busy = false; Sum();
    }
    void Audio(RenderSet s, string format)
    {
        if (format is "mp3" or "aac" or "m4a") Pickr("Sound quality", [(320, "320 kbps (best)"), (256, "256 kbps"), (192, "192 kbps"), (128, "128 kbps (smallest)")], s.AudioK, v => s.AudioK = v);
        Pickr("Sample rate", [(48000, "48,000 Hz (video standard)"), (44100, "44,100 Hz (music standard)")], s.Hz, v => s.Hz = v); Pickr("Channels", [(false, "Stereo"), (true, "Mono")], s.Mono, v => s.Mono = v);
    }

    // ------------------------------------------------------------ what it comes to
    List<ExportOptions> Made() { var r = _only.IsChecked == true ? _range : null; ExportOptions One(string id) => (_sets.TryGetValue(id, out var s) ? s : _sets[id] = RenderSet.For(id)).Copy().Options(id, _name.Text, r, _folder); return _id == "both" ? [One("youtube"), One("tiktok")] : [One(_id)]; }
    void Sum()
    {
        if (_busy) return; var s = Set; string id = Cur; double len = Len; _warn.Text = ""; _warn.Foreground = Ui.R("Dim"); void Warn(string t) { _warn.Text = t; _warn.Foreground = Ui.B("#E0A458"); }
        try
        {
            var o = Made(); var mine = o.Count > 1 && _side == "tiktok" ? o[1] : o[0]; string size = "";
            if (id is "youtube" or "tiktok" or "video") { double k = s.Sound ? s.AudioK / 1000.0 : 0; size = s.Rate == "quality" ? "  ·  size depends on the clip" : "  ·  about " + Exporter.Size((long)((s.Mbps + k) * 125000 * len)); if (id == "tiktok" && s.Rate != "quality" && (s.Mbps + k) * 125000 * len > 287e6) Warn("This will be over the TikTok phone app's upload limit of about 287 MB."); if (s.Rate == "vbr" && s.Max < s.Mbps) Warn("The highest bitrate is below the average, so the average will be used for both."); if (s.Format != "mp4" && id != "video") Warn("MP4 is the safest choice for uploading."); }
            else if (id is "audio" or "soundboard") size = s.Format == "flac" ? "" : "  ·  about " + Exporter.Size((long)(s.Format == "wav" ? s.Hz * (s.Mono ? 2.0 : 4) * len : s.AudioK * 125.0 * len));
            else if (id == "discord") { var pl = Exporter.DiscordPlan(Math.Max(0.1, len), s.MB, Exporter.SourceFps(_p), _p.Clips.Max(c => Math.Min(c.W, c.H))); size = $"  ·  about {pl.h}p at {(s.Fps > 0 ? Math.Min(s.Fps, pl.fps) : pl.fps):0} fps"; if (pl.vk < 900) Warn("That will look rough. Trimming it shorter will help a lot."); }
            else if (id == "gif" && len > 15) Warn("GIFs get very big. Under about 10 seconds works best.");
            _sum.Text = Exporter.Describe(_p, mine, len) + size; _to.Text = "Saves as " + string.Join(" and ", o.Select(x => Path.GetFileName(Exporter.NextPath(x, _p)))) + " in " + Path.GetDirectoryName(Exporter.NextPath(o[0], _p));
        }
        catch (Exception e) { Log.Write("render window: " + e.Message); _sum.Text = ""; _to.Text = ""; Warn(e.Message); }
        _render.Content = _id == "both" ? "Render both" : "Render";
    }
    public void Go() { _go = Made(); if (_id == "discord") { Settings.Current.DiscordMB = Set.MB; Settings.Current.Save(); } _w.Close(); }
    public void Try(string json) { _sets[Cur] = System.Text.Json.JsonSerializer.Deserialize<RenderSet>(json)!; Build(); }
}

public partial class MainWindow
{
    // ------------------------------------------------------------ the Render queue tab
    RenderQueue? _rq; bool _queueOn;
    void ShowQueue(bool on, bool help = false)
    {
        if (on == _queueOn && (!on || help == _helpOn)) return; if (on && !_queueOn) { _files.EndPeek(); if (_full) FullScreen(false); if (_mini) Mini(false); _v?.Pause(true); Eng?.Pause(); }
        _queueOn = on; _helpOn = on && help; ViewStage.Visibility = on || Editing ? Visibility.Hidden : Visibility.Visible; EditStage.Visibility = on || !Editing ? Visibility.Hidden : Visibility.Visible;
        if (on) { FrameworkElement pg = help ? _help ??= new HelpPage(this) : _rq ??= new RenderQueue(this, (DataTemplate)FindResource("JobRow")); QueuePage.Child = pg; QueuePage.Visibility = Visibility.Visible; if (!help) _rq!.Shown(); Motion.In(pg, 0, 12, 170); } else QueuePage.Visibility = Visibility.Collapsed;
        ((UIElement)Heading.Parent).Visibility = on ? Visibility.Hidden : Visibility.Visible; MoveTab(true);
    }
    /// <summary>Back to whatever the queue was opened over.</summary>
    void LeaveQueue() { if (!_queueOn) return; ShowQueue(false); _quiet = true; (Editing ? TabEdit : _final ? TabFinal : TabView).IsChecked = true; _quiet = false; MoveTab(true); }
    /// <summary>Make room for the player. With View off, only a finished render needs it.</summary>
    void LeaveEdit() { if (!Editing) return; if (NoView) SwitchTab(false); else TabView.IsChecked = true; }
    void RenderQueue_Click(object _, RoutedEventArgs e) => TabQueue.IsChecked = true;
    public void PlayRender(string p) { if (!Paths.IsVideo(p) && !Paths.IsAudio(p)) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true }); } catch (Exception e) { Say(e.Message, true); } return; } LeaveQueue(); LeaveEdit(); Open(p); if (ShowActivated) Activate(); }
    /// <summary>Ask how to render, then add what was chosen to the queue.</summary>
    void AskRender(Project p, (double, double)? range, string format) { foreach (var o in RenderWindow.Ask(this, p, p.Name, range, format)) StartExport(p, o); }
}
