using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Snapback;

/// <summary>The menus that open upwards when the mouse rests on an editing button.</summary>
public partial class MainWindow
{
    readonly Dictionary<string, ButtonBase> _tb = new(); Func<FrameworkElement?>? _qMake; ButtonBase? _qBtn;

    /// <summary>Resting on the button opens the menu. With <paramref name="click"/>, so does clicking it.</summary>
    void Hovers(string id, Func<FrameworkElement?> make, bool click = false)
    {
        var b = _tb[id]; b.ToolTip = null; b.MouseEnter += (_, _) => { if (_qBtn == b && _qp.IsOpen) return; QuickOver(null, () => b.IsMouseOver, () => Above(b)); _qMake = make; _qBtn = b; }; b.MouseLeave += (_, _) => { if (!_qp.IsOpen) _qWait.Stop(); };
        b.Click += (_, _) => { if (click) OpenFor(id, make); else CloseQuick(); }; _menus[id] = make;
    }
    readonly Dictionary<string, Func<FrameworkElement?>> _menus = new();
    void OpenFor(string id, Func<FrameworkElement?> make) { CloseQuick(); var b = _tb[id]; _qClip = null; _qOver = () => b.IsMouseOver; _qPlace = () => Above(b); _qMake = make; _qBtn = b; OpenQuick(); }
    /// <summary>Above the button, and never past the right edge of the window.</summary>
    void Above(FrameworkElement b)
    {
        _qp.PlacementTarget = b; _qp.Placement = PlacementMode.Top; _qp.PlacementRectangle = Rect.Empty; _qp.VerticalOffset = 5; double x = b.TranslatePoint(new Point(), Root).X, w = 0; if (_qp.Child is { } c) { c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); w = c.DesiredSize.Width; } _qp.HorizontalOffset = Math.Max(-x, Math.Min(-6, Root.ActualWidth - x - w - 4));
    }

    void InitHovers()
    {
        Hovers("Split", () => Rows("Split", [Ui.Item("\uE8C6", "Split at the red line", "S", Split, Full), Ui.Item("\uE76B", "Trim start to the red line", "[", () => TrimTo(true), Full), Ui.Item("\uE76C", "Trim end to the red line", "]", () => TrimTo(false), Full), new Separator(), Ui.Item("\uE8C6", "Make the highlighted part its own clip", "S", OwnClip, Full && Lit), Ui.Item("\uE7A8", "Keep only the highlighted part", null, KeepRange, Full && Lit), Ui.Item("\uE722", "Add a freeze frame here", null, Freeze, Any)]));
        Hovers("Delete", () => Rows("Delete", [Ui.Item("\uE74D", Line.Many ? $"Delete {Line.Count} and close the gaps" : Lit ? "Remove the highlighted part" : "Delete and close the gap", "Del", DeleteSel, Lit || Line.Selected is not null), Ui.Item("\uE75C", "Remove it and leave blank space", "Shift+Del", BlankLit, Full && (Lit || Line.Many)), new Separator(), Ui.Item("\uE8C6", "Close all gaps", null, CloseGaps, _p.HasGaps)]));
        Hovers("crop", CropMenu); Hovers("trans", TransMenu); Hovers("fx", FxMenu);
        Hovers("Waveforms", () => Rows("Waveforms", WaveItems()), true); Hovers("Import", ImportMenu);
        Hovers("Loop", () => Rows("Loop", [Ui.Item("\uE8EE", LoopOn ? "Stop looping" : "Loop the highlighted part", null, () => LoopLit(!LoopOn), Lit || LoopOn), Ui.Item("\uE768", "Play the highlighted part", null, PlayLit, Lit), new Separator(), Ui.Item("\uE8B3", "Highlight everything", null, LightAll, Full), Ui.Item("\uE711", "Clear the highlight", "Esc", () => Light(null), Lit)]));
        Hovers("Projects", () => Rows("Projects", ProjectItems()), true); Hovers("Save", () => Rows("Save", [Ui.Item("\uE74E", "Save project", "Ctrl+S", SaveFile, Full), Ui.Item("\uE792", "Save project as…", "Ctrl+Shift+S", SaveFileAs, Full), new Separator(), Ui.Item("\uE838", "Show project in folder", null, () => { if (_p.File is { } f && File.Exists(f)) Reveal(f); }, _p.File is { } g && File.Exists(g))])); _tb["View"] = _viewBtn; Hovers("View", () => Rows("View", ViewItems()));
        Hovers("Fit", () => Rows("Zoom the timeline", [Ui.Item("\uE9A6", "Fit everything", null, () => Line.Fit(), Full), Ui.Item("\uE8B3", "Fit the highlighted part", null, () => { if (Line.Range is not { } r) return; Line.Pps = Math.Clamp((Line.ActualWidth - 80) / Math.Max(0.05, r.b - r.a), 0.02, 2400); Line.Scroll = Math.Max(0, r.a * Line.Pps - 40); Line.Refresh(); }, Lit)]));
    }
    /// <summary>Any: there is a picture to work on. Full: there is anything at all, added audio included.</summary>
    bool Any => _p.Clips.Count > 0; bool Full => _p.Clips.Count + _p.Audio.Count > 0;
    const string Nothing = "The timeline is empty. Add a clip, import a sound or record your voice."; string NoPicture => Full ? "This needs a video clip. There's no picture on the timeline to change." : "This needs a video clip. Add one to the timeline first.";

    // ---- building blocks
    static StackPanel Sheet(string title, string? note, double w)
    {
        var s = new StackPanel { Width = w }; s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(2, 0, 0, note is null ? 4 : 0) });
        if (note is not null) { var n = Caps.Note(Ui.Text(note, true, 11.5)); n.TextWrapping = TextWrapping.Wrap; n.Margin = new Thickness(2, 1, 0, 4); s.Children.Add(n); } return s;
    }
    /// <summary>The same entries as a right-click menu, as a plain list.</summary>
    FrameworkElement Rows(string title, IEnumerable<object> items) { var s = Sheet(title, null, 288); Fill(s, items); return s; }
    void Fill(Panel s, IEnumerable<object> items)
    {
        foreach (var o in items)
        { if (o is TextBlock tb0) { s.Children.Add(tb0); continue; }
            if (o is Separator) { s.Children.Add(new Border { Height = 1, Background = Ui.R("Line"), Margin = new Thickness(2, 4, 2, 4) }); continue; } if (o is not MenuItem m) continue;
            if (m.Items.Count > 0) { s.Children.Add(Ui.Text((m.Header as string ?? "").Trim(), true, 11.5)); ((FrameworkElement)s.Children[^1]).Margin = new Thickness(8, 5, 0, 1); var subs = m.Items.Cast<object>().Take(6).ToList(); m.Items.Clear(); Fill(s, subs); continue; }
            var d = new DockPanel { LastChildFill = true }; var ic = new Border { Width = 26 }; void Icon() { var i = m.Icon as UIElement; m.Icon = null; ic.Child = i; } Icon(); d.Children.Add(ic); if (m.InputGestureText is { Length: > 0 } k) { var t = Ui.Text(k, true, 11.5); t.Margin = new Thickness(10, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Right); d.Children.Add(t); }
            d.Children.Add(new TextBlock { Text = m.Header as string ?? "", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var b = new Button { Style = (Style)FindResource("Flat"), Content = d, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(4, 6, 8, 6), IsEnabled = m.IsEnabled, Opacity = m.IsEnabled ? 1 : 0.42, Tag = m.Header }; b.Click += (_, _) => { if (!m.StaysOpenOnClick) CloseQuick(); m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, m)); if (m.StaysOpenOnClick) Icon(); }; s.Children.Add(b);
        }
    }
    /// <summary>Fill a menu with the same picture buttons the side panel uses.</summary>
    void InMenu(StackPanel s, Action fill) { var home = _box; _box = s; try { fill(); } finally { _box = home; } }

    // ---- the menus
    FrameworkElement CropMenu()
    {
        var c = Here; void Zoom(double z) { if (c is null) return; c.Crop.Clear(); c.Zoom = z; Commit(); }
        var l = new List<object> { Ui.Item("\uE7A8", "Crop the whole video", "C", () => OpenCrop(null), Any), Ui.Item("\uE7A8", "Crop this clip only", null, () => OpenCrop(c), c is not null), new Separator() };
        foreach (var z in new[] { 1.25, 1.5, 2 }) l.Add(Ui.Item("\uE8A3", $"Zoom this clip in, {z:0.##}×", null, () => Zoom(z), c is not null, c is not null && c.Crop.Count == 0 && Math.Abs(c.Zoom - z) < 0.01));
        l.Add(Ui.Item("\uE71F", "Zoom off", null, () => Zoom(1), c is not null && (c.Crop.Count > 0 || Math.Abs(c.Zoom - 1) > 0.01))); l.Add(new Separator()); l.Add(Ui.Item(_p.NoCrop ? "\uE7B3" : "\uED1A", _p.NoCrop ? "Turn all crops back on" : "Turn all crops off", null, () => Bypass(_p.NoFx, !_p.NoCrop), Any)); l.Add(Ui.Item("\uE74D", "Remove the whole-video crop", null, () => { _p.Crop.Clear(); Commit(); }, _p.Crop.Count > 0)); if (Any) return Rows("Crop", l); var none = Sheet("Crop", NoPicture, 288); Fill(none, l); return none;
    }
    FrameworkElement TransMenu()
    {
        int i = CutHere(); bool has = i > 0 && _p.Clips[i].Over > 0; var s = Sheet("Transitions", i > 0 ? $"Click one for the cut at {Ui.Time(_p.StartOf(i), true)}. The clips overlap by themselves" : "Put two clips side by side, then click one to join them", 452);
        InMenu(s, () => { var g = Tiles(Trans.All, t => (t.Icon, t.Name, t.From, t.To, has && _p.Clips[i].Trans == t.Id, t.Sound.Length > 0 ? t.Name + ", with sound" : t.Name), t => { CloseQuick(); AddTrans(t.Id); }); g.Columns = 6; }); if (has) Fill(s, [new Separator(), Ui.Item("\uE713", "Length and sound…", "X", () => SetTool("trans")), Ui.Item("\uE74D", "Remove this transition", null, () => RemoveTrans(_p.Clips[i]))]); return s;
    }
    FrameworkElement FxMenu()
    {
        var c = _qClip ?? Here; bool all = c is null; var l = all ? _p.Fx : c!.Fx; var s = Sheet(S.FxUsed.Count > 0 ? "Quick effects, recent first" : "Quick effects", !Any ? NoPicture : all ? "Added to the whole video" : "Added to " + Caps.Up(Path.GetFileNameWithoutExtension(c!.Path)), 262);
        InMenu(s, () => Tiles(QuickList(), d => (d.Icon, d.Name, d.From, d.To, l.Any(f => f.Type == d.Id), l.Any(f => f.Type == d.Id) ? "Take it off" : "Add " + d.Name), d => { CloseQuick(); if (Any) AddFx(d.Id, c); else Say(NoPicture); }));
        Fill(s, [new Separator(), Ui.Item("\uE790", "All effects…", "E", () => SetTool("fx"), Any)]); return s;
    }
    FrameworkElement ImportMenu()
    {
        var l = new List<object> { Ui.Item("\uE8E5", "Choose files…", "Ctrl+I", ImportDialog) }; void Sounds(string title, IEnumerable<string> files) { var f = files.ToList(); if (f.Count == 0) return; l.Add(new Separator()); l.Add(new TextBlock { Text = title, FontSize = 12, FontStyle = FontStyles.Italic, Foreground = Ui.R("Dim"), Margin = new Thickness(12, 2, 0, 3) }); foreach (var x in f) l.Add(Ui.Item("\uE8D6", Path.GetFileNameWithoutExtension(x), null, () => AddToTimeline([x]))); }
        var used = S.SoundsUsed.Where(File.Exists).Take(6).ToList(); Sounds("Used recently", used);
        try { Sounds("New in " + Path.GetFileName(S.AudioFolder.TrimEnd('\\')), new DirectoryInfo(S.AudioFolder).EnumerateFiles().Where(x => Paths.IsAudio(x.FullName) && !used.Contains(x.FullName, StringComparer.OrdinalIgnoreCase)).OrderByDescending(x => x.LastWriteTimeUtc).Take(6).Select(x => x.FullName)); } catch { }
        return Rows("Import", l);
    }
}
