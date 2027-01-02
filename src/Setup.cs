using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Snapback;

/// <summary>Tells Windows this app can open videos. Windows itself then asks the user to pick the default.</summary>
public static class Setup
{
    const string Id = "Snapback.Video";
    /// <summary>Where this PC's OBS saves its recordings, so a new user starts in the right place.</summary>
    public static string? ObsFolder()
    {
        if (Trial.Shy) return null;
        try
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "basic", "profiles"); if (!Directory.Exists(d)) return null;
            foreach (var f in Directory.GetFiles(d, "basic.ini", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var l = File.ReadAllLines(f); string? V(string k) => l.FirstOrDefault(x => x.StartsWith(k + "=", StringComparison.OrdinalIgnoreCase))?[(k.Length + 1)..].Replace(@"\\", @"\").Replace('/', '\\').Trim();
                foreach (var p in V("Mode") == "Advanced" ? new[] { V("RecFilePath"), V("FilePath") } : [V("FilePath"), V("RecFilePath")]) if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
            }
        }
        catch (Exception e) { Log.Write("obs folder: " + e.Message); } return null;
    }
    /// <summary>Double-clicking a saved project opens it here. Set up quietly the first time one is saved.</summary>
    public static void Projects()
    {
        if (Environment.GetEnvironmentVariable("SNAPBACK_DATA") is not null) return;
        try { var cmd = $"\"{Environment.ProcessPath}\" \"%1\""; using (var c = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Snapback.Project\shell\open\command")) { if ((string?)c.GetValue("") == cmd) return; c.SetValue("", cmd); } using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Snapback.Project")) { k.SetValue("", "Snapback project"); using var i = k.CreateSubKey("DefaultIcon"); i.SetValue("", $"\"{Environment.ProcessPath}\",0"); } using (var x = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{MainWindow.Ext}")) x.SetValue("", "Snapback.Project"); SHChangeNotify(0x08000000, 0, 0, 0); } catch (Exception e) { Log.Write("projects: " + e.Message); }
    }
    static string RunKey => Capture.Cam.Testing ? @"Software\Snapback\Checks" : @"Software\Microsoft\Windows\CurrentVersion\Run"; const string Allowed = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; public const string Quietly = "--quiet"; static string RunLine => $"\"{Environment.ProcessPath}\" {Quietly}";
    /// <summary>Snapback starts with Windows, for this person only. Windows keeps the setting, and it can be switched off in Task Manager too.</summary>
    static bool _pretend; public static bool AtLogon { get { if (Trial.On) return _pretend; try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); if (k?.GetValue("Snapback") is not string s || !s.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase)) return false; using var a = Registry.CurrentUser.OpenSubKey(Allowed); return Capture.Cam.Testing || a?.GetValue("Snapback") is not byte[] { Length: > 0 } b || (b[0] & 1) == 0; } catch { return false; } } }
    public static bool SetLogon(bool on)
    {
        if (Trial.On) { _pretend = Trial.New && on; return Trial.New; } try { using var k = Registry.CurrentUser.CreateSubKey(RunKey); if (on) k.SetValue("Snapback", RunLine); else k.DeleteValue("Snapback", false); if (!Capture.Cam.Testing) { using var a = Registry.CurrentUser.OpenSubKey(Allowed, true); a?.DeleteValue("Snapback", false); } return true; } catch (Exception e) { Log.Write("start with Windows: " + e.Message); return false; }
    }
    /// <summary>Whether double-clicking an .mp4 already opens this program.</summary>
    public static bool IsPlayer() { try { uint n = 600; var b = new System.Text.StringBuilder(600); return AssocQueryStringW(0, 2, ".mp4", "open", b, ref n) == 0 && b.ToString().Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); } catch { return false; } }
    [System.Runtime.InteropServices.DllImport("shlwapi", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int AssocQueryStringW(uint f, int what, string ext, string verb, System.Text.StringBuilder o, ref uint n);
    /// <summary>Asked once. Windows always makes the person confirm it, so this never claims it is done.</summary>
    public static bool AskPlayer(System.Windows.Window owner)
    {
        bool yes = false; var w = Ui.Dialog(owner, "Your video player", 480); var s = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(20) }; var h = Ui.Text("Make Snapback your default video player?", false, 17); h.FontWeight = System.Windows.FontWeights.SemiBold; s.Children.Add(h);
        var t = Ui.Text("Then double-clicking a clip opens it here. Windows asks you to confirm: on the page that opens, set .mp4 to Snapback.\n\nYou can do this at any time in Settings.", true); t.Margin = new System.Windows.Thickness(0, 10, 0, 18); s.Children.Add(t); if (Trial.New) { var n = Ui.Text(Trial.Nothing, true, 12.5); n.Margin = new System.Windows.Thickness(0, 0, 0, 14); s.Children.Add(n); }
        var r = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right }; r.Children.Add(Ui.Btn("Not now", () => w.Close())); var y = Ui.Btn("Make it my video player", () => { yes = true; w.Close(); }, true); y.IsDefault = true; r.Children.Add(y); s.Children.Add(r); w.Content = s; w.ShowDialog(); return yes;
    }
    public static void Register(MainWindow w)
    {
        if (Trial.On) { w.Say("The trial copy leaves your Windows settings alone."); return; }
        try
        {
            var exe = Environment.ProcessPath!;
            using (var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Id}")) { k.SetValue("", "Video"); using var i = k.CreateSubKey("DefaultIcon"); i.SetValue("", $"\"{exe}\",0"); using var c = k.CreateSubKey(@"shell\open\command"); c.SetValue("", $"\"{exe}\" \"%1\""); }
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Snapback\Capabilities")) { k.SetValue("ApplicationName", "Snapback"); k.SetValue("ApplicationDescription", "Watch and trim game clips"); using var f = k.CreateSubKey("FileAssociations"); foreach (var e in Paths.VideoExtensions) f.SetValue(e, Id); }
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications")) k.SetValue("Snapback", @"Software\Snapback\Capabilities");
            foreach (var e in Paths.VideoExtensions) { using var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{e}\OpenWithProgids"); k.SetValue(Id, ""); }
            SHChangeNotify(0x08000000, 0, 0, 0); Shortcut(exe);
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=Snapback") { UseShellExecute = true });
            w.Say("Snapback is in your Start menu. In the Windows page that just opened, set .mp4 to Snapback.");
        }
        catch (Exception e) { Log.Write("register: " + e); w.Say("Couldn't register with Windows: " + e.Message, true); }
    }
    /// <summary>Keep the version Windows lists under Installed apps right after an update.</summary>
    public static void Version(string v) { if (!Trial.On) try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Snapback", true); if (k?.GetValue("InstallLocation") is string d && Path.GetFullPath(d).TrimEnd('\\').Equals(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('\\')), StringComparison.OrdinalIgnoreCase)) k.SetValue("DisplayVersion", v); } catch (Exception e) { Log.Write("version: " + e.Message); } }
    static void Shortcut(string exe)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell"); if (t is null) return; dynamic sh = Activator.CreateInstance(t)!; dynamic l = sh.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Snapback.lnk")); l.TargetPath = exe; l.WorkingDirectory = Path.GetDirectoryName(exe); l.Description = "Watch and trim game clips"; l.Save();
    }
    [System.Runtime.InteropServices.DllImport("shell32")] static extern void SHChangeNotify(int e, uint f, nint a, nint b);
}
