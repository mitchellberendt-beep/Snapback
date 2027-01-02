using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Snapback;

/// <summary>What can be done with the part of the timeline that is highlighted.</summary>
public partial class MainWindow
{
    static List<Clip> _held = []; // copied pieces, shared by every open project
    bool Lit => Line.Range is not null;

    /// <summary>The clips under the highlight, untouched.</summary>
    List<Clip> Under() { if (Line.Range is not { } r) return []; var l = new List<Clip>(); for (int i = 0; i < _p.Clips.Count; i++) { double s = _p.StartOf(i), e = s + _p.Clips[i].Length; if (!_p.Clips[i].Gap && Math.Min(e, r.b) - Math.Max(s, r.a) > 0.6 / _p.Clips[i].Fps) l.Add(_p.Clips[i]); } return l; }
    /// <summary>Cut at both ends of the highlight and return what lies between.</summary>
    List<Clip> Lift() { if (Line.Range is not { } r) return []; int i = _p.SplitAt(r.a), j = _p.SplitAt(r.b); return j <= i ? [] : _p.Clips.GetRange(i, j - i).Where(c => !c.Gap).ToList(); }
    List<AudioClip> UnderMusic() => Line.Range is { } r ? _p.Audio.Where(a => Math.Min(a.End, r.b) - Math.Max(a.Start, r.a) > 0.02).ToList() : [];
    List<AudioClip> LiftMusic()
    {
        if (Line.Range is not { } r) return []; foreach (var t in new[] { r.a, r.b }) foreach (var a in _p.Audio.ToList()) if (t > a.Start + 0.01 && t < a.End - 0.01) _p.Cut(a, t);
        return UnderMusic();
    }
    void Light((double a, double b)? r) { Line.Light(r); }
    void RangeMoved() { if (Eng is not null) Eng.LoopRange = LoopOn ? Line.Range : null; if (Line.Lighting) { RenderHint(); return; } if (Lit && (_tool == "trans" || _tool == "fx") && _cw is null) SetTool(""); BuildProps(); }
    bool NeedClips() { if (Under().Count > 0) return true; Say(UnderMusic().Count > 0 ? "There's only sound under the highlight, and that needs a picture." : "There's nothing under the highlight."); return false; }
    /// <summary>Only added audio under the highlight, so the actions work on that instead of on the clips.</summary>
    bool SoundOnly => Lit && Under().Count == 0 && UnderMusic().Count > 0;

    void PlayLit() { if (Line.Range is not { } r || Eng is null) return; if (LoopOn) { Eng.LoopRange = r; Eng.Scrub(r.a, true); Eng.Play(); } else Eng.Sample(r.a, r.b); }
    void LoopLit(bool on) { if (on && !Lit) { _loopBtn.IsChecked = false; Say("Drag across the sound on the timeline to highlight a part first."); return; } _loopBtn.IsChecked = on; if (Eng is not null) Eng.LoopRange = on ? Line.Range : null; if (on) PlayLit(); else if (Eng?.Playing == true) Eng.Pause(); BuildProps(); }
    void OwnClip() { if (Line.Range is not { } r) return; if (SoundOnly) { var m = LiftMusic(); Light(null); Line.Selected = m.Count == 1 ? m[0] : null; Commit(r.a); Say(m.Count == 1 ? "That part is its own piece now." : "Cut at both ends."); return; } if (!NeedClips()) return; var l = Lift(); Light(null); Line.Selected = l.Count == 1 ? l[0] : null; Commit(r.a); Say(l.Count == 1 ? "That part is its own clip now." : "Cut at both ends."); }
    void BlankLit() { if (Line.Many) { DeleteMany(true); return; } if (Line.Range is not { } r) return; if (SoundOnly) { _p.CutAudio(r.a, r.b, false); Light(null); Line.Selected = null; Commit(r.a); return; } if (!NeedClips()) return; _p.Blank(r.a, r.b); Light(null); Line.Selected = null; Commit(r.a); }
    void MuteLit() { if (SoundOnly) { MuteMusicLit(); return; } if (!NeedClips()) return; bool on = Under().All(c => c.Volume <= 0.001); foreach (var c in Lift()) c.Volume = on ? 1 : 0; Commit(Line.Range!.Value.a); }
    void MuteMusicLit() { bool on = UnderMusic().All(a => a.Volume <= 0.001); foreach (var a in LiftMusic()) a.Volume = on ? 1 : 0; Commit(); }
    void ShowLit(bool start) { if (Line.Range is not { } r || !NeedClips()) return; var l = Lift(); if (l.Count == 0) return; var c = start ? l[0] : l[^1]; double v = Math.Min(0.5, c.Length / 3); if (start) c.ShowIn = c.ShowIn > 0 ? 0 : v; else c.ShowOut = c.ShowOut > 0 ? 0 : v; Commit(r.a); }
    void FadeLit(bool start)
    {
        if (Line.Range is not { } r) return; if (SoundOnly) { foreach (var a in LiftMusic()) { double w = Math.Min(0.5, a.Length / 3); if (start) a.FadeIn = a.FadeIn > 0 ? 0 : w; else a.FadeOut = a.FadeOut > 0 ? 0 : w; } Commit(r.a); return; } if (!NeedClips()) return;
        var l = Lift(); if (l.Count == 0) return; var c = start ? l[0] : l[^1]; double v = Math.Min(0.5, c.Length / 3); if (start) c.FadeIn = c.FadeIn > 0 ? 0 : v; else c.FadeOut = c.FadeOut > 0 ? 0 : v; Commit(r.a);
    }
    void SpeedLit(double s)
    {
        if (Line.Range is not { } r || !NeedClips()) return; double was = _p.VideoLength; foreach (var c in Lift()) if (c.Freeze == 0) c.Speed = s; _p.Tidy(); double by = _p.VideoLength - was, end = r.b + by; if (by < 0) _p.Ripple(end, by); else _p.Ripple(r.b, by); Light((r.a, end)); Commit(r.a);
    }
    void ZoomLit(double z) { if (Line.Range is not { } r || !NeedClips()) return; foreach (var c in Lift()) { c.Crop.Clear(); c.Zoom = z; } Commit(r.a); }
    void ToolLit(string id) { if (Line.Range is not { } r || !NeedClips()) return; var l = Lift(); if (l.Count != 1) { Commit(r.a); Say("The highlight covers more than one clip. Click the one you want to change."); return; } Light(null); Line.Selected = l[0]; Commit(r.a); if (id == "crop") OpenCrop(l[0]); else { _fxAll = false; SetTool("fx"); } }
    List<Clip> CopyOf() { if (Line.Range is not { } r) return Line.Selected is Clip { Gap: false } c ? [c.Copy()] : []; var l = _p.Slice(r.a, r.b).Clips; return l.All(c => c.Gap) ? [] : l; }
    /// <summary>Put pieces in at a time, moving what follows along, and highlight them.</summary>
    void Put(List<Clip> l, double t) { if (l.Count == 0) return; l = l.Select(c => c.Copy()).ToList(); l[0].Over = 0; _p.PadTo(t, l[0].Fps); double was = _p.VideoLength; int i = _p.SplitAt(t); t = i < _p.Clips.Count ? _p.StartOf(i) : _p.VideoLength; if (i < _p.Clips.Count) _p.Clips[i].Over = 0; _p.Clips.InsertRange(i, l); double len = _p.StartOf(i + l.Count - 1) + l[^1].Length - t; _p.Ripple(t, _p.VideoLength - was); Line.Selected = null; Light((t, t + len)); Commit(t); }
    /// <summary>The same for pieces of added audio. Their times count from where they go in.</summary>
    void PutSound(List<AudioClip> l, double t, bool push)
    {
        double len = l.Max(a => a.End); if (push && _p.VideoLength <= t + 0.01) { foreach (var x in _p.Audio.ToList()) if (t > x.Start + 0.01 && t < x.End - 0.01) _p.Cut(x, t); foreach (var x in _p.Audio) if (x.Start >= t - 0.02) x.Start += len; } var n = l.Select(a => { var c = a.Copy(); c.Start += t; return c; }).ToList(); _p.Audio.AddRange(n); Line.Selected = n.Count == 1 ? n[0] : null; Light(null); Commit(t);
    }
    /// <summary>Copies of the added audio under the highlight, or the selected piece, with times from its start.</summary>
    List<AudioClip> SoundOf()
    {
        if (Line.Range is not { } r) return Line.Selected is AudioClip s ? [Moved(s, s.Start)] : []; return SoundOnly ? [.. _p.Slice(r.a, r.b).Audio] : []; static AudioClip Moved(AudioClip a, double by) { var c = a.Copy(); c.Start -= by; return c; }
    }
    void AgainLit(double speed) { if (Line.Range is not { } r) return; if (SoundOnly && speed == 1) { PutSound(SoundOf(), r.b, true); Say("Added a copy straight after it."); return; } if (!NeedClips()) return; var l = CopyOf(); foreach (var c in l) if (c.Freeze == 0) c.Speed *= speed; else if (c.Gap) c.Freeze /= speed; Put(l, r.b); Say(speed < 1 ? "Added a slow motion replay straight after it." : "Added a copy straight after it."); }
    bool CopyLit() { if (Line.Many) { (_held, _heldSound) = CopyMany(); _heldMany = true; Say($"Copied {Pieces(Line.PickedClips.Count, Line.PickedSounds.Count)}. Ctrl+V puts {(Line.Count == 1 ? "it" : "them")} in at the red line."); return true; } _heldMany = false; var l = CopyOf(); if (l.Count == 0 && SoundOf() is { Count: > 0 } sound) { _held = []; _heldSound = sound; Say("Copied. Ctrl+V puts it in at the red line."); return true; } if (l.Count == 0) { Say("Highlight a part or click a clip first, then copy it."); return false; } _held = l; _heldSound = []; Say("Copied. Ctrl+V puts it in at the red line."); return true; }
    static List<AudioClip> _heldSound = [];
    void PasteLit() { if (_heldMany) { PasteMany(); return; } if (_heldSound.Count > 0) { if (_heldSound.Any(a => !System.IO.File.Exists(a.Path))) { Say("The copied sound was moved or deleted.", true); return; } PutSound(_heldSound, Eng?.Position ?? 0, false); return; } if (_held.Count == 0) { Say("Nothing copied yet."); return; } if (_held.Any(c => !c.Gap && !System.IO.File.Exists(c.Path))) { Say("The copied clip was moved or deleted.", true); return; } while (_p.TrackOn.Count < 8) _p.TrackOn.Add(false); while (_p.TrackVol.Count < 8) _p.TrackVol.Add(1); for (int i = 0; i < _held.Count; i++) _p.Match(_held[i], SoundName, _held.Take(i)); Put(_held, Math.Min(Eng?.Position ?? 0, _p.Length)); }
    void ViewLit() { if (Line.Range is not { } r || Line.ActualWidth < 100) return; Line.Pps = Math.Clamp((Line.ActualWidth - 120) / Math.Max(0.02, r.b - r.a), 0.02, 2400); Line.Scroll = Math.Max(0, r.a * Line.Pps - 60); Line.Refresh(); }
    /// <summary>Start rendering the highlight at once, with the saved settings for that format.</summary>
    void QuickLit(string id) { if (Line.Range is not { } r) return; if (id == "gif" ? !NeedClips() : !SoundOnly && id is not ("mp3" or "wav") && !NeedClips()) return; Eng?.Pause(); if (id == "discord") { DiscordCopy(_p, r); return; } StartExport(_p, RenderSet.For(id).Options(id, _p.Name, r)); }
    void LightAll() { if (_p.Length > 0) { Line.Selected = null; Light((_p.ContentStart, _p.Length)); } }

    static readonly (string id, string icon, string name)[] QuickKinds = [("youtube", "\uE768", "YouTube"), ("tiktok", "\uE8EA", "TikTok"), ("discord", "\uE8F2", "Discord"), ("mp3", "\uE8D6", "MP3"), ("wav", "\uE8D6", "WAV"), ("gif", "\uE8B9", "GIF")]; static bool QuickOk(string id, bool any, bool some) => id == "gif" ? any : some || id is "mp3" or "wav";

    ButtonBase Act(Panel to, string icon, string text, string tip, Action a, bool on = true, bool? check = null)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal }; if (icon.Length > 0) s.Children.Add(new TextBlock { Text = icon, FontFamily = Ui.Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) }); s.Children.Add(new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        ButtonBase b = check is { } c ? new ToggleButton { IsChecked = c } : new Button(); b.Style = (Style)FindResource("Flat"); b.Background = Ui.R("Card"); b.BorderBrush = Ui.R("CardLine"); b.BorderThickness = new Thickness(1); b.Content = s; b.ToolTip = tip; b.IsEnabled = on; b.Margin = new Thickness(2); b.Padding = new Thickness(7, 6, 7, 6); b.HorizontalContentAlignment = icon.Length > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center; b.Focusable = false; b.Click += (_, _) => a(); to.Children.Add(b); return b;
    }

    /// <summary>The right-hand panel while something is highlighted.</summary>
    void LitPanel(Action<string> head)
    {
        var r = Line.Range!.Value; var under = Under(); var music = UnderMusic(); bool any = under.Count > 0, some = any || music.Count > 0; static string Pc(double v) => v <= 0.001 ? "Muted" : $"{v * 100:0}%";
        var top = new DockPanel(); var x = new Button { Style = (Style)FindResource("Icon"), Content = "\uE711", FontSize = 12.5, ToolTip = "Clear the highlight  (Esc)", Padding = new Thickness(6) }; x.Click += (_, _) => Light(null); DockPanel.SetDock(x, Dock.Right); top.Children.Add(x);
        var t = Ui.Text($"Highlighted part  ·  {Ui.Time(r.b - r.a, true)}", false, 15); t.FontWeight = FontWeights.SemiBold; t.VerticalAlignment = VerticalAlignment.Center; t.Foreground = Ui.B("#F2C14E"); top.Children.Add(t); Props.Children.Add(top);
        ButtonBase B(Panel to, string icon, string text, string tip, Action a, bool on = true, bool? check = null) => Act(to, icon, text, tip, a, on, check);
        UniformGrid G(int n = 2) { var g = new UniformGrid { Columns = n, Margin = new Thickness(-2, 2, -2, 0) }; Props.Children.Add(g); return g; }
        var play = G(); B(play, "\uE768", "Play it", "Play only this part", PlayLit); B(play, "\uE8EE", "Loop it", "Play this part over and over", () => LoopLit(!LoopOn), true, LoopOn);
        head("Cut"); var cut = G(); B(cut, "\uE8C6", "Own clip", "Cut on both sides so it is its own clip  (S)", OwnClip, some); B(cut, "\uE74D", "Remove", "Take it out and close the gap  (Delete)", CutRange, some); B(cut, "\uE7A8", "Keep only", "Remove everything else", KeepRange, some); B(cut, "\uE75C", "Leave blank", "Take it out and leave blank space  (Shift+Delete)", BlankLit, some);
        B(cut, "\uE8C8", "Duplicate", "Put a copy straight after it", () => AgainLit(1), some); B(cut, "\uE7AD", "Slow replay", any ? "Play it again straight after, at half speed" : "Needs a clip with a picture", () => AgainLit(0.5), any);
        if (any)
        {
            head("Sound"); List<Clip>? mine = null; Slide("Volume", 0, 2, under[0].Volume, Pc, v => { if (mine is null) { mine = Lift(); Eng?.Rebuild(); } foreach (var c in mine) c.Volume = v; }, 1, 1);
            var snd = G(3); B(snd, "", "Mute", "Silence this part", MuteLit, true, under.All(c => c.Volume <= 0.001)); B(snd, "", "Fade in", "Bring the sound up at the start", () => FadeLit(true)); B(snd, "", "Fade out", "Take the sound down at the end", () => FadeLit(false));
        }
        if (music.Count > 0) { if (!any) head("Sound"); List<AudioClip>? mine = null; Slide("Added audio", 0, 2, music[0].Volume, Pc, v => { if (mine is null) { mine = LiftMusic(); Line.Refresh(); Eng?.Rebuild(); } foreach (var a in mine) a.Volume = v; }, 1, 1); var m = G(1); B(m, "", "Mute added audio", "Silence the music or effects under this part", MuteMusicLit, true, music.All(a => a.Volume <= 0.001)); if (!any) { var f = G(); B(f, "", "Fade in", "Bring the sound up at the start", () => FadeLit(true)); B(f, "", "Fade out", "Take the sound down at the end", () => FadeLit(false)); } }
        if (any)
        {
            head("Speed"); var sp = G(6); foreach (var s in new[] { 0.25, 0.5, 1, 1.5, 2, 4 }) { var b = B(sp, "", $"{s:0.##}×", "Speed of this part", () => SpeedLit(s), true, under.All(c => c.Speed == s)); b.Padding = new Thickness(1, 5, 1, 5); }
            head("Picture"); List<Clip>? dim = null; Slide("Opacity", 0, 1, under[0].Opacity, Pc, v => { if (dim is null) { dim = Lift(); Eng?.Rebuild(); } foreach (var c in dim) c.Opacity = v; }, 1, 1); var sh = G(); B(sh, "", "Fade from black", "Bring the picture up at the start", () => ShowLit(true)); B(sh, "", "Fade to black", "Take the picture down at the end", () => ShowLit(false)); var z = G(4); foreach (var k in new[] { 1, 1.25, 1.5, 2 }) { var b = B(z, "", k == 1 ? "Full" : $"{k:0.##}×", k == 1 ? "No zoom" : "Punch in", () => ZoomLit(k), true, under.All(c => c.Crop.Count == 0 && Math.Abs(c.Zoom - k) < 0.01)); b.Padding = new Thickness(1, 5, 1, 5); }
            var pic = G(); B(pic, "\uE7A8", "Crop…", "Crop just this part", () => ToolLit("crop")); B(pic, "\uE790", "Effects…", "Effects on just this part", () => ToolLit("fx"));
        }
        head("Quick render"); var q = new WrapPanel { Margin = new Thickness(-2, 2, -2, 0) }; Props.Children.Add(q); foreach (var (id, icon, name) in QuickKinds) B(q, icon, name, id == "discord" ? "Make a small version of this part and copy it" : id == "gif" && !any ? "Needs a clip with a picture" : "Render this part now with your saved settings", () => QuickLit(id), QuickOk(id, any, some));
        var n = Caps.Note(Ui.Text("Starts right away with your saved settings. The buttons below open the render window first. Drag the yellow ends to adjust the highlight.", true, 12)); n.TextWrapping = TextWrapping.Wrap; n.Margin = new Thickness(0, 8, 0, 0); Props.Children.Add(n);
    }

    /// <summary>The same actions on a right-click inside the highlight.</summary>
    List<object> LitMenu()
    {
        bool any = Under().Count > 0, some = any || UnderMusic().Count > 0; var l = new List<object> { Ui.Item("\uE768", "Play it", null, PlayLit), Ui.Item("\uE8EE", "Loop it", null, () => LoopLit(!LoopOn), true, LoopOn), new Separator(),
            Ui.Item("\uE8C6", "Make it its own clip", "S", OwnClip, some), Ui.Item("\uE74D", "Remove and close the gap", "Del", CutRange, some), Ui.Item("\uE75C", "Remove and leave blank space", "Shift+Del", BlankLit, some), Ui.Item("\uE7A8", "Keep only", null, KeepRange, some), new Separator(),
            Ui.Item("\uE8C8", "Copy", "Ctrl+C", () => CopyLit(), some), Ui.Item("\uE8C6", "Cut", "Ctrl+X", () => { if (CopyLit()) CutRange(); }, some), Ui.Item("\uE8C8", "Duplicate", null, () => AgainLit(1), some), Ui.Item("\uE7AD", "Slow motion replay", null, () => AgainLit(0.5), any), new Separator(),
            Ui.Item("\uE74F", (any ? Under().All(c => c.Volume <= 0.001) : some && UnderMusic().All(a => a.Volume <= 0.001)) ? "Unmute" : "Mute", null, MuteLit, some), Ui.Item("\uE995", "Fade sound in", null, () => FadeLit(true), some), Ui.Item("\uE992", "Fade sound out", null, () => FadeLit(false), some), Ui.Item("\uE995", "Fade picture in from black", null, () => ShowLit(true), any), Ui.Item("\uE992", "Fade picture out to black", null, () => ShowLit(false), any), Ui.Sub("\uEC4A", "Speed", new[] { 0.25, 0.5, 0.75, 1, 1.5, 2, 4 }.Select(s => (object)Ui.Item("", $"{s:0.##}×", null, () => SpeedLit(s), any))), Ui.Sub("\uE8A3", "Punch-in zoom", new[] { 1, 1.25, 1.5, 2, 3 }.Select(z => (object)Ui.Item("", z == 1 ? "Off" : $"{z:0.##}×", null, () => ZoomLit(z), any))), Ui.Item("\uE7A8", "Crop…", null, () => ToolLit("crop"), any), Ui.Item("\uE790", "Effects…", null, () => ToolLit("fx"), any), new Separator(),
            Ui.Sub("\uEDE1", "Quick render", QuickKinds.Select(k => (object)Ui.Item(k.icon, k.name, null, () => QuickLit(k.id), QuickOk(k.id, any, some)))), Ui.Item("\uEDE1", "Render with options…", "Ctrl+E", ExportEdit), new Separator(), Ui.Item("\uE8A3", "Zoom the timeline to it", null, ViewLit), Ui.Item("\uE711", "Clear the highlight", "Esc", () => Light(null)) };
        return l;
    }
}
