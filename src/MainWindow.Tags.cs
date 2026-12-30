using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Snapback;

/// <summary>Quick tag: the clip's game and your most recent ones, one click away.</summary>
public partial class MainWindow
{
    int _tagGen;
    async void BuildTags()
    {
        int gen = ++_tagGen; if (_path is not { } p || !Paths.IsVideo(p)) { TagRow.Children.Clear(); if (_final && _path is { } au) BuildFinal(au); return; } if (_final) { BuildFinal(p); return; } var rec = _rec; var (ranked, now) = await Task.Run(() => (Games.Ranked(), Games.For(p, rec, Library.GameDirs()))); if (gen != _tagGen || _path != p) return;
        TagRow.Children.Clear(); static double Want(FrameworkElement e) { e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return e.DesiredSize.Width; }
        var more = new Button { Style = (Style)FindResource("Flat"), Content = Ui.Tool("\uE8EC", now is null ? "All games" : "Change", "#3A465C", "#262F40", 18, 11.5), Padding = new Thickness(6, 4, 8, 4), Margin = new Thickness(3, 0, 3, 0), ToolTip = "Every game, by kind  (G)" }; more.Click += (_, _) => TagMenu(p);
        var marks = S.Marks.Union(rec?.Marks ?? []).Select(m => { var on = rec?.Marks.Contains(m) == true; var c = ((SolidColorBrush)Games.MarkBrush(m)).Color; return Chip(m, c, on, on ? $"Remove {m}" : $"Mark this clip as {m}. You can pick more than one.", () => MarkClip(p, m)); }).ToList();
        var games = new List<Button>(); if (now is not null) games.Add(GameChip(p, new(now, Games.Kind(now), 1), true)); var line = new Border { Width = 1, Height = 18, Background = Ui.R("Line"), Margin = new Thickness(9, 0, 9, 0) };
        var hint = now is null ? Caps.Note(new TextBlock { Text = "Select a tag", FontSize = 12.5, Foreground = Ui.R("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 7, 0) }) : null;
        // Everything on one line with the sound tracks when there is room for a few recent games too, otherwise on a line of its own.
        double all = CtlRow.ActualWidth - 8, need = (hint is null ? 0 : Want(hint)) + games.Sum(Want) + Want(more) + marks.Sum(Want) + 24 + (BtnMove.Visibility == Visibility.Visible ? Want(BtnMove) + 12 : 0); double tracks = TrackRow.Children.OfType<FrameworkElement>().Sum(Want) + 26; bool own = tracks + 840 > all; double left = all - need - (own ? 0 : tracks); // a fixed limit, so picking a tag never moves the row
        if (now is null) foreach (var e in ranked.Where(e => e.Last > 0 && e.Name != "Other" && !e.Name.Equals(now, StringComparison.OrdinalIgnoreCase)).Take(6)) { var c = GameChip(p, e, false); if ((left -= Want(c)) < 0) break; games.Add(c); }
        if (hint is not null) TagRow.Children.Add(hint); foreach (var g in games) TagRow.Children.Add(g); TagRow.Children.Add(more); TagRow.Children.Add(line); foreach (var m in marks) TagRow.Children.Add(m);
        Grid.SetRow(TagDock, own ? 1 : 0); TagDock.HorizontalAlignment = HorizontalAlignment.Left; TagDock.Margin = new Thickness(own ? 0 : tracks, own ? 6 : 0, 0, 0); _docks[5].Refresh();
    }
    Button GameChip(string p, Games.Entry e, bool on) => Chip(e.Name, ((SolidColorBrush)e.Kind.Brush).Color, on, on ? $"Tagged {e.Name}  ({e.Kind.Name}). Click to take it off." : $"Tag this clip {e.Name}  ({e.Kind.Name})", () => TagClip(p, on ? "" : e.Name));
    void MarkClip(string p, string m) { Games.Mark(p, m); if (p == _path) { _rec = Library.I.Get(p); BuildTags(); } }

    Button Chip(string name, Color c, bool on, string tip, Action a)
    {
        // Picked tags are filled with their color and a check. Everything else stays gray, so what this clip is stands out.
        var s = new StackPanel { Orientation = Orientation.Horizontal }; var quiet = Ui.B("#8B95A7");
        if (on) s.Children.Add(new TextBlock { Text = "\uE73E", FontFamily = Ui.Icons, FontSize = 10.5, Foreground = Brushes.White, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        s.Children.Add(new TextBlock { Text = name, FontSize = 12, FontWeight = on ? FontWeights.Bold : FontWeights.Normal, Foreground = on ? Brushes.White : quiet, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis });
        var b = new Button { Style = (Style)FindResource("Flat"), Content = s, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(3, 0, 3, 0), BorderThickness = new Thickness(1), Background = on ? new SolidColorBrush(Color.FromArgb(0x78, c.R, c.G, c.B)) : Ui.B("#0EFFFFFF"), BorderBrush = on ? new SolidColorBrush(c) : Ui.B("#24FFFFFF"), ToolTip = tip }; b.Click += (_, _) => a(); return b;
    }
    public void TagClip(string p, string? name) { Games.Set(p, name); if (p == _path) { _rec = Library.I.Get(p); UpdateClip(); } Say(name is null ? "Back to the folder's game" : name.Length == 0 ? "Tag removed" : $"Tagged {name}"); }
    List<object> TagItems(string p)
    {
        var r = Library.I.Get(p); var now = Games.For(p, r, Library.GameDirs()); var l = Games.Menu(now, n => TagClip(p, n)); l.Add(new Separator()); l.AddRange(MarkItems(p)); l.Add(new Separator());
        l.Add(Ui.Item("\uE710", "New tag…", null, () => { if (Ui.Ask(this, "New tag", "Name of the game", "") is not { } n || (n = n.Trim()).Length == 0) return; Dispatcher.BeginInvoke(() => Ui.Popup(new object[] { new MenuItem { Header = "What kind of game is it?", IsEnabled = false } }.Concat(Games.Kinds.Select(k => (object)Games.Dot(Ui.Item("", k.Name, null, () => { Games.SetKind(n, k); TagClip(p, n); }), k, false))))); }));
        l.Add(Ui.Item("\uE74D", "Take the game tag off", null, () => TagClip(p, ""), now is not null)); l.Add(Ui.Item("\uE7A7", "Use the folder's game", null, () => TagClip(p, null), r.Tag is not null)); return l;
    }
    // ---- the default folder
    /// <summary>The first time a clip comes from a new folder, offer to make that folder the default.</summary>
    void OfferFolder(string path)
    {
        FolderBar.Visibility = Visibility.Collapsed; if (!S.OfferFolders || Editing || Path.GetDirectoryName(path) is not { } dir || Library.Under(dir) || Library.Under(dir, S.RenderRoot) || Library.Under(dir, Path.GetTempPath())) return;
        // A clip inside a game's own folder means the folder above it holds all the games.
        if (Games.KindOrNull(Path.GetFileName(dir)) is not null && Directory.GetParent(dir) is { Parent: not null } up) dir = up.FullName; if (S.OfferedFolders.Contains(dir, StringComparer.OrdinalIgnoreCase)) return;
        var name = Path.GetFileName(dir.TrimEnd('\\')) is { Length: > 0 } n ? n : dir; FolderText.Text = $"Opened from \"{name}\". Show this folder every time?"; FolderText.ToolTip = dir; FolderBtns.Children.Clear();
        void Btn(string t, bool main, Action a) => FolderBtns.Children.Add(Ui.Btn(t, () => { FolderBar.Visibility = Visibility.Collapsed; S.OfferedFolders.Add(dir); a(); S.Save(); }, main));
        Btn("Set as default", true, () => { S.LibraryRoot = dir; SettingsChanged(true); if (_path is { } p) _files.Reveal(p); Say($"Set as default: {name}"); }); Btn("Not now", false, () => { }); Btn("Don't ask again", false, () => S.OfferFolders = false); FolderBar.Visibility = Visibility.Visible; Motion.In(FolderBar, 0, -8);
    }
    IEnumerable<object> MarkItems(string p) => S.Marks.Union(Library.I.Get(p).Marks).Select(m => (object)Games.Pick(m, Games.MarkBrush(m), () => Library.I.Get(p).Marks.Contains(m), () => MarkClip(p, m))).Append(Ui.Item("\uE710", "New sub-tag…", null, () => { if (Ui.Ask(this, "New sub-tag", "Such as Clutch or Fail", "") is not { } n || (n = n.Trim()).Length == 0) return; if (!S.Marks.Contains(n)) { S.Marks.Add(n); S.Save(); } if (!Library.I.Get(p).Marks.Contains(n)) MarkClip(p, n); }));
    // ---- the first screen
    void FirstScreen() { bool there = System.IO.Directory.Exists(S.LibraryRoot); FirstText.Text = !there ? $"Your clips folder isn't there right now:\n{S.LibraryRoot}" : Settings.FirstRun ? $"Your clips folder is {S.LibraryRoot}\nOpen a clip from anywhere else and you can make that folder the default." : ""; BtnFirst.Visibility = FirstText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
    void First_Click(object _, RoutedEventArgs e) => OpenDialog();
    void TagMenu(string p) => Ui.Popup(TagItems(p));
}
