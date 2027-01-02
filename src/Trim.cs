using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Snapback;

/// <summary>Whether a drive has a Recycle Bin that would really keep a file.</summary>
public static class Bin
{
    [StructLayout(LayoutKind.Sequential)] struct INFO { public int Size; public long Bytes, Items; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref INFO i);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetVolumeNameForVolumeMountPointW(string root, System.Text.StringBuilder name, int n);
    /// <summary>Why a file this big wouldn't be kept by the Recycle Bin, or null when it would.</summary>
    public static string? Problem(string path, long size)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path))!; if (root.StartsWith(@"\\") || new DriveInfo(root).DriveType != DriveType.Fixed) return "This drive has no Recycle Bin."; var i = new INFO { Size = Marshal.SizeOf<INFO>() }; if (SHQueryRecycleBinW(root, ref i) != 0) return "This drive has no Recycle Bin.";
            var n = new System.Text.StringBuilder(64); if (!GetVolumeNameForVolumeMountPointW(root, n, 64)) return null; var s = n.ToString(); int a = s.IndexOf('{'), b = s.IndexOf('}'); if (a < 0 || b < a) return null;
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + s[a..(b + 1)]); if (k?.GetValue("NukeOnDelete") is int and not 0) return "The Recycle Bin is turned off for this drive."; if (k?.GetValue("MaxCapacity") is int mb && size > mb * 1048576L) return "This clip is too big for the Recycle Bin."; return null;
        }
        catch (Exception e) { Log.Write("bin: " + e.Message); return "The Recycle Bin couldn't be checked."; }
    }
}

/// <summary>Trimming a clip in View: a slim timeline with only the picture, saved without making the video or its sound again.</summary>
public partial class MainWindow
{
    Project? _tp; History _th = new(); Timeline _tl = null!; Border _trimBox = null!; DockPanel _trimRow = null!; TextBlock _trimText = null!; ToggleButton _trimBtn = null!; bool _trimBusy, _peeked; string? _trimFor; CancellationTokenSource? _trimStop; Task? _trimJob;
    /// <summary>Trims that were started on other clips, so nothing is lost by looking at something else.</summary>
    readonly Dictionary<string, (Project p, History h)> _trims = new(StringComparer.OrdinalIgnoreCase);
    bool Trimming => _tp is not null && !Editing && !_mini;

    void InitTrim()
    {
        var tb = new StackPanel { Orientation = Orientation.Horizontal }; tb.Children.Add(new TextBlock { Text = "\uE8C6", FontFamily = Ui.Icons, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }); tb.Children.Add(new TextBlock { Text = "Trim", FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center }); _trimBtn = new ToggleButton { Style = (Style)FindResource("Flat"), Background = Ui.R("OnG"), Content = tb, Padding = new Thickness(14, 7, 15, 8), ToolTip = "Cut off what you don't need, without losing quality  (X)" }; System.Windows.Automation.AutomationProperties.SetName(_trimBtn, "Trim"); _trimBtn.Click += (_, _) => ToggleTrim(); ClipBtns.Children.Insert(0, _trimBtn);
        _tl = new Timeline { Slim = true, AllowDrop = false, VerticalAlignment = VerticalAlignment.Top, Wave = _ => false }; _trimRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 6, 0, 2) };
        var s = new StackPanel(); s.Children.Add(new Border { Background = Ui.B("#1A202C"), BorderBrush = Ui.B("#3A4C70"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(1), Child = _tl }); s.Children.Add(_trimRow);
        _trimBox = new Border { Child = s, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed }; var host = (Panel)Bar.Parent; host.Children.Insert(host.Children.IndexOf(Bar) + 1, _trimBox);
        _tl.Scrub += (t, done) => { if (!_trimBusy) TrimGo(t, done); }; _tl.Peek += t => { _peeked = true; TrimGo(t, false); _tl.SetPosition(Math.Min(_tl.Position, _tp!.Length), false); TrimSay(); };
        _tl.Committed += () => { TrimKeep(); if (_peeked) { _peeked = false; TrimGo(_tl.Position, true); } }; _tl.RangeChanged += TrimButtons; _tl.SelectionChanged += TrimButtons;
        _tl.Menu += (_, t) => { if (_trimBusy || _tp is null) return; Ui.Popup([Ui.Item("\uE8C6", "Split at the red line", "S", TrimSplit), Ui.Item("\uE74D", _tl.Many ? $"Delete {_tl.Count} parts" : "Delete this part", "Del", TrimDelete, _tl.Range is not null || _tl.Selected is not null), new Separator(), Ui.Item("\uE76B", "Trim start to the red line", "[", () => TrimSide(true)), Ui.Item("\uE76C", "Trim end to the red line", "]", () => TrimSide(false)), new Separator(), Ui.Item("\uE9A6", "Fit everything", null, () => _tl.Fit()), Ui.Item("\uE777", "Start over", null, TrimReset, _tp.Clips.Count > 1 || TrimChanged)]); };
    }

    // ---- opening and closing
    void ToggleTrim() { if (_tp is not null) TrimClose(); else TrimOpen(); }
    async void TrimOpen()
    {
        _trimBtn.IsChecked = false; if (Editing || _mini || _path is not { } p || !Paths.IsVideo(p)) return; if (IsSample(p)) { Say("The practice clip can't be trimmed. Open one of your own."); return; } if (_trimBusy) { Say("A clip is still being saved."); return; }
        try { if (_trims.TryGetValue(p, out var was)) (_tp, _th) = was; else { var n = new Project { Clips = [await Project.NewClip(p)] }; if (_path != p || _tp is not null) return; _tp = n; _th = new(); _th.Reset(n); } } catch (Exception e) { Say(e.Message, true); return; }
        _trimFor = p; _tl.P = _tp!; _tl.Selected = null; _tl.Range = null; _trimBox.Visibility = Visibility.Visible; Bar.Visibility = Visibility.Collapsed; _trimBtn.IsChecked = true; TrimRow(); _tl.Refresh(); _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _tl.Fit()); Motion.In(_trimBox, 0, 10, 140);
    }
    void TrimClose()
    {
        if (_tp is null) { _trimBtn.IsChecked = false; return; } if (_trimFor is { } f) { if (_th.CanUndo || _th.CanRedo) _trims[f] = (_tp, _th); else _trims.Remove(f); } _tp = null; _trimFor = null; _trimBox.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; _trimBtn.IsChecked = false; _lastTime = "";
    }
    /// <summary>Another clip is about to be shown, or the small player. What was set up stays for when this clip comes back.</summary>
    void TrimAway(string? to) { if (_tp is not null && !(to?.Equals(_trimFor, StringComparison.OrdinalIgnoreCase) == true)) TrimClose(); }

    // ---- where the picture is, and where that is on the slim timeline
    double TrimFps => _tp!.Clips[0].Fps; bool TrimChanged => _tp is { } p && (p.Length < p.Clips[0].SrcDuration - 0.5 / p.Clips[0].Fps || TrimMoved);
    /// <summary>Whether the pieces are in another order than in the clip.</summary>
    bool TrimMoved => _tp is { } p && p.Clips.Zip(p.Clips.Skip(1)).Any(x => x.Second.In < x.First.In);
    bool TrimAtEnd => _v is { } v && _tp!.Clips[^1] is var l && v.Time >= l.Out - 1.5 / TrimFps && v.Time < l.Out + 0.5;
    int TrimIn(double s) => _tp!.Clips.FindIndex(c => s >= c.In - 0.6 / c.Fps && s < c.Out - 0.4 / c.Fps);
    double TrimAt(double s) { int i = TrimIn(s); if (i >= 0) return Math.Clamp(_tp!.StartOf(i) + s - _tp.Clips[i].In, 0, _tp.Length); var n = _tp!.Clips.Where(c => c.In > s).MinBy(c => c.In); return n is null ? TrimMoved ? _tp.StartOf(_tp.Clips.IndexOf(_tp.Clips.MaxBy(c => c.Out)!)) : _tp.Length : _tp.StartOf(_tp.Clips.IndexOf(n)); }
    double TrimSrc(double t) { var p = _tp!; t = Math.Clamp(t, 0, Math.Max(0, p.Length - 0.5 / TrimFps)); int i = p.IndexAt(t); return p.Clips[i].ToSource(t - p.StartOf(i)); }
    void TrimGo(double t, bool done) => ScrubTo(TrimSrc(t), done);
    Clip? _tNow; int _tSeeks; bool _tRan;
    /// <summary>Plays the pieces in their order: at the end of one, carry on where the next one is in the clip.</summary>
    void TrimFrame()
    {
        double s = _v!.Time; var p = _tp!; bool Within(Clip c) => s >= c.In - 0.6 / c.Fps && s < c.Out - 0.4 / c.Fps;
        if (!_scrubbing && !_v.Seeking && _v.Loaded)
        {
            bool run = !_v.Paused || _v.Eof && _tRan, asked = _v.Seeks != _tSeeks; _tSeeks = _v.Seeks; if (asked || !run || _tNow is null || !p.Clips.Contains(_tNow)) { int i = TrimIn(s); _tNow = i >= 0 ? p.Clips[i] : null; }
            if (run && (_tNow is null || !Within(_tNow) || _v.Eof))
            {
                int i = _tNow is null ? -1 : p.Clips.IndexOf(_tNow); var next = _tNow is null ? p.Clips.Where(c => c.In > s).MinBy(c => c.In) : i + 1 < p.Clips.Count ? p.Clips[i + 1] : null; if (next is null && S.Loop) next = p.Clips[0];
                if (next is null) { _v.Pause(true); if (!_v.Eof) _v.Seek(Math.Max(0, p.Clips[^1].Out - 1 / TrimFps)); } else if (!Within(next) || _v.Eof) { _v.Seek(next.In); if (_v.Paused) _v.Pause(false); } _tNow = next ?? _tNow; _tSeeks = _v.Seeks;
            }
            _tRan = !_v.Paused;
        }
        double t = TrimAt(_v.Time); if (Math.Abs(t - _tl.Position) > 1e-4 && !_peeked) _tl.SetPosition(t, !_v.Paused); var w = Ui.Time(t, _v.Paused) + " / " + Ui.Time(p.Length, true); if (w != _lastTime) TimeText.Text = _lastTime = w; bool still = _v.Paused || _v.Eof; if (still != _lastPaused) { _lastPaused = still; UpdatePlay(); }
    }

    // ---- changing it
    void TrimKeep() { if (_tp is null) return; _th.Commit(_tp); _tl.Refresh(); TrimButtons(); }
    void TrimSplit()
    {
        if (_tp is null || _trimBusy) return; int n = _tp.Clips.Count; if (_tl.Range is { } r) { _tp.SplitAt(r.b); int i = _tp.SplitAt(r.a); _tl.Light(null); _tl.Selected = _tp.Clips[Math.Min(i, _tp.Clips.Count - 1)]; } else { int i = _tp.SplitAt(_tl.Position); if (_tp.Clips.Count > n) _tl.Selected = _tp.Clips[i]; }
        if (_tp.Clips.Count == n) Say("There's already a cut here."); TrimKeep();
    }
    void TrimDelete()
    {
        if (_tp is null || _trimBusy) return; double src = _v!.Time; var was = _tp.Clips.Select(c => c.Copy()).ToList(); if (_tl.Range is { } r) _tp.CutOut(r.a, r.b); else if (_tl.PickedClips is { Count: > 0 } l) _tp.RemoveAll(l, 0); else { Say("Click the part to take out first, or drag across it."); return; }
        if (_tp.Clips.Count == 0) { _tp.Clips.AddRange(was); _tl.Selected = null; Say("One part has to stay. To remove the whole clip, close Trim and press Delete."); TrimKeep(); return; } _tl.Selected = null; _tl.Light(null); TrimKeep(); TrimGo(TrimAt(src), true);
    }
    /// <summary>Trim the part under the red line up to it, from one side.</summary>
    void TrimSide(bool start)
    {
        if (_tp is null || _trimBusy) return; double t = Math.Min(_tl.Position, _tp.Length - 0.5 / TrimFps); var c = _tp.Clips[_tp.IndexAt(t)]; double at = c.Snap(TrimSrc(t)); if (start) c.In = Math.Min(at, c.Out - 1 / c.Fps); else c.Out = Math.Max(at, c.In + 1 / c.Fps); TrimKeep(); TrimGo(start ? _tp.StartOf(_tp.Clips.IndexOf(c)) : _tp.StartOf(_tp.Clips.IndexOf(c)) + c.Length - 0.5 / c.Fps, true);
    }
    void TrimBack(Project? p) { if (p is null || _trimBusy) return; double src = _v!.Time; _tp = p; _tl.P = p; _tl.Selected = null; _tl.Range = null; _tl.Refresh(); TrimButtons(); TrimGo(TrimAt(src), true); }
    void TrimReset() { if (_tp is null || _trimBusy) return; var c = _tp.Clips[0]; c.In = 0; c.Out = c.SrcDuration; _tp.Clips.RemoveRange(1, _tp.Clips.Count - 1); _tl.Selected = null; _tl.Range = null; TrimKeep(); }
    void TrimMark(bool start) { double t = _tl.Position, a = _tl.Range?.a ?? 0, b = _tl.Range?.b ?? _tp!.Length; if (start) a = t; else b = t; if (b <= a) { if (start) b = _tp!.Length; else a = 0; } if (b > a) _tl.Mark((a, b)); }
    /// <summary>One frame on or back, over to the next piece in the order they are in.</summary>
    void TrimStep(int n) { if (!TrimMoved) { StepFrame(n); return; } _v!.Pause(true); TrimGo(Math.Clamp(TrimAt(_v.Time) + n / TrimFps, 0, _tp!.Length), true); }
    /// <summary>The same keys as on the Edit timeline.</summary>
    bool TrimKey(Key k, bool ctrl)
    {
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift); if (_tp is null) return false; if (ctrl) { switch (k) { case Key.Z: TrimBack(shift ? _th.Redo() : _th.Undo()); return true; case Key.Y: TrimBack(_th.Redo()); return true; case Key.A: if (_tp.Clips.Count > 1 && !_tl.AllPicked) _tl.PickAll(); else _tl.Mark((0, _tp.Length)); return true; } return false; }
        switch (k)
        {
            case Key.S: TrimSplit(); return true; case Key.Delete or Key.Back: TrimDelete(); return true; case Key.OemOpenBrackets: TrimSide(true); return true; case Key.OemCloseBrackets: TrimSide(false); return true; case Key.I: TrimMark(true); return true; case Key.O: TrimMark(false); return true;
            case Key.Left: TrimStep(-1); return true; case Key.Right: TrimStep(1); return true; case Key.OemComma or Key.OemPeriod when TrimMoved: TrimStep(k == Key.OemComma ? -1 : 1); return true; case Key.Home: TrimGo(0, true); return true; case Key.End: TrimGo(_tp.Length, true); return true;
            case Key.Escape when _tl.CancelMove(): return true;
            case Key.Escape when !_full: if (_trimBusy) return true; if (_tl.Range is not null || _tl.Selected is not null) { _tl.Selected = null; _tl.Light(null); TrimButtons(); } else TrimClose(); return true;
        }
        return false;
    }

    // ---- the row under it
    Button? _tUndo, _tRedo, _tDel, _tSave, _tNew;
    void TrimRow()
    {
        _trimRow.Children.Clear(); var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); _trimRow.Children.Add(right); _tSave = Ui.Btn("Trim and replace", () => TrimSave(), true); _tSave.ToolTip = "Save the trimmed clip in place of this one. The original goes to the Recycle Bin."; right.Children.Add(_tSave); _tNew = Ui.Btn("Save as new clip", () => TrimSave(copy: true)); _tNew.ToolTip = "Save the trimmed part as its own clip in the same folder. This clip stays as it is."; right.Children.Insert(0, _tNew); right.Children.Add(Ui.Btn("Close", TrimClose));
        var left = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(left, Dock.Left); _trimRow.Children.Add(left); Button B(string icon, string tip, Action a) { var b = new Button { Style = (Style)FindResource("Icon"), Content = icon, ToolTip = tip, Focusable = false }; b.Click += (_, _) => a(); left.Children.Add(b); return b; }
        B("\uE8C6", "Split at the red line  (S)", TrimSplit); _tDel = B("\uE74D", "Delete the picked or highlighted part  (Del)", TrimDelete); B("\uE76B", "Trim start to the red line  ([)", () => TrimSide(true)); B("\uE76C", "Trim end to the red line  (])", () => TrimSide(false)); _tUndo = B("\uE7A7", "Undo  (Ctrl+Z)", () => TrimBack(_th.Undo())); _tRedo = B("\uE7A6", "Redo  (Ctrl+Y)", () => TrimBack(_th.Redo()));
        _trimText = Ui.Text("", true, 12); _trimText.TextWrapping = TextWrapping.NoWrap; _trimText.TextTrimming = TextTrimming.CharacterEllipsis; _trimText.VerticalAlignment = VerticalAlignment.Center; _trimText.Margin = new Thickness(10, 0, 8, 0); _trimRow.Children.Add(_trimText); TrimButtons();
    }
    void TrimButtons() { if (_tp is null || _tDel is null || _trimBusy) return; _tDel.IsEnabled = _tl.Range is not null || _tl.Selected is not null; _tUndo!.IsEnabled = _th.CanUndo; _tRedo!.IsEnabled = _th.CanRedo; _tSave!.IsEnabled = _tNew!.IsEnabled = TrimChanged; TrimSay(); }
    void TrimSay() { if (_tp is null || _trimBusy) return; int n = _info?.AudioTracks ?? _tp.Clips[0].Tracks; double all = _tp.Clips[0].SrcDuration; _trimText.Text = _tl.Many ? $"{_tl.Count} parts selected. Drag to move them, Delete takes them out." : TrimChanged ? (_tp.Length < all - 0.5 / TrimFps ? $"Keeps {Ui.Time(_tp.Length, true)} of {Ui.Time(all, true)}{(TrimMoved ? ", in a new order" : "")}. " : $"Keeps all {Ui.Time(all, true)}, in a new order. ") + (n > 1 ? $"All {n} sound tracks stay separate." : "The sound is copied as it is.") : _tp.Clips.Count > 1 ? "Drag a part to move it, or delete what you don't want." : "Drag the ends in, or split and delete what you don't want."; }
    /// <summary>Put a question or the progress in place of the buttons.</summary>
    void TrimAsk(string text, params (string t, Action a)[] opts)
    {
        _trimRow.Children.Clear(); _tDel = null; var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top }; DockPanel.SetDock(right, Dock.Right); _trimRow.Children.Add(right); foreach (var (t, a) in opts) right.Children.Add(Ui.Btn(t, a)); _trimText = Ui.Text(text, false, 12.5); _trimText.VerticalAlignment = VerticalAlignment.Center; _trimText.Margin = new Thickness(6, 2, 8, 2); _trimRow.Children.Add(_trimText); _trimRow.MinHeight = 30;
    }

    // ---- saving it
    /// <summary>Edits that use a clip: what is open, what was kept automatically, and saved project files.</summary>
    List<string> UsedBy(string path)
    {
        var l = new Dictionary<string, string>(); void Add(Project p) { if (p.Clips.Any(c => c.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) || p.Audio.Any(a => a.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) l[p.Id] = p.Name; }
        foreach (var p in _tabs.Select(t => t.P).Append(_p)) if (p.Edited || p.File is not null) Add(p); foreach (var r in Project.Recent(500)) Add(r.p); try { if (Directory.Exists(S.ProjectFolder)) foreach (var f in Directory.GetFiles(S.ProjectFolder, "*" + Ext)) try { if (Json.Parse<Project>(File.ReadAllText(f)) is { } p) Add(p); } catch { } } catch { } return l.Values.Distinct().ToList();
    }
    void TrimSave(Cutter.Way way = Cutter.Way.Exact, bool asked = false, bool copy = false)
    {
        if (_trimBusy || _tp is null || _trimFor is not { } path) return; if (!TrimChanged) { Say("Nothing has been trimmed yet."); return; } var keep = new List<Cutter.Piece>(); foreach (var c in _tp.Clips) if (keep.Count > 0 && Math.Abs(keep[^1].Out - c.In) < 0.002) keep[^1] = keep[^1] with { Out = c.Out }; else keep.Add(new(c.In, c.Out));
        if (!asked && !copy && UsedBy(path) is { Count: > 0 } u) { _v?.Pause(true); TrimAsk($"This clip is used in {(u.Count == 1 ? "the edit" : $"{u.Count} edits:")} {string.Join(", ", u.Take(3).Select(n => $"\"{n}\""))}{(u.Count > 3 ? " and more" : "")}. Trimming moves the cuts there to other moments.", ("Trim anyway", () => TrimSave(way, true)), ("Cancel", TrimRow)); return; } _trimJob = TrimWrite(path, keep, way, copy);
    }
    async Task TrimWrite(string path, List<Cutter.Piece> keep, Cutter.Way way, bool copy)
    {
        var part = path + Cutter.Part; _trimBusy = true; _trimStop = new(); _v?.Pause(true); _tl.IsHitTestVisible = false; var ct = _trimStop.Token; TrimAsk("Saving…  0%", ("Cancel", () => _trimStop?.Cancel())); var line = _trimText; string? say = null; bool bad = false; Cutter.Done? d = null; var size = 0L;
        try
        {
            size = new FileInfo(path).Length; try { if (new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace < size * (keep.Sum(k => k.Out - k.In) / Math.Max(0.1, _tp?.Clips[0].SrcDuration ?? 1)) * 1.1 + 50_000_000) throw new InvalidOperationException("There isn't enough free space on this drive to save the trimmed clip."); } catch (ArgumentException) { }
            d = await Task.Run(() => Cutter.Write(path, keep, part, way, x => Dispatcher.BeginInvoke(() => line.Text = $"Saving…  {x * 100:0}%"), ct), ct); line.Text = "Putting it in place…"; if (copy) TrimNew(path, part, d); else await TrimSwap(path, part, size, d);
        }
        catch (CutProblem e)
        {
            string? near = "Move the cuts to where no loss is needed"; try { var n = await Task.Run(() => Cutter.Write(path, keep, part, Cutter.Way.Nearest, null, ct, true), ct); if (n.Kept.Count == keep.Count) { double most = n.Kept.Zip(keep, (x, y) => Math.Max(Math.Abs(x.In - y.In), Math.Abs(x.Out - y.Out))).Max(); near = most < 0.05 ? "Cut without any loss" : $"Move the cuts by up to {most:0.0} s, no loss"; } } catch (NotSupportedException) { near = null; } catch (Exception x) { Log.Write("trim nearest: " + x.Message); }
            _trimBusy = false; if (_trimFor == path) { TrimAsk(e.Message + " How should it be cut?", [.. near is null ? Array.Empty<(string, Action)>() : [(near, () => TrimSave(Cutter.Way.Nearest, true, copy))], ("Keep exact cuts, remake the picture", () => TrimSave(Cutter.Way.Remake, true, copy)), ("Cancel", TrimRow)]); return; } say = e.Message; bad = true; }
        catch (OperationCanceledException) { say = "Trim cancelled. The clip was not changed."; }
        catch (Exception e) { Log.Write("trim: " + e); say = e.Message + (File.Exists(path) ? " The clip was not changed." : ""); bad = true; }
        finally { _trimBusy = false; _tl.IsHitTestVisible = true; for (int i = 0; i < 20 && File.Exists(part); i++) try { File.Delete(part); } catch { await Task.Delay(100); } _trimStop = null; }
        if (say is not null) { Say(say, bad); if (_tp is not null) TrimRow(); }
    }
    string TrimBeside(string path, string part) { var to = Paths.Unique(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + " (trimmed)" + Path.GetExtension(path))); File.Move(part, to); return to; }
    /// <summary>The finished file becomes a clip of its own. It keeps the tag, the track names and when it was captured.</summary>
    void TrimNew(string path, string part, Cutter.Done d)
    {
        var to = TrimBeside(path, part); var (a, b) = (Library.I.Get(path), Library.I.Get(to)); b.Tag = a.Tag; b.Game = a.Game; b.Title = a.Title; b.Captured = a.Captured; b.Marks = [.. a.Marks]; b.Labels = a.Labels is { } l ? new(l) : null; Library.I.Touch();
        _trims.Remove(path); if (_trimFor == path) { TrimClose(); _trims.Remove(path); } Say($"Saved as a new clip, {Ui.Time(d.Length, true)} long. The original is unchanged.");
    }
    /// <summary>The finished file takes the clip's name and place. The original goes to the Recycle Bin, and is kept beside it whenever that can't be done.</summary>
    async Task TrimSwap(string path, string part, long size, Cutter.Done d)
    {
        string Short() => Ui.Time(d.Length, true); string Both() => Path.GetFileName(TrimBeside(path, part));
        void Done() { _trims.Remove(path); if (_trimFor == path) { TrimClose(); _trims.Remove(path); } } if (Bin.Problem(path, size) is { } no) { var n = Both(); Done(); Say($"{no} So both are kept: the trimmed one is \"{n}\".", true); return; }
        string? old = null; bool mine = _v?.Path == path; Eng?.Release(path); if (mine) _v!.Unload();
        for (int i = 0; old is null; i++) try { old = await Task.Run(() => Library.I.Replace(path, part)); } catch (IOException) when (i < 30 && File.Exists(path) && File.Exists(part)) { await Task.Delay(100); } catch (Exception e) { Log.Write("trim swap: " + e.Message); break; }
        if (old is null) { if (!File.Exists(part)) throw new IOException("The trimmed clip couldn't be put in place."); var n = Both(); Done(); if (mine && _path == path) { _v!.Load(path); ApplySound(); } Eng?.Rebuild(); Say($"Another program is using this clip, so both are kept: the trimmed one is \"{n}\".", true); return; }
        Done(); Line.Forget(path); _tl.Forget(path); if (_path == path && _v is not null) { _info = null; _rec = Library.I.Get(path); Bar.In = Bar.Out = null; Bar.Path = path; if (!Editing || mine) { _v.Load(path, 0, false); ApplySound(); } Probe(path); UpdateClip(); } Eng?.Rebuild();
        bool gone = Library.I.Recycle(old, new System.Windows.Interop.WindowInteropHelper(this).Handle); Library.I.Touch(); Say(gone ? $"Trimmed to {Short()}. The original is in the Recycle Bin as \"{Path.GetFileName(old)}\"." : $"Trimmed to {Short()}. The original couldn't go to the Recycle Bin, so it's still here as \"{Path.GetFileName(old)}\".", !gone);
    }
    bool TrimMayClose() { if (!_trimBusy) return true; if (!Ui.Confirm(this, "Still saving a trimmed clip", "Closing now stops it. Your clip stays as it was.", "Close anyway")) return false; _trimStop?.Cancel(); var f = _trimFor; for (int i = 0; f is not null && i < 20 && File.Exists(f + Cutter.Part); i++) try { File.Delete(f + Cutter.Part); } catch { Thread.Sleep(50); } return true; }
}
