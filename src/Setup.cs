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
        if (Trial.On) return null;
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
