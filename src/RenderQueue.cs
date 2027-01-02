using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Snapback;

public sealed class RenderRecord
{
    public string Output { get; set; } = ""; public string What { get; set; } = ""; public string For { get; set; } = ""; public DateTime When { get; set; } public double Seconds { get; set; } public long Size { get; set; }
    /// <summary>Why it did not finish. Empty when it did.</summary>
    public string Problem { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public bool Tall => For == "tiktok" || What.Contains("Vertical");
}

/// <summary>Everything that was rendered, kept between sessions in renders.json.</summary>
public static class RenderHistory
{
    static readonly string File_ = Paths.In("renders.json"); public static event Action? Changed; static List<RenderRecord>? _all;
    public static List<RenderRecord> All => _all ??= Json.Read<List<RenderRecord>>(File_) ?? Found();
    /// <summary>The first time, start from what is already in the exports folder.</summary>
    static List<RenderRecord> Found()
    {
        try
        {
            var d = new DirectoryInfo(Settings.Current.RenderRoot); if (!d.Exists) return []; return d.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 2 }).Where(f => Paths.IsVideo(f.Name) || Paths.IsAudio(f.Name) || f.Extension.Equals(".gif", StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.LastWriteTime).Take(300)
                .Select(f => { var n = f.Name.ToLowerInvariant(); var to = n.Contains("_youtube_") ? "youtube" : n.Contains("_tiktok_") ? "tiktok" : ""; return new RenderRecord { Output = f.FullName, When = f.LastWriteTime, Size = f.Length, For = to, What = to == "youtube" ? "YouTube" : to == "tiktok" ? "TikTok / Shorts" : f.Extension.TrimStart('.').ToUpperInvariant() }; }).ToList();
        }
        catch (Exception e) { Log.Write("render history: " + e.Message); return []; }
    }
    public static void Add(ExportJob j, string problem = "")
    {
        long size = 0; try { if (problem.Length == 0) size = new FileInfo(j.Output).Length; } catch { }
        All.RemoveAll(r => r.Output.Equals(j.Output, StringComparison.OrdinalIgnoreCase)); All.Insert(0, new RenderRecord { Output = j.Output, What = j.What, For = j.O.Preset ?? "", When = DateTime.Now, Seconds = j.Took.TotalSeconds, Size = size, Problem = problem }); if (All.Count > 1000) All.RemoveRange(1000, All.Count - 1000); Save();
    }
    public static void Remove(RenderRecord r) { All.Remove(r); Save(); }
    public static void Clear() { All.Clear(); Save(); }
    static void Save() { Json.Write(File_, All); Changed?.Invoke(); }
}

/// <summary>What is rendering now, what is waiting, and the history with a way to each file.</summary>
public sealed class RenderQueue : Border
{
    readonly MainWindow _main; readonly StackPanel _hist = new(); readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal }; readonly Grid _none = new(); readonly StackPanel _nowBox = new(); string _show = ""; const int Max = 200;
    public RenderQueue(MainWindow main, DataTemplate row)
    {
        _main = main;
        var now = new ItemsControl { ItemTemplate = row, Focusable = false }; var v = new CollectionViewSource { Source = Exporter.Jobs }; v.IsLiveFilteringRequested = true; v.LiveFilteringProperties.Add("Done"); v.LiveFilteringProperties.Add("Failed"); v.Filter += (_, e) => e.Accepted = e.Item is ExportJob { Done: false, Failed: false }; now.ItemsSource = v.View;
        void Now() => _nowBox.Visibility = v.View.IsEmpty ? Visibility.Collapsed : Visibility.Visible; ((System.Collections.Specialized.INotifyCollectionChanged)v.View).CollectionChanged += (_, _) => Now();
        _nowBox.Children.Add(Head("Rendering now")); _nowBox.Children.Add(now); Now();
        var body = new StackPanel { Margin = new Thickness(24, 4, 24, 24), MaxWidth = 1280 }; body.Children.Add(_nowBox); body.Children.Add(_hist); _none.Margin = new Thickness(0, 70, 0, 0); _none.Children.Add(Ui.Empty("\uEDE1", "Nothing rendered here yet", "Finished renders show up here, ready to open, post or find on your PC.")); body.Children.Add(_none);
        var top = new DockPanel { Margin = new Thickness(24, 18, 24, 8), MaxWidth = 1280 }; var open = Ui.Btn("Open exports folder", () => MainWindow.OpenFolder(Settings.Current.RenderRoot)); DockPanel.SetDock(open, Dock.Right); var clear = Ui.Btn("Clear history", () => { if (RenderHistory.All.Count > 0 && Ui.Confirm(_main, "Clear the history?", "This only empties the list. The rendered files stay where they are.", "Clear list")) RenderHistory.Clear(); }); clear.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(clear, Dock.Right); top.Children.Add(open); top.Children.Add(clear); top.Children.Add(_tabs);
        var g = new DockPanel(); DockPanel.SetDock(top, Dock.Top); g.Children.Add(top); g.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }); Child = g; RenderHistory.Changed += Later;
    }
    /// <summary>The list is only brought up to date while it can be seen.</summary>
    public void Shown() => Fill(); void Later() => Dispatcher.BeginInvoke(() => { if (IsVisible) Fill(); });
    static TextBlock Head(string t) { var h = Ui.Text(t, false, 17); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(2, 12, 0, 7); return h; }
    static string Group(RenderRecord r) => r.For == "youtube" ? "youtube" : r.Tall ? "tiktok" : Paths.IsAudio(r.Output) ? "audio" : "other";
    public int Rows { get; private set; }
    public void Show(string what) { _show = what; Fill(); }
    async void Fill()
    {
        var all = RenderHistory.All.ToList(); _tabs.Children.Clear();
        foreach (var (id, name) in new[] { ("", "All"), ("youtube", "YouTube"), ("tiktok", "TikTok"), ("audio", "Audio"), ("other", "Other") }) { var b = Ui.Btn($"{name}   {(id == "" ? all.Count : all.Count(r => Group(r) == id))}", () => Show(id)); if (id == _show) { b.Background = Ui.R("OnG"); b.FontWeight = FontWeights.SemiBold; } b.Margin = new Thickness(0, 0, 7, 0); _tabs.Children.Add(b); }
        var l = all.Where(r => _show == "" || Group(r) == _show).Take(Max).ToList(); var there = await Task.Run(() => l.Select(r => File.Exists(r.Output)).ToList()); _hist.Children.Clear(); string day = ""; Rows = l.Count;
        for (int i = 0; i < l.Count; i++) { var d = l[i].When.Date == DateTime.Today ? "Today" : l[i].When.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : l[i].When.ToString(l[i].When.Year == DateTime.Today.Year ? "dddd, MMMM d" : "MMMM d, yyyy"); if (d != day) _hist.Children.Add(Head(day = d)); _hist.Children.Add(Row(l[i], there[i])); }
        _none.Visibility = l.Count > 0 || !_nowBox.Visibility.Equals(Visibility.Collapsed) ? Visibility.Collapsed : Visibility.Visible;
    }
    Border Row(RenderRecord r, bool there)
    {
        bool ok = there && r.Problem.Length == 0, video = Paths.IsVideo(r.Output); var pic = new Border { Width = 104, Height = 59, CornerRadius = new CornerRadius(11), Background = Ui.B("#1A2231"), Margin = new Thickness(0, 0, 13, 0) }; pic.Child = new TextBlock { Text = video ? "\uE714" : "\uE8D6", FontFamily = Ui.Icons, FontSize = 20, Foreground = Ui.B("#5C6370"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; if (ok && video) Pic(pic, r.Output);
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var name = Ui.Text(Caps.Up(Path.GetFileName(r.Output)), false, 14); name.FontWeight = FontWeights.SemiBold; name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = r.Output; t.Children.Add(name);
        var took = r.Seconds >= 1 ? $"  ·  took {(r.Seconds < 60 ? $"{r.Seconds:0} seconds" : TimeSpan.FromSeconds(r.Seconds).ToString(@"m\:ss"))}" : ""; var info = Ui.Text($"{r.When:h:mm tt}  ·  {r.What}{(r.Size > 0 ? "  ·  " + Exporter.Size(r.Size) : "")}{took}", true, 12); info.Margin = new Thickness(0, 3, 0, 0); info.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(info);
        var where = Ui.Text(r.Problem.Length > 0 ? r.Problem : there ? Path.GetDirectoryName(r.Output)! : "This file was moved, renamed or deleted.", true, 12); where.Margin = new Thickness(0, 2, 0, 0); where.TextTrimming = TextTrimming.CharacterEllipsis; where.ToolTip = r.Output; if (!ok) where.Foreground = Ui.B("#F0897E"); t.Children.Add(where);
        var b = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) }; void Add(Button x) { x.Margin = new Thickness(6, 0, 0, 0); b.Children.Add(x); }
        if (ok && video) Add(Ui.Btn(Group(r) == "tiktok" ? "Post to TikTok" : "Post to YouTube", () => Post(r, Group(r) == "tiktok"), true)); if (ok) { Add(Ui.Btn("Open", () => _main.PlayRender(r.Output))); Add(Ui.Btn("Show file", () => MainWindow.Reveal(r.Output))); }
        Add(Ui.Btn("···", () => Ui.Popup([Ui.Item("\uE898", "Post to YouTube", null, () => Post(r, false), ok && video), Ui.Item("\uE898", "Post to TikTok", null, () => Post(r, true), ok && video), Ui.Item("\uE8F2", "Copy for Discord", null, () => _main.DiscordFile(r.Output), ok && video), Ui.Item("\uE8C8", "Copy file", null, () => MainWindow.CopyFile(r.Output), ok), Ui.Item("\uE71B", "Copy where it is saved", null, () => { try { Clipboard.SetText(r.Output); } catch { } }), new Separator(), Ui.Item("\uE711", "Remove from this list", null, () => RenderHistory.Remove(r))])));
        var d = new DockPanel(); DockPanel.SetDock(pic, Dock.Left); DockPanel.SetDock(b, Dock.Right); d.Children.Add(pic); d.Children.Add(b); d.Children.Add(t); return new Border { Child = d, Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 9, 12, 9), Margin = new Thickness(0, 0, 0, 7) };
    }
    static async void Pic(Border b, string path) { if ((await Thumbs.Get(path, 1) ?? await Thumbs.Get(path, 0)) is { } i) { b.Background = new ImageBrush(i) { Stretch = Stretch.UniformToFill }; b.Child = null; } }
    /// <summary>Open the site's own upload page with the file ready to paste. You stay in charge of signing in and posting.</summary>
    void Post(RenderRecord r, bool tiktok) => PostFile(_main, r.Output, tiktok);
    public static void PostFile(MainWindow main, string path, bool tiktok)
    {
        try { var o = new DataObject(); o.SetFileDropList([path]); o.SetText(path); Clipboard.SetDataObject(o, true); } catch (Exception e) { Log.Write("clipboard: " + e.Message); }
        try { Process.Start(new ProcessStartInfo(tiktok ? "https://www.tiktok.com/tiktokstudio/upload" : "https://www.youtube.com/upload") { UseShellExecute = true }); main.Say("The upload page is opening. Click Select file, then press Ctrl+V and Enter."); } catch (Exception e) { main.Say("Couldn't open the upload page: " + e.Message, true); }
    }
}
public partial class MainWindow
{
}
