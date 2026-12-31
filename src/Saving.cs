using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Snapback;

/// <summary>The File menu, the "Not saved" flag, and the window that asks for a name and a place.</summary>
public partial class MainWindow
{
    /// <summary>There is work here that isn't in a project file yet.</summary>
    bool Dirty => IsDirty(_p, _onDisk); static bool IsDirty(Project p, string disk) => p.Edited && p.Clips.Count + p.Audio.Count > 0 && (p.File is null || !File.Exists(p.File) || Content(p) != disk);
    void ShowFlag() => NotSaved.Visibility = Editing && Dirty ? Visibility.Visible : Visibility.Collapsed;
    void NotSaved_Click(object s, RoutedEventArgs e) => SaveFile();
    void FileMenu_Click(object s, RoutedEventArgs e) { var c = new ContextMenu { PlacementTarget = BtnFile, Placement = PlacementMode.Bottom }; foreach (var i in FileItems()) c.Items.Add(i); c.Opened += (_, _) => Motion.In(c, 0, -5, 110); c.IsOpen = true; }
    /// <summary>Switch to the Edit tab without putting the clip from the View tab on the timeline.</summary>
    void ToEdit() { if (NoEdit) SetModes(""); if (Editing) return; if (_final) { TabEdit.IsChecked = true; return; } var clip = _path; _path = null; TabEdit.IsChecked = true; _path = clip; }
    List<object> FileItems()
    {
        bool have = _p.Clips.Count + _p.Audio.Count > 0; var l = new List<object>(); if (!NoEdit) l.AddRange([Ui.Item("\uE7C3", "New project", Editing ? "Ctrl+N" : null, NewProject), Ui.Item("\uE8E5", "Open project…", Editing ? "Ctrl+O" : null, OpenFileDialog), Ui.Sub("\uE81C", "Open recent project", RecentItems()), new Separator()]);
        l.Add(Ui.Item("\uE714", Editing ? "Add clips to the timeline…" : "Open a clip…", Editing ? null : "Ctrl+O", OpenDialog)); if (Editing) l.Add(Ui.Item("\uE8B5", "Import music, sounds and videos…", "Ctrl+I", ImportDialog)); l.Add(new Separator());
        if (!NoEdit) { l.Add(Ui.Item("\uE74E", "Save project", Editing ? "Ctrl+S" : null, SaveFile, have)); l.Add(Ui.Item("\uE792", "Save project as…", Editing ? "Ctrl+Shift+S" : null, SaveFileAs, have)); if (Editing) l.Add(Ui.Item("\uE711", "Close project", null, () => CloseProject(_tab))); l.Add(Ui.Item("\uE838", "Show project in folder", null, () => Reveal(_p.File!), _p.File is { } f && File.Exists(f))); l.Add(new Separator()); }
        l.Add(Ui.Item("\uEDE1", "Render…", "Ctrl+E", () => Export_Click(this, new()), Editing ? have : _path is not null)); l.Add(Ui.Item("\uE81C", "Render Queue", null, () => RenderQueue_Click(this, new()))); l.Add(new Separator());
        l.Add(Ui.Sub("\uE8A9", "Tabs", ModeItems())); l.Add(Ui.Item("\uE713", "Settings", null, () => Dialogs.Options(this))); l.Add(Ui.Item("\uE765", "Keyboard shortcuts", null, () => Dialogs.Keys(this))); l.Add(new Separator()); l.Add(Ui.Item("\uE8BB", "Exit", "Alt+F4", Close)); return l;
    }

    // ---- names
    static readonly (string id, string text)[] Styles = [("plain", "Name"), ("date", "Name + date"), ("game", "Name + game + date")];
    string? GameHere => _p.Clips.Find(c => !c.Gap)?.Path is { } f && File.Exists(f) ? Games.For(f, Library.I.Get(f), Library.GameDirs()) : null;
    /// <summary>The project's name without the date and game an earlier save put on it.</summary>
    string PlainName() { var n = Regex.Replace(_p.Name, @" - \d{4}-\d\d-\d\d( \d+)?$", ""); if (GameHere is { } g && n.EndsWith(" - " + g, StringComparison.OrdinalIgnoreCase)) n = n[..^(g.Length + 3)]; return n.Trim().Length == 0 ? "Untitled" : n.Trim(); }
    string Styled(string name, string style) { var day = DateTime.Now.ToString("yyyy-MM-dd"); return style switch { "date" => $"{name} - {day}", "game" => GameHere is { } g ? $"{name} - {g} - {day}" : $"{name} - {day}", _ => name }; }
    static bool GoodName(string n) => n.Trim().Length > 0 && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !n.Trim().EndsWith('.');

    /// <summary>For testing: called with the window once it is up.</summary>
    Action<Window>? _saveHook; bool _leaving;
    /// <summary>Ask for a name and save to the projects folder or somewhere else. Returns false if whatever was about to happen should not.</summary>
    bool SaveWindow(bool leaving)
    {
        Settle(); Eng?.Pause(); BuildTabs(); bool go = false, known = _p.File is { } pf && File.Exists(pf); var dir = known ? Path.GetDirectoryName(_p.File)! : S.ProjectFolder; var w = Ui.Dialog(this, leaving ? "Project not saved" : "Save project", 500); var s = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
        if (leaving)
        {
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) }; var ic = new TextBlock { Text = "\uE7BA", FontFamily = Ui.Icons, FontSize = 30, Foreground = Ui.B("#F0BC4B"), Margin = new Thickness(0, 2, 14, 0), VerticalAlignment = VerticalAlignment.Top }; top.Children.Add(ic);
            var t = new StackPanel(); t.Children.Add(new TextBlock { Text = known ? "Your latest changes are not saved" : "Your project is not saved", FontSize = 16, FontWeight = FontWeights.SemiBold }); var b = Ui.Text("You could lose your progress if you don't save it. Would you like to save it now?", true, 13); b.TextWrapping = TextWrapping.Wrap; b.Margin = new Thickness(0, 4, 0, 0); t.Children.Add(b); top.Children.Add(t); s.Children.Add(top);
        }
        var name = new TextBox { FontSize = 14, Padding = new Thickness(8, 6, 8, 6), Text = known ? Path.GetFileNameWithoutExtension(_p.File)! : Styled(PlainName(), S.NameStyle), IsReadOnly = known, Opacity = known ? 0.75 : 1 }; s.Children.Add(Ui.Text("Project name", true, 12)); name.Margin = new Thickness(0, 4, 0, 0); s.Children.Add(name);
        string typed = PlainName(); var place = Caps.Note(Ui.Text("", true, 12)); place.TextWrapping = TextWrapping.Wrap; place.Margin = new Thickness(1, 9, 0, 0); Button yes = null!;
        string Target() => known ? _p.File! : Path.Combine(dir, Free(dir, name.Text.Trim()) + Ext); void Show() { bool ok = known || GoodName(name.Text); yes.IsEnabled = ok; place.Text = ok ? "Saves to " + Target() : "A name can't be empty or contain \\ / : * ? \" < > |"; }
        if (!known)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-1, 8, 0, 0) }; var all = new List<ToggleButton>(); bool filling = false;
            foreach (var (id, text) in Styles) { var b = new ToggleButton { Style = (Style)FindResource("Flat"), Content = text, FontSize = 12, Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(1, 0, 3, 0), Tag = id, IsChecked = S.NameStyle == id, ToolTip = "Looks like: " + Styled(typed, id) }; b.Click += (_, _) => { S.NameStyle = id; S.Save(); foreach (var x in all) x.IsChecked = (string)x.Tag == id; filling = true; name.Text = Styled(typed, id); filling = false; name.Focus(); name.CaretIndex = name.Text.Length; }; all.Add(b); row.Children.Add(b); }
            s.Children.Add(row); name.TextChanged += (_, _) => { if (!filling) { typed = name.Text; foreach (var (id, _) in Styles) { var tail = Styled("", id); if (id != "plain" && typed.EndsWith(tail)) typed = typed[..^tail.Length]; } } Show(); };
        }
        s.Children.Add(place); var foot = new DockPanel { Margin = new Thickness(0, 20, 0, 0), LastChildFill = false }; if (leaving) { var no = Ui.Btn("Don't save", () => { go = true; w.Close(); }); no.Margin = new Thickness(0); foot.Children.Add(no); }
        var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right); right.Children.Add(Ui.Btn("Cancel", w.Close)); right.Children.Add(Ui.Btn("Save as…", () => { if (SaveElsewhere(name.Text.Trim())) { go = true; w.Close(); } }));
        yes = Ui.Btn("Save", () => { if (known ? WriteTo(_p.File!) : Kept(Target())) { go = true; w.Close(); } }, true); yes.IsDefault = true; right.Children.Add(yes); s.Children.Add(foot); Show(); w.Content = s; w.ContentRendered += (_, _) => { if (!known) { name.Focus(); name.SelectAll(); } _saveHook?.Invoke(w); }; w.ShowDialog(); return go;
    }
    bool Kept(string file) { SaveCopy(file); return _p.File?.Equals(file, StringComparison.OrdinalIgnoreCase) == true && File.Exists(file); }
    bool SaveElsewhere(string name)
    {
        var dir = _p.File is { } o ? Path.GetDirectoryName(o)! : S.ProjectFolder; try { Directory.CreateDirectory(dir); } catch { dir = ""; }
        var d = new Microsoft.Win32.SaveFileDialog { Title = "Save project", Filter = Kinds, DefaultExt = Ext, InitialDirectory = dir, FileName = Free(dir, name), OverwritePrompt = true }; return d.ShowDialog(this) == true && Kept(d.FileName);
    }
    /// <summary>Before leaving a project: if it isn't saved, offer to. False means stay.</summary>
    bool MayLeave() => _leaving || !Dirty || SaveWindow(true);
}
