using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>Several projects open at once, each with its name at the top.</summary>
public partial class MainWindow
{
    /// <summary>What an open project keeps while another one is on screen, undo steps included.</summary>
    sealed class Open1 { public Project P = new(); public string Disk = ""; public bool Hold; public double At; public History H = new(); }
    readonly List<Open1> _tabs = []; Open1 _tab = new(); string _tabSig = "";
    /// <summary>Nothing here worth keeping, so the next project can take its place.</summary>
    bool Spare => _p.File is null && (!_p.Edited || _p.Clips.Count + _p.Audio.Count == 0);
    void Park() { if (_tabs.Count == 0) _tabs.Add(_tab); _tab.P = _p; _tab.Disk = _onDisk; _tab.Hold = _hold; _tab.At = Eng?.Position ?? 0; _tab.H = _h; }
    /// <summary>Find a place for a project that is about to be loaded. False if it was open already and is on screen now.</summary>
    bool MakeRoom(Project p)
    {
        Settle(); Park(); if (_p.Id == p.Id || ReferenceEquals(_p, p)) return true; if (_tabs.Find(t => t != _tab && t.P.Id == p.Id) is { } have) { SwitchTo(have); return false; }
        if (!Spare) { SaveProject(); Eng?.Pause(); var t = new Open1(); _tabs.Insert(_tabs.IndexOf(_tab) + 1, t); _tab = t; _h = t.H; } return true;
    }
    void SwitchTo(Open1 t) { if (t == _tab) return; Settle(); if (_tool.Length > 0) SetTool(""); Eng?.Pause(); SaveProject(); Park(); Use(t); }
    void Use(Open1 t)
    {
        _tab = t; (_p, _onDisk, _hold, _h) = (t.P, t.Disk, t.Hold, t.H); HideAsk(); Line.Selected = null; Line.Range = null; if (Eng is not null) { Eng.LoopRange = null; Eng.Compare = false; } Apply(t.At); Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Line.Fit()); ShowName();
    }
    void CloseProject(Open1 t)
    {
        SwitchTo(t); if (!MayLeave()) return; SaveProject(); int i = _tabs.IndexOf(t); if (_tabs.Count <= 1) { _tab = new(); _tabs.Clear(); _tabs.Add(_tab); (_p, _h, _onDisk, _hold) = (_tab.P, _tab.H, "", false); LoadProject(_p); HideAsk(); return; }
        if (_tool.Length > 0) SetTool(""); _tabs.RemoveAt(i); Use(_tabs[Math.Min(i, _tabs.Count - 1)]);
    }
    /// <summary>Before the app closes: offer to save every project that needs it. False means stay open.</summary>
    bool MayLeaveAll() { if (_leaving) return true; Park(); foreach (var t in _tabs.ToList()) { if (!IsDirty(t.P, t.Disk)) continue; SwitchTo(t); if (!MayLeave()) return false; } return true; }
    void ParkedMoved(string from, string to) { foreach (var t in _tabs) { if (t == _tab) continue; bool un = t.P.File is not null && Content(t.P) != t.Disk; if (!t.P.Repath(from, to)) continue; t.H.Reset(t.P); if (!un && t.P.File is not null) t.Disk = Content(t.P); if (t.P.Edited && !t.Hold) t.P.Save(); } }

    void BuildTabs()
    {
        Heading.Visibility = Editing ? Visibility.Collapsed : Visibility.Visible; Projs.Visibility = Editing ? Visibility.Visible : Visibility.Collapsed; if (!Editing) { Status.MaxWidth = 620; return; } Park();
        bool slim = ActualWidth < 1400; if (NotSaved.Content is StackPanel { Children.Count: > 1 } nc) nc.Children[1].Visibility = slim ? Visibility.Collapsed : Visibility.Visible; double room = ActualWidth - (ActualWidth < 1150 ? 815 : 935) - (slim ? 46 : 115), each = Math.Clamp(room / _tabs.Count - 46, 26, 210);
        // More tabs than fit: the ones around the open project stay, the rest are behind the arrow.
        int fit = Math.Max(1, (int)((room - 26) / 72)), at = _tabs.IndexOf(_tab); var shown = _tabs.Count * 72 <= room ? _tabs : _tabs.Skip(Math.Clamp(at - fit / 2, 0, Math.Max(0, _tabs.Count - fit))).Take(fit).ToList(); var sig = string.Join("|", _tabs.Select(t => t.P.Name + (t == _tab ? "*" : "") + (IsDirty(t.P, t.Disk) ? "!" : "") + t.P.File)) + (int)each + "/" + shown.Count; if (sig == _tabSig) return; _tabSig = sig; ProjRow.Children.Clear(); FrameworkElement on = null!;
        foreach (var t in shown)
        {
            bool now = t == _tab, dirty = IsDirty(t.P, t.Disk); var s = new StackPanel { Orientation = Orientation.Horizontal }; var name = new TextBlock { Text = Caps.Up(t.P.Name), FontSize = 13, Foreground = now ? Ui.B("#C6CFDF") : Ui.R("Dim"), Opacity = now ? 1 : 0.8, MaxWidth = each, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            if (dirty && !now) s.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Ui.B("#F0BC4B"), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center }); s.Children.Add(name);
            var x = new Button { Style = (Style)FindResource("Icon"), Content = "\uE711", FontSize = 9, Padding = new Thickness(4), MinWidth = 0, MinHeight = 0, Margin = new Thickness(5, 1, -5, 0), Opacity = now ? 0.65 : 0, ToolTip = "Close this project", VerticalAlignment = VerticalAlignment.Center }; x.Click += (_, e) => { e.Handled = true; CloseProject(t); }; s.Children.Add(x);
            var b = new Button { Style = (Style)FindResource("Flat"), Content = s, Padding = new Thickness(11, 0, 9, 0), Margin = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch, Tag = t, ToolTip = (t.P.File ?? "Not saved to a file yet") + (dirty ? "\nHas changes that are not saved" : "") }; System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += (_, _) => SwitchTo(t); b.MouseEnter += (_, _) => x.Opacity = 1; b.MouseLeave += (_, _) => x.Opacity = now ? 0.65 : 0; b.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; CloseProject(t); } };
            b.MouseRightButtonUp += (_, e) => { e.Handled = true; SwitchTo(t); Ui.Popup([Ui.Item("\uE74E", "Save project", "Ctrl+S", SaveFile), Ui.Item("\uE792", "Save project as…", "Ctrl+Shift+S", SaveFileAs), Ui.Item("\uE838", "Show project in folder", null, () => Reveal(_p.File!), _p.File is { } f && File.Exists(f)), new Separator(), Ui.Item("\uE711", "Close project", null, () => CloseProject(t))]); };
            ProjRow.Children.Add(b); if (now) on = b;
        }
        if (shown.Count < _tabs.Count) { var more = new Button { Style = (Style)FindResource("Icon"), Content = "\uE70D", FontSize = 11, ToolTip = $"All {_tabs.Count} open projects", VerticalAlignment = VerticalAlignment.Center }; System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(more, true); more.Click += (_, _) => Ui.Popup(_tabs.Select(t => (object)Ui.Item("", Caps.Up(t.P.Name) + (IsDirty(t.P, t.Disk) ? "   not saved" : ""), null, () => SwitchTo(t), true, t == _tab))); ProjRow.Children.Add(more); }
        Projs.UpdateLayout(); Status.MaxWidth = Math.Clamp(room - ProjRow.ActualWidth, 0, 620); bool first = ProjLine.ActualWidth < 1; int ms = !first && S.Animations ? 170 : 0; double w = Math.Max(0, on.ActualWidth - 20);
        ProjAt.BeginAnimation(TranslateTransform.XProperty, Motion.To(on.TranslatePoint(new Point(), ProjRow).X + 10, ms)); ProjLine.BeginAnimation(WidthProperty, Motion.To(w, ms, first ? w : ProjLine.ActualWidth));
    }
}
