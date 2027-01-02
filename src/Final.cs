using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Snapback;

/// <summary>Final preview: finished renders are watched on a tab of their own, so they are never mistaken for the clips they were made from.</summary>
public partial class MainWindow
{
    /// <summary>What a tab was showing, so it is still there on coming back.</summary>
    sealed record Spot(string Path, double At, double? In, double? Out, List<bool> On);
    Spot? _spotView, _spotFinal; bool _final, _quiet;

    static bool IsRender(string p) => Library.IsRender(p);

    void Stash() { var s = _path is { } p && _v is { } v ? new Spot(p, v.Time, Bar.In, Bar.Out, [.. _on]) : null; if (_final) _spotFinal = s; else _spotView = s; }
    /// <summary>A file is about to open: pick the tab it belongs on.</summary>
    void Turn(bool final) { if (final == _final) return; Stash(); _final = final; ShowTabs(); }
    /// <summary>The user picked the other tab: put back what it was showing, paused.</summary>
    void Swap(bool final) { if (final == _final) return; Stash(); _final = final; Put(final ? _spotFinal : _spotView); ShowTabs(); }
    void Put(Spot? s)
    {
        if (s is not null && File.Exists(s.Path)) { Show(s.Path, s); return; }
        if (_final) { Say("That render was moved or deleted.", true); CloseFinal(); return; }
        _path = null; _rec = null; _info = null; Bar.In = Bar.Out = null; _v?.Unload(); ShowWelcome(true); BuildTracks(); UpdateClip(); _files.ShowRenders(false); if (Library.Under(_files.Folder, S.RenderRoot) && !Library.Under(_files.Folder)) _files.Go(S.LibraryRoot);
    }
    void CloseFinal() { if (_final) { _final = false; Put(_spotView); } _spotFinal = null; ShowTabs(); if (NoView && !Editing && !_queueOn) ToEdit(); }
    void CloseFinal_Click(object s, RoutedEventArgs e) { e.Handled = true; CloseFinal(); }
    void ShowTabs()
    {
        _quiet = true; TabFinal.Visibility = _final || _spotFinal is not null ? Visibility.Visible : Visibility.Collapsed; if (!Editing && !_queueOn) (_final ? TabFinal : TabView).IsChecked = true; _quiet = false;
        BtnFav.Visibility = TrackRow.Visibility = _final ? Visibility.Collapsed : Visibility.Visible; ((FrameworkElement)TabFinal.Parent).UpdateLayout(); MoveTab(true);
    }
    void PickTab()
    {
        if (Reroute()) return; StopRecording(); if (TabQueue.IsChecked == true) { ShowQueue(true); return; } if (TabHelp.IsChecked == true) { ShowQueue(true, true); return; } if (TabCap.IsChecked == true) { ShowQueue(true, false, true); return; } ShowQueue(false);
        if (TabEdit.IsChecked != true) { SwitchTab(false); Swap(TabFinal.IsChecked == true); return; }
        if (!_final) { SwitchTab(true); return; }
        // A finished render is not something to put on the timeline, so the edit is left as it is.
        Swap(false); var clip = _path; _path = null; SwitchTab(true); _path = clip; _quiet = true; TabEdit.IsChecked = true; _quiet = false;
    }
    void Respot(string from, string to) { Spot? F(Spot? s) => s is not null && s.Path.Equals(from, StringComparison.OrdinalIgnoreCase) ? s with { Path = to } : s; _spotView = F(_spotView); _spotFinal = F(_spotFinal); }

    /// <summary>What there is to do with a finished render, in place of the tags.</summary>
    void BuildFinal(string p)
    {
        TagRow.Children.Clear(); Grid.SetRow(TagDock, 0); TagDock.HorizontalAlignment = HorizontalAlignment.Left; TagDock.Margin = new Thickness(0);
        TagRow.Children.Add(Caps.Note(new TextBlock { Text = "Finished render", FontSize = 12.5, Foreground = Ui.R("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 9, 0) }));
        void Add(string t, Action a, bool main = false) { var b = Ui.Btn(t, a, main); b.Margin = new Thickness(0, 0, 6, 0); TagRow.Children.Add(b); }
        if (Paths.IsVideo(p)) { bool tall = _info is { } m && m.Height > m.Width; Add(tall ? "Post to TikTok" : "Post to YouTube", () => RenderQueue.PostFile(this, p, tall), true); Add("Copy for Discord", () => DiscordFile(p)); }
        Add("Copy file", () => { CopyFile(p); Say("Copied. Paste it where you want it."); }); Add("Show file", () => Reveal(p));
    }
}
