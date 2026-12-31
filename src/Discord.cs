using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Snapback;

/// <summary>A small turning circle for anything that takes a moment.</summary>
public sealed class Spinner : Grid
{
    public Spinner() : this(18) { }
    public Spinner(double size)
    {
        Width = Height = size; IsHitTestVisible = false; double r = size / 2 - 1.5, c = size / 2; Children.Add(new Ellipse { Stroke = Ui.B("#28FFFFFF"), StrokeThickness = 2.2 });
        var turn = new RotateTransform(0, c, c); Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse($"M{Mpv.N(c)},{Mpv.N(c - r)} A{Mpv.N(r)},{Mpv.N(r)} 0 0 1 {Mpv.N(c + r)},{Mpv.N(c)}"), Stroke = Ui.B("#5CC4F0"), StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransform = turn });
        IsVisibleChanged += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty, IsVisible ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(800)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }
}

/// <summary>One click from a clip to something that can be pasted into Discord.</summary>
public partial class MainWindow
{
    async void DiscordView() { if (_path is null) return; bool plain = Bar.In is null && Bar.Out is null && _on.Count > 0 && _on[0] && _on.Skip(1).All(v => !v) && Math.Abs(_vol[0] - 1) < 0.01; if (plain && Fits(_path)) { CopyNow(_path); return; } if (await ViewProject() is { } x) DiscordCopy(x.p, x.r); }
    void DiscordEdit() { StopRecording(); if (_p.Clips.Count == 0) { Say("Add a clip to the timeline first."); return; } Eng?.Pause(); DiscordCopy(_p, Line.Range); }
    /// <summary>For a finished render: copy it as it is when it is small enough.</summary>
    public async void DiscordFile(string path)
    {
        if (Fits(path)) { CopyNow(path); return; }
        try { var m = await MediaInfo.Probe(path); var p = new Project { Name = System.IO.Path.GetFileNameWithoutExtension(path) }; p.Clips.Add(new Clip { Path = path, Out = m.Duration, SrcDuration = m.Duration, Fps = m.Fps > 0 ? m.Fps : 60, Tracks = m.AudioTracks, W = m.Width, H = m.Height }); p.Vertical = false; DiscordCopy(p, null); } catch (Exception e) { Say("Couldn't read that file: " + e.Message, true); }
    }
    static bool Fits(string f) { try { return System.IO.Path.GetExtension(f).Equals(".mp4", StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length <= S.DiscordMB * 1000 * 1000; } catch { return false; } }
    void CopyNow(string f) { CopyFile(f); Say("Copied. Click your Discord chat and press Ctrl+V."); }

    void DiscordCopy(Project p, (double a, double b)? range)
    {
        double len = range is { } r ? r.b - r.a : p.Length; var w = Ui.Dialog(this, "Copy for Discord", 470); if (!ShowActivated) w.ShowActivated = false; var s = new StackPanel { Margin = new Thickness(20) }; var head = Ui.Text("Make a small copy for Discord?", false, 17); head.FontWeight = FontWeights.SemiBold; s.Children.Add(head);
        var plan = Exporter.DiscordPlan(len, S.DiscordMB, p.Clips.Max(c => c.Fps), p.Clips.Max(c => Math.Min(c.W, c.H))); var about = Ui.Text($"{Ui.Time(len)} squeezed under {S.DiscordMB:0.#} MB, at about {plan.h}p and {plan.fps:0} fps." + (plan.vk < 900 ? " It will look a bit rough. A shorter section looks better." : ""), true, 13); about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(0, 6, 0, 0); s.Children.Add(about);
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0), Height = 24 }; var spin = new Spinner(20) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }; var est = Ui.Text("Working out how long it takes…", false, 14); est.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(spin); line.Children.Add(est); s.Children.Add(line);
        var b = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) }; var stop = new CancellationTokenSource(); double raw = 0; var go = Ui.Btn("Make it and copy", () => { w.Close(); StartExport(p, new ExportOptions { Kind = Kind.Discord, Name = p.Name, Range = range, DiscordMB = S.DiscordMB, CopyAfter = true, Estimate = raw }); }, true); go.IsDefault = true; b.Children.Add(Ui.Btn("Cancel", w.Close)); b.Children.Add(go); s.Children.Add(b); w.Content = s; w.Closed += (_, _) => stop.Cancel(); Measure(); w.ShowDialog();
        async void Measure()
        {
            try { raw = await Exporter.GuessDiscord(p, range, len, plan, stop.Token); if (stop.IsCancellationRequested) return; est.Text = $"This render will take about {Span(raw * S.DiscordPace)}. Are you sure?"; }
            catch (OperationCanceledException) { return; } catch (Exception e) { Log.Write("estimate: " + e.Message); est.Text = "It usually takes less than a minute. Are you sure?"; }
            spin.Visibility = Visibility.Collapsed;
        }
    }
    static string Span(double s) => s < 1.5 ? "a second" : s < 10 ? $"{Math.Ceiling(s):0} seconds" : s < 55 ? $"{Math.Ceiling(s / 5) * 5:0} seconds" : s < 90 ? "a minute" : $"{Math.Ceiling(s / 60):0} minutes";
    /// <summary>Learn from how long it really took, so the next estimate is closer.</summary>
    static void Learn(ExportJob j) { if (j.O.Estimate > 0.2 && j.Took.TotalSeconds > 0.2) { S.DiscordPace = Math.Clamp(S.DiscordPace * 0.5 + j.Took.TotalSeconds / j.O.Estimate * 0.5, 0.3, 6); S.Save(); } }
    void Discord_Click(object _, RoutedEventArgs e) => DiscordView();

    // ---- markers
    double FrameTime(double t) { double f = _p.Clips.Count > 0 ? _p.Clips[Math.Max(0, _p.IndexAt(t))].Fps : 60; if (f <= 0) f = 60; return Math.Round(t * f) / f; }
    /// <summary>Leave a marker on the frame under the red line, or take away the one that is there.</summary>
    void AddMarker()
    {
        if (Eng is null || _p.Clips.Count == 0) { Say("Add a clip to the timeline first."); return; } double t = FrameTime(Eng.Position); if (_p.Markers.Find(m => Math.Abs(m.T - t) < 0.004) is { } old) { DropMarker(old); return; }
        _p.Markers.Add(new Marker { T = t }); _p.Markers.Sort((a, b) => a.T.CompareTo(b.T)); Commit(Eng.Position); Say($"Marker at {Ui.Time(t, true)}. Shift + {_p.Markers.FindIndex(m => m.T == t) + 1} comes back to it.");
    }
    void DropMarker(Marker m) { _p.Markers.Remove(m); if (Line.Selected == m) Line.Selected = null; Commit(Eng?.Position); Say("Marker removed"); }
    void JumpMarker(int dir)
    {
        if (Eng is null) return; if (_p.Markers.Count == 0) { Say("No markers yet. Press M to leave one."); return; } double at = Eng.Position; var to = dir > 0 ? _p.Markers.FirstOrDefault(m => m.T > at + 0.005) ?? _p.Markers[0] : _p.Markers.LastOrDefault(m => m.T < at - 0.005) ?? _p.Markers[^1]; Eng.Pause(); Eng.Seek(to.T); Line.SetPosition(to.T, true); if (to.Name.Length > 0) Say(to.Name);
    }
    /// <summary>A number key: that marker, counted from the left.</summary>
    void GoMarker(int i)
    {
        if (Eng is null) return; if (i >= _p.Markers.Count) { Say(_p.Markers.Count == 0 ? "No markers yet. Press M to leave one." : $"There is no marker {i + 1}."); return; } Eng.Pause(); Eng.Seek(_p.Markers[i].T); Line.SetPosition(_p.Markers[i].T, true); if (_p.Markers[i].Name.Length > 0) Say(_p.Markers[i].Name);
    }
    List<object> MarkerMenu(Marker m) => [Ui.Item("\uE768", "Go to this marker", null, () => Eng?.Seek(m.T)), Ui.Item("\uE8AC", "Name…", null, () => { if (Ui.Ask(this, "Marker name", "Shown beside the marker", m.Name) is { } n) { m.Name = n.Trim(); Commit(Eng?.Position); } }), Ui.Item("\uE74D", "Remove marker", "Del", () => DropMarker(m)), Ui.Item("\uE74D", "Remove all markers", null, () => { _p.Markers.Clear(); Line.Selected = null; Commit(Eng?.Position); })];
}
