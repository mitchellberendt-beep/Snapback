using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Snapback;

/// <summary>Update folders: puts tagged clips into matching folders on the drive, such as Fortnite, then Goofy inside it. Nothing moves until it is confirmed.</summary>
public static class Folders
{
    public sealed record Step(string Path, string Dir, bool Sure) { public bool New => !Directory.Exists(Dir); }

    /// <summary>Where every known clip should go, leaving out the ones that are already right. Also counts tagged clips with no game to go by.</summary>
    public static (List<Step> steps, int noGame) Plan(IEnumerable<string> clips)
    {
        var s = Settings.Current; var root = s.LibraryRoot.TrimEnd('\\'); var dirs = Library.GameDirs(); var steps = new List<Step>(); int none = 0;
        foreach (var p in clips)
        {
            if (!Paths.IsVideo(p) || !Library.Under(p)) continue; var r = Library.I.Get(p); var at = p[(root.Length + 1)..].Split('\\'); if (at.Length > 3) continue;
            string? game = at.Length > 1 ? at[0] : null, sub = at.Length > 2 ? at[1] : null; if (sub is not null && !IsTag(sub, r)) continue; // a folder of your own
            // A game you picked decides. Otherwise a clip stays with the game folder it is in, and a loose one goes by the game OBS recorded.
            bool picked = r.Tag is { Length: > 0 }; string? home = picked || game is null ? Library.FolderFor(r, dirs)?.dir : Path.Combine(root, game); if (home is null) { if (r.Marks.Count > 0) none++; continue; }
            bool same = game is not null && home.Equals(Path.Combine(root, game), StringComparison.OrdinalIgnoreCase); string? tag = r.Marks.Count == 0 ? same ? sub : null : same && sub is not null && r.Marks.Any(m => Name(m).Equals(sub, StringComparison.OrdinalIgnoreCase)) ? sub : Name(r.Marks[0]);
            var to = string.IsNullOrEmpty(tag) ? home : Path.Combine(home, tag); if (!Library.IsIn(p, to)) steps.Add(new(p, to, picked || r.Marks.Count > 0 || Directory.Exists(home)));
        }
        return (steps, none);
    }
    static string Name(string tag) => Paths.SafeName(tag);
    static bool IsTag(string folder, ClipRecord r) => Settings.Current.Marks.Concat(r.Marks).Any(m => Name(m).Equals(folder, StringComparison.OrdinalIgnoreCase));
    /// <summary>"Fortnite › Goofy"</summary>
    public static string Shown(string dir) => Library.Under(dir) && dir.Length > Settings.Current.LibraryRoot.TrimEnd('\\').Length ? dir[(Settings.Current.LibraryRoot.TrimEnd('\\').Length + 1)..].Replace("\\", " › ") : dir;

    /// <summary>Explains itself, lists every move, and hands back the ones to make. Undo is true when the last update should be taken back instead.</summary>
    public static (List<Step> go, bool undo) Ask(Window owner, List<Step> steps, int none, int last)
    {
        List<Step> go = []; bool undo = false; var w = Ui.Dialog(owner, "Update folders", 660); var s = new StackPanel { Margin = new Thickness(18) };
        void Line(string t, bool dim = true, double top = 0) { var x = Ui.Text(t, dim, dim ? 12.5 : 14); x.TextWrapping = TextWrapping.Wrap; x.Margin = new Thickness(0, top, 0, 0); if (!dim) x.FontWeight = FontWeights.SemiBold; s.Children.Add(x); }
        Line("Match your folders to your tags", false); Line("Moves tagged clips into matching folders on your drive, so File Explorer is sorted the same way. The game picks the folder, and a tag such as Goofy picks a folder inside it: Fortnite › Goofy.", true, 5);
        Line("•  Nothing moves until you click Update folders below.\n•  A clip with several tags goes by the first one you picked.\n•  Clips are only moved. Nothing is renamed, replaced or deleted, except that a clip gets a number if its name is already taken.\n•  Clips in folders you made yourself inside a game folder are left alone.", true, 8);
        var boxes = new List<(CheckBox c, Step x)>(); var l = new StackPanel();
        foreach (var g in steps.GroupBy(x => x.Dir, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key))
        {
            var h = new TextBlock { FontSize = 13, Margin = new Thickness(0, 9, 0, 2) }; h.Inlines.Add(new Run(Shown(g.Key)) { Foreground = Ui.R("Accent"), FontWeight = FontWeights.SemiBold }); if (g.First().New) h.Inlines.Add(new Run("   new folder") { Foreground = Ui.R("Dim"), FontStyle = FontStyles.Italic }); l.Children.Add(h);
            foreach (var x in g.OrderBy(x => x.Path)) { var from = Path.GetDirectoryName(x.Path)!; var tx = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 570, ToolTip = x.Path }; tx.Inlines.Add(Caps.Up(Path.GetFileNameWithoutExtension(x.Path))); tx.Inlines.Add(new Run("   from " + (Library.IsIn(x.Path, Settings.Current.LibraryRoot) ? "your clips folder" : Shown(from))) { Foreground = Ui.R("Dim") }); var c = new CheckBox { Content = tx, IsChecked = x.Sure, Margin = new Thickness(4, 2, 0, 2) }; boxes.Add((c, x)); l.Children.Add(c); }
        }
        if (steps.Count == 0) Line("Every clip is already in the right folder.", false, 16); else { Line($"{steps.Count} clip{(steps.Count == 1 ? "" : "s")} to move. Untick any you want to leave where they are.", false, 16); s.Children.Add(new ScrollViewer { Content = l, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); }
        if (none > 0) Line($"{none} tagged clip{(none == 1 ? " has" : "s have")} no game yet, so {(none == 1 ? "it stays" : "they stay")} where {(none == 1 ? "it is" : "they are")}. Pick a game for {(none == 1 ? "it" : "them")} first.", true, 10);
        var b = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false }; if (last > 0) { var u = Ui.Btn($"Undo last update ({last})", () => { undo = true; w.Close(); }); DockPanel.SetDock(u, Dock.Left); b.Children.Add(u); }
        var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); b.Children.Add(right); right.Children.Add(Ui.Btn(steps.Count == 0 ? "Close" : "Cancel", w.Close)); if (steps.Count > 0) right.Children.Add(Ui.Btn("Update folders", () => { go = boxes.Where(x => x.c.IsChecked == true).Select(x => x.x).ToList(); w.Close(); }, true));
        s.Children.Add(b); w.Content = s; w.ShowDialog(); return (go, undo);
    }
}

public partial class MainWindow
{
    /// <summary>What the last update moved, and the folders it made, so it can be taken back.</summary>
    List<(string from, string to)> _sorted = []; List<string> _madeDirs = []; bool _sorting; int _pend;
    static List<string> OnDrive() { try { return Directory.EnumerateFiles(Settings.Current.LibraryRoot, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 2 }).ToList(); } catch (Exception e) { Log.Write("folders: " + e.Message); return []; } }
    async void SortAll()
    {
        if (_sorting) return; if (!Directory.Exists(S.LibraryRoot)) { Say("Your clips folder isn't available right now.", true); return; } _sorting = true;
        try { var (steps, none) = await Task.Run(() => Folders.Plan(OnDrive())); var (go, undo) = Folders.Ask(this, steps, none, _sorted.Count(m => File.Exists(m.to))); if (undo) await Unsort(); else if (go.Count > 0) await SortNow(go); }
        catch (Exception e) { Log.Write("folders: " + e); Say(e.Message, true); } finally { _sorting = false; Pending(); }
    }
    async Task SortNow(List<Folders.Step> go)
    {
        _sorted = []; _madeDirs = []; int bad = 0;
        foreach (var x in go)
        {
            for (var d = x.Dir; d is not null && Library.Under(d) && !Directory.Exists(d); d = Path.GetDirectoryName(d)) if (!_madeDirs.Contains(d)) _madeDirs.Add(d);
            string? to = null; if (await FileOpAsync(x.Path, () => to = Library.I.Move(x.Path, x.Dir, false), "") && to is not null) _sorted.Add((x.Path, to)); else bad++;
        }
        Say($"Moved {_sorted.Count} clip{(_sorted.Count == 1 ? "" : "s")}. To undo, open Update folders again." + (bad > 0 ? $" {bad} couldn't be moved." : ""), bad > 0);
    }
    async Task Unsort()
    {
        int n = 0; var left = new List<(string, string)>();
        foreach (var (from, to) in _sorted)
        {
            if (!File.Exists(to)) continue; string? back = null; if (!await FileOpAsync(to, () => back = Library.I.Move(to, Path.GetDirectoryName(from)!, false), "") || back is null) { left.Add((from, to)); continue; } n++;
            if (!back.Equals(from, StringComparison.OrdinalIgnoreCase) && !File.Exists(from)) await FileOpAsync(back, () => Library.I.Rename(back, Path.GetFileName(from)), "");
        }
        foreach (var d in _madeDirs.OrderByDescending(d => d.Length)) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch (Exception e) { Log.Write("folders: " + e.Message); } // only folders this made, and only when empty
        _sorted = left; Say($"Put {n} clip{(n == 1 ? "" : "s")} back" + (left.Count > 0 ? $". {left.Count} couldn't be moved." : ""), left.Count > 0);
    }
    /// <summary>How many clips are waiting, for the button under the list. Uses what is already known, without searching the drive.</summary>
    async void Pending() { int turn = ++_pend; int n = 0; try { n = await Task.Run(() => Folders.Plan(Library.I.All().Select(r => r.Path).Where(p => Library.Under(p) && File.Exists(p)).ToList()).steps.Count); } catch (Exception e) { Log.Write("folders: " + e.Message); } if (turn == _pend) _files.ToSort(n); }
}
