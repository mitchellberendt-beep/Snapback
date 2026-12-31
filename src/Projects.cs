using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Snapback;

/// <summary>Edits saved as files of their own. The automatic copy under Open recent project stays as a safety net.</summary>
public partial class MainWindow
{
    public const string Ext = ".snapback"; const string Kinds = "Snapback project|*" + Ext;
    /// <summary>What the project's file holds, to tell when there is something new to save.</summary>
    string _onDisk = "";
    static string Content(Project p) { var c = p.Copy(); c.File = null; c.Edited = true; c.Id = p.Id; return Json.Str(c); }
    bool Unsaved => _p.File is not null && Content(_p) != _onDisk;
    void ShowName() { ShowFlag(); BuildTabs(); }

    bool WriteTo(string file)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); var s = Content(_p); File.WriteAllText(file + ".tmp", s); File.Move(file + ".tmp", file, true); _p.File = file; _p.Edited = true; _onDisk = s; _hold = false; _p.Save(); _h.Same(_p); ShowName(); Setup.Projects(); return true; }
        catch (Exception e) { Log.Write("save project: " + e.Message); Say("Couldn't save there: " + e.Message, true); return false; }
    }
    void SaveFile() { Settle(); if (_p.File is { } f && File.Exists(f)) { if (WriteTo(f)) Say("Saved " + Path.GetFileName(f)); } else if (_p.Clips.Count + _p.Audio.Count == 0) Say("Add a clip to the timeline first."); else SaveWindow(false); }
    void SaveFileAs()
    {
        StopRecording(); if (_p.Clips.Count == 0 && _p.Audio.Count == 0) { Say("Add a clip to the timeline first."); return; } Settle(); Eng?.Pause(); SaveElsewhere(_p.File is null ? Styled(PlainName(), S.NameStyle) : _p.Name);
    }
    /// <summary>Saving under a new name starts a separate version. The earlier file stays as it was last saved.</summary>
    void SaveCopy(string file)
    {
        var was = (_p.Id, _p.Name, _p.File); if (_p.File is { } o && !o.Equals(file, StringComparison.OrdinalIgnoreCase)) _p.Id = Project.NewId(); _p.Name = Path.GetFileNameWithoutExtension(file);
        if (WriteTo(file)) Say("Saved " + Path.GetFileName(file)); else (_p.Id, _p.Name, _p.File) = was;
    }
    static string Free(string dir, string name) { name = string.Concat(name.Split(Path.GetInvalidFileNameChars())); if (name.Length == 0) name = "Project"; var n = name; for (int i = 2; dir.Length > 0 && File.Exists(Path.Combine(dir, n + Ext)); i++) n = $"{name} {i}"; return n; }

    void OpenFileDialog() { var d = new Microsoft.Win32.OpenFileDialog { Title = "Open project", Filter = Kinds, InitialDirectory = Directory.Exists(S.ProjectFolder) ? S.ProjectFolder : "" }; if (d.ShowDialog(this) == true) OpenProject(d.FileName); }
    public void OpenProject(string file)
    {
        if (_tabs.Find(t => t != _tab && file.Equals(t.P.File, StringComparison.OrdinalIgnoreCase)) is { } open) { ToEdit(); SwitchTo(open); return; } Project? p = null; string text = ""; try { text = File.ReadAllText(file); p = Json.Parse<Project>(text); } catch (Exception e) { Log.Write("open project: " + e.Message); } if (p is null) { Say("That project can't be opened.", true); return; }
        if (!Editing) ToEdit(); Settle(); SaveProject(); p.File = file; p.Name = Path.GetFileNameWithoutExtension(file); var kept = Project.Kept(p.Id);
        // A copy of the file made in Explorer shares its number with the first one, so give it its own.
        if (kept?.File is { } other && !other.Equals(file, StringComparison.OrdinalIgnoreCase)) { if (File.Exists(other)) p.Id = Project.NewId(); kept = null; }
        LoadProject(p); _p.Edited = true; HideAsk(); if (kept?.File is not null && Content(kept) != Content(_p)) { _hold = true; Ask("This project has changes that were never saved to its file.", ("Bring them back", () => { var disk = _onDisk; LoadProject(kept); _onDisk = disk; ShowName(); }), ("Keep the saved version", () => { _hold = false; SaveProject(); })); } else SaveProject();
    }
    List<object> RecentItems()
    {
        SaveProject(); var l = Project.Recent(15); if (l.Count == 0) return [Ui.Item("\uE81C", "Projects you work on show up here", null, null)];
        return l.Select(r => (object)Ui.Item(r.p.Id == _p.Id ? "\uE73E" : r.p.File is null ? "\uE70F" : "\uE74E", $"{r.p.Name}   ({Ui.Time(r.p.Length)})" + (r.p.File is null ? "" : "   file"), r.when.ToString("MMM d, h:mm tt"), () => { ToEdit(); if (r.p.Id == _p.Id) return; if (r.p.File is { } f && File.Exists(f)) OpenProject(f); else { Settle(); LoadProject(r.p); HideAsk(); } })).ToList();
    }
    List<object> ProjectItems() => [Ui.Item("\uE7C3", "New project", "Ctrl+N", NewProject), Ui.Item("\uE8E5", "Open project…", "Ctrl+O", OpenFileDialog), Ui.Sub("\uE81C", "Open recent project", RecentItems()), new Separator(), Ui.Item("\uE74E", "Save project", "Ctrl+S", SaveFile, _p.Clips.Count + _p.Audio.Count > 0), Ui.Item("\uE792", "Save project as…", "Ctrl+Shift+S", SaveFileAs, _p.Clips.Count + _p.Audio.Count > 0), new Separator(), Ui.Item("\uE838", "Show project in folder", null, () => { if (_p.File is { } f && File.Exists(f)) Reveal(f); }, _p.File is { } g && File.Exists(g))];
    void ProjectMenu() => Ui.Popup(ProjectItems());
    /// <summary>Saved project files follow a clip that was renamed or moved, too.</summary>
    static void RepathFiles(string from, string to)
    {
        var files = new HashSet<string>(Project.Recent(50).Select(r => r.p.File).OfType<string>(), StringComparer.OrdinalIgnoreCase); try { if (Directory.Exists(S.ProjectFolder)) files.UnionWith(Directory.GetFiles(S.ProjectFolder, "*" + Ext)); } catch { }
        foreach (var f in files) try { if (File.Exists(f) && Json.Parse<Project>(File.ReadAllText(f)) is { } p && p.Repath(from, to)) { File.WriteAllText(f + ".tmp", Json.Str(p)); File.Move(f + ".tmp", f, true); } } catch (Exception e) { Log.Write("repath " + f + ": " + e.Message); }
    }
}
