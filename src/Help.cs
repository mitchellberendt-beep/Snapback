using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Snapback;

/// <summary>The Help tab: replay the tour or one part of it, read the instructions, and get updates.</summary>
public sealed class HelpPage : Border
{
    readonly MainWindow _main; readonly StackPanel _guide = new(); readonly TextBox _find = new() { FontSize = 13.5, Width = 260 }; readonly StackPanel _up = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    sealed record Part(string Title, List<string> Lines); readonly List<Part> _parts = []; readonly HashSet<string> _open = [];
    public int Shown { get; private set; }

    public HelpPage(MainWindow main)
    {
        _main = main; var body = new StackPanel { Margin = new Thickness(24, 18, 24, 30), MaxWidth = 1000 };
        var top = new DockPanel(); DockPanel.SetDock(_up, Dock.Right); top.Children.Add(_up); var h = Ui.Text("Help", false, 24); h.FontWeight = FontWeights.Bold; top.Children.Add(h); body.Children.Add(top);
        body.Children.Add(Head("Tour"));
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(-5, 0, -5, 0) }; body.Children.Add(cards);
        void C(string icon, string from, string to, string t, string d, string part)
        {
            var s = new StackPanel(); var b = Ui.Badge(icon, from, to, 34); b.HorizontalAlignment = HorizontalAlignment.Left; s.Children.Add(b); var n = Ui.Text(t, false, 15); n.FontWeight = FontWeights.SemiBold; n.Margin = new Thickness(0, 10, 0, 2); s.Children.Add(n); s.Children.Add(Ui.Text(d, true, 12.5));
            var q = new Button { Style = (Style)Application.Current.Resources["Flat"], Background = Ui.R("Raised"), Content = s, Margin = new Thickness(5), Padding = new Thickness(14), HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top, Focusable = false }; q.Click += (_, _) => _main.StartTour(part); cards.Children.Add(q);
        }
        C("\uE768", "#35B6D8", "#6C7FF2", "Whole tour", "Everything, in about two minutes", "all"); C("\uE890", "#2FB890", "#2A8FD0", "Watching", "Play, scrub, sound tracks and tags", "watch"); C("\uE7C8", "#F0655A", "#C8372D", "Capture", "Sound tracks, replay and recording", "capture"); C("\uE8C6", "#FF9A3D", "#E8543F", "Editing", "Scrub, highlight, split and effects", "edit"); C("\uE72D", "#B06CF2", "#6A4FE8", "Sharing", "Render, queue and finished videos", "render");
        var ih = new DockPanel { Margin = new Thickness(0, 14, 0, 6) }; var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); ih.Children.Add(right); var hint = Ui.Text("Search", true, 12.5); hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(0, 0, 8, 0); right.Children.Add(hint); right.Children.Add(_find); right.Children.Add(Ui.Btn("Keyboard shortcuts", () => Dialogs.Keys(_main))); ih.Children.Add(Head("Instructions", 0)); body.Children.Add(ih); body.Children.Add(_guide);
        var foot = Caps.Note(Ui.Text("Snapback is free. It uses FFmpeg and mpv, which are free software. Their licenses are in the licenses folder beside the app.", true, 12)); foot.Margin = new Thickness(2, 18, 0, 0); body.Children.Add(foot);
        Child = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; Load(); _find.TextChanged += (_, _) => Fill(); Fill(); Up(); Updates.Changed += () => Dispatcher.BeginInvoke(Up);
    }
    static TextBlock Head(string t, double above = 16) { var h = Ui.Text(t, false, 15); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(2, above, 0, 6); h.VerticalAlignment = VerticalAlignment.Center; return h; }
    void Load()
    {
        using var r = new StreamReader(typeof(HelpPage).Assembly.GetManifestResourceStream("guide.md")!); Part? now = null;
        while (r.ReadLine() is { } l) { if (l.StartsWith("## ")) _parts.Add(now = new(l[3..].Trim(), [])); else if (now is not null && l.Trim().Length > 0) now.Lines.Add(l.Trim()); }
    }
    static string Bare(string s) => s.Replace("**", "").Replace("`", "");
    public void Find(string s) => _find.Text = s; public void Toggle(string title) { if (!_open.Remove(title)) _open.Add(title); Fill(); }
    void Fill()
    {
        _guide.Children.Clear(); Shown = 0; var q = _find.Text.Trim();
        foreach (var p in _parts)
        {
            var lines = q.Length == 0 ? p.Lines : p.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ? p.Lines : p.Lines.Where(l => Bare(l).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(); if (lines.Count == 0) continue; Shown += lines.Count; bool open = q.Length > 0 || _open.Contains(p.Title);
            var row = new DockPanel(); var arrow = new TextBlock { Text = open ? "\uE70D" : "\uE76C", FontFamily = Ui.Icons, FontSize = 11, Foreground = Ui.R("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }; row.Children.Add(arrow); var t = Ui.Text(p.Title, false, 14); t.FontWeight = FontWeights.SemiBold; row.Children.Add(t);
            var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Background = Ui.R("Raised"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(13, 9, 13, 9), Margin = new Thickness(0, 3, 0, 3), Focusable = false }; b.Click += (_, _) => { if (q.Length == 0) Toggle(p.Title); }; _guide.Children.Add(b); if (!open) continue;
            var s = new StackPanel { Margin = new Thickness(18, 4, 14, 10) }; foreach (var l in lines) s.Children.Add(Line(l)); _guide.Children.Add(s);
        }
        if (_guide.Children.Count == 0) { var none = Caps.Note(Ui.Text("Nothing about that here. Try another word.", true, 13)); none.Margin = new Thickness(4, 12, 0, 0); _guide.Children.Add(none); }
    }
    static FrameworkElement Line(string l)
    {
        bool dot = l.StartsWith("- "); var num = Regex.Match(l, @"^(\d+)\.\s"); var text = dot ? l[2..] : num.Success ? l[num.Length..] : l; bool sub = !dot && !num.Success && l.StartsWith("**") && l.EndsWith("**"); var t = new TextBlock { FontSize = sub ? 14 : 13.5, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Foreground = sub ? Ui.R("Fg") : Ui.B("#C9D1DF"), Margin = new Thickness(0, sub ? 10 : 3, 0, 3) };
        foreach (Match m in Regex.Matches(text, @"\*\*(.+?)\*\*|`(.+?)`|[^*`]+|[*`]")) t.Inlines.Add(m.Groups[1].Success ? new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold, Foreground = Ui.R("Fg") } : new Run(m.Groups[2].Success ? m.Groups[2].Value : m.Value)); if (!dot && !num.Success) return t;
        var d = new DockPanel(); var mark = new TextBlock { Text = dot ? "•" : num.Groups[1].Value + ".", Width = 18, FontSize = 13.5, LineHeight = 20, Foreground = Ui.R("Accent"), Margin = new Thickness(0, 3, 0, 0) }; d.Children.Add(mark); d.Children.Add(t); return d;
    }
    void Up()
    {
        _up.Children.Clear(); var v = Updates.Mine; string says = Updates.State switch { Updates.S.Checking => "Checking…", Updates.S.Current => "You have the newest version", Updates.S.Found => $"Version {Updates.Found!.Version} is out", Updates.S.Loading => $"Downloading {Updates.Progress * 100:0}%", Updates.S.Ready => "Ready to finish", Updates.S.Failed => Updates.Problem, _ => "" };
        var t = Ui.Text($"Version {v.Major}.{v.Minor}.{v.Build}" + (says.Length > 0 ? "  ·  " + says : ""), true, 12.5); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 6, 0); if (Updates.Found is { Notes.Count: > 0 } f) t.ToolTip = "New in this version:\n" + string.Join("\n", f.Notes.Select(n => "•  " + n)); _up.Children.Add(t);
        if (!Updates.On) return; if (Updates.State is Updates.S.Found) _up.Children.Add(Ui.Btn("Update", _main.UpdateNow, true)); else if (Updates.State is Updates.S.Ready) _up.Children.Add(Ui.Btn("Restart to finish", _main.UpdateNow, true)); else if (Updates.State is not (Updates.S.Checking or Updates.S.Loading)) _up.Children.Add(Ui.Btn("Check for updates", () => _ = Updates.Check()));
    }
}

public partial class MainWindow
{
    HelpPage? _help; bool _helpOn;
    /// <summary>Look for a new version shortly after opening, and show one small button if there is one.</summary>
    async void WatchUpdates()
    {
        Updates.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            BtnUpdate.Visibility = Updates.State is Updates.S.Found or Updates.S.Loading or Updates.S.Ready ? Visibility.Visible : Visibility.Collapsed; UpdateText.Text = Updates.State == Updates.S.Loading ? $"{Updates.Progress * 100:0}%" : Updates.State == Updates.S.Ready ? "Restart to update" : "Update";
            BtnUpdate.ToolTip = Updates.Found is { } f ? $"Snapback {f.Version}" + (f.Notes.Count > 0 ? "\n" + string.Join("\n", f.Notes.Select(n => "•  " + n)) : "") : null;
        });
        await Task.Run(Updates.Tidy); if (!S.CheckUpdates || !Updates.On) return; await Task.Delay(4000); await Updates.Check();
    }
    /// <summary>One click downloads it, one more restarts. Closing Snapback instead finishes it too.</summary>
    public async void UpdateNow()
    {
        if (Updates.State == Updates.S.Found) { await Updates.Download(); if (Updates.State == Updates.S.Failed) Say(Updates.Problem, true); else if (Updates.State == Updates.S.Ready) Say("Update ready. Restart now or later."); return; }
        if (Updates.State != Updates.S.Ready) return; Updates.Restart(); Close(); if (IsVisible) Updates.Stay();
    }
    void Update_Click(object s, RoutedEventArgs e) => UpdateNow();
}
