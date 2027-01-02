using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;

[assembly: AssemblyTitle("Snapback Setup")]
[assembly: AssemblyProduct("Snapback")]
[assembly: AssemblyDescription("Snapback Setup")]

// Installs for the signed-in user only, so Windows never asks for an administrator, and updates can be put in place later.
// The same program, without its payload, is left behind as Uninstall.exe.
static class Work
{
    public const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Snapback"; public static readonly string Me = Assembly.GetExecutingAssembly().Location;
    public static string Menu { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Snapback.lnk"); } } public static string Desk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Snapback.lnk"); } }
    static object Call(object o, string n, BindingFlags f, params object[] a) { return o.GetType().InvokeMember(n, f, null, o, a); }
    static object Link(string lnk) { var sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); return Call(sh, "CreateShortcut", BindingFlags.InvokeMethod, lnk); }
    static string Target(string lnk) { try { return File.Exists(lnk) ? (string)Call(Link(lnk), "TargetPath", BindingFlags.GetProperty) : ""; } catch { return ""; } }
    static void Shortcut(string lnk, string exe) { var l = Link(lnk); Call(l, "TargetPath", BindingFlags.SetProperty, exe); Call(l, "WorkingDirectory", BindingFlags.SetProperty, Path.GetDirectoryName(exe)); Call(l, "Description", BindingFlags.SetProperty, "Watch and edit game clips"); Call(l, "Save", BindingFlags.InvokeMethod); }
    static bool Have(string d) { return d.Length > 3 && File.Exists(Path.Combine(d, "app", "Snapback.exe")); }
    /// Where Snapback is already, if it is, so installing again updates that copy and keeps its settings.
    public static string Existing()
    {
        try { using (var k = Registry.CurrentUser.OpenSubKey(Key)) { var d = k == null ? null : k.GetValue("InstallLocation") as string; if (d != null && Have(d)) return d; } } catch { }
        foreach (var l in new[] { Menu, Desk }) { var t = Target(l); try { if (t.EndsWith(@"\app\Snapback.exe", StringComparison.OrdinalIgnoreCase) && Have(Path.GetDirectoryName(Path.GetDirectoryName(t)))) return Path.GetDirectoryName(Path.GetDirectoryName(t)); } catch { } } return null;
    }
    public static string Usual { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Snapback"); } }
    public static bool Running(string dir)
    {
        var exe = Path.Combine(dir, "app", "Snapback.exe"); foreach (var p in Process.GetProcessesByName("Snapback")) try { if (p.MainModule.FileName.Equals(exe, StringComparison.OrdinalIgnoreCase)) return true; } catch { }
        return false;
    }
    static void Drop(string d) { for (int i = 0; ; i++) try { if (Directory.Exists(d)) Directory.Delete(d, true); return; } catch { if (i > 12) throw; Thread.Sleep(250); } }
    static void Shift(string a, string b) { for (int i = 0; ; i++) try { Directory.Move(a, b); return; } catch { if (i > 20) throw; Thread.Sleep(250); } }

    /// The new version is unpacked and checked beside the old one. Only then do they trade places, so a failure leaves the old one working.
    public static void Install(Payload p, string dir, bool desk, bool links, Action<double> progress)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\'); var app = Path.Combine(dir, "app"); string fresh = Path.Combine(dir, "app.new"), old = Path.Combine(dir, "app.old"); Directory.CreateDirectory(dir);
        long free = new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace; if (free < p.Total + (200L << 20)) throw new IOException(string.Format("There isn't enough space on {0} It needs {1:0} MB.", Path.GetPathRoot(dir), p.Total / 1e6 + 200));
        if (Directory.Exists(app) && !File.Exists(Path.Combine(app, "Snapback.exe")) && Directory.EnumerateFileSystemEntries(app).Any()) throw new IOException("That folder already has something else in it called app. Pick another folder.");
        Drop(fresh); try { p.Extract(Me, fresh, progress); } catch { try { Drop(fresh); } catch { } throw; }
        if (Directory.Exists(app)) { Drop(old); Shift(app, old); } try { Shift(fresh, app); } catch { if (Directory.Exists(old)) Shift(old, app); throw; } try { Drop(old); } catch { }
        var un = Path.Combine(dir, "Uninstall.exe"); if (!un.Equals(Me, StringComparison.OrdinalIgnoreCase)) using (var a = File.OpenRead(Me)) using (var b = File.Create(un)) { var buf = new byte[1 << 16]; long left = p.Stub; int k; while (left > 0 && (k = a.Read(buf, 0, (int)Math.Min(buf.Length, left))) > 0) { b.Write(buf, 0, k); left -= k; } }
        progress(0.99); if (!links) return; var exe = Path.Combine(app, "Snapback.exe");
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            k.SetValue("DisplayName", "Snapback"); k.SetValue("DisplayVersion", p.Version); k.SetValue("Publisher", "Snapback"); k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", dir); k.SetValue("UninstallString", "\"" + un + "\" /uninstall"); k.SetValue("QuietUninstallString", "\"" + un + "\" /uninstall /quiet");
            k.SetValue("EstimatedSize", (int)(p.Total / 1024), RegistryValueKind.DWord); k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        Shortcut(Menu, exe); if (desk) Shortcut(Desk, exe); progress(1);
    }
    /// Takes away only what the installer and Snapback put there. Clips, renders and saved projects are never touched.
    public static void Uninstall(string dir, bool data, bool links)
    {
        var app = Path.Combine(dir, "app"); if (!File.Exists(Path.Combine(app, "Snapback.exe"))) throw new IOException("Snapback isn't in " + dir); var exe = Path.Combine(app, "Snapback.exe"); Drop(app); if (data) Drop(Path.Combine(dir, "data"));
        if (links)
        {
            foreach (var l in new[] { Menu, Desk }) if (Target(l).Equals(exe, StringComparison.OrdinalIgnoreCase)) try { File.Delete(l); } catch { }
            Action<string> tree = s => { try { Registry.CurrentUser.DeleteSubKeyTree(s, false); } catch { } }; tree(Key); tree(@"Software\Classes\Snapback.Video"); tree(@"Software\Classes\Snapback.Project"); tree(@"Software\Snapback\Capabilities");
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null && (k.GetValue("Snapback") as string ?? "").IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0) { k.DeleteValue("Snapback", false); using (var a = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true)) if (a != null) a.DeleteValue("Snapback", false); } } catch { }
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true)) if (k != null) k.DeleteValue("Snapback", false); } catch { }
            try { using (var c = Registry.CurrentUser.OpenSubKey(@"Software\Classes")) foreach (var e in c.GetSubKeyNames().Where(n => n.StartsWith("."))) try { using (var k = c.OpenSubKey(e + @"\OpenWithProgids")) if (k == null || k.GetValue("Snapback.Video") == null) continue; using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + e + @"\OpenWithProgids", true)) k.DeleteValue("Snapback.Video", false); } catch { } } catch { }
        }
    }
    /// This program can't delete itself while it runs, so Windows does it a moment later. The folder goes too, but only if it is empty.
    public static void Vanish(string dir) { var un = Path.Combine(dir, "Uninstall.exe"); if (!un.Equals(Me, StringComparison.OrdinalIgnoreCase)) return; Process.Start(new ProcessStartInfo("cmd.exe", "/d /c ping -n 3 127.0.0.1 >nul & del /f /q \"" + un + "\" & rd \"" + dir + "\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }); }
    public static void Open(string dir) { var exe = Path.Combine(dir, "app", "Snapback.exe"); Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); }
}

class Win : Window
{
    readonly Payload _p; readonly string _dir0; readonly bool _un, _links; readonly StackPanel _body = new StackPanel(); readonly Border _root; bool _busy; Border _fill; TextBlock _pct; double _wide = 432; string _dir;
    static Brush C(string s) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)); b.Freeze(); return b; }
    static readonly Brush Fg = C("#E8EAED"), Dim = C("#A6AEBF"), Raised = C("#222B3D"), Hover = C("#2C374D"); static readonly Brush Main = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#2590C4"), (Color)ColorConverter.ConvertFromString("#4C5BE0"), 0);
    public Win(Payload p, string dir, bool un, bool links)
    {
        _p = p; _un = un; _links = links; _dir0 = dir; Title = un ? "Remove Snapback" : "Snapback Setup"; Width = 500; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.CanMinimize; Background = Brushes.Transparent; WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); Foreground = Fg; UseLayoutRounding = true; Icon = Pic("app.ico"); TaskbarItemInfo = new TaskbarItemInfo();
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.6, 1) }; bg.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#18233C"), 0)); bg.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#0A0E17"), 0.5));
        _root = new Border { CornerRadius = new CornerRadius(14), Background = bg, BorderBrush = C("#42587C"), BorderThickness = new Thickness(1), Padding = new Thickness(33, 14, 33, 28) }; var g = new Grid(); _root.Child = g; g.Children.Add(_body); var x = Btn("\uE8BB", false, Close); x.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"); x.FontSize = 10; x.Padding = new Thickness(11, 9, 11, 9); x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new Thickness(0, -4, -22, 0); x.Background = Brushes.Transparent; g.Children.Add(x);
        Content = _root; MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } }; Closing += (s, e) => { if (_busy) e.Cancel = true; }; if (un) AskRemove(); else Start();
    }
    static BitmapFrame Pic(string n) { var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(n); return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); }
    static readonly ControlTemplate T = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border x:Name='b' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' CornerRadius='7' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.85'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#8FB7EE'/><Setter TargetName='b' Property='BorderThickness' Value='1'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
    static Button Btn(string t, bool main, Action a) { var b = new Button { Template = T, Content = t, Background = main ? Main : Raised, Foreground = Fg, FontSize = 14, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(8, 0, 0, 0), IsDefault = main, FocusVisualStyle = null, Cursor = Cursors.Hand }; b.Click += (s, e) => a(); return b; }
    static TextBlock Txt(string t, double size, Brush c, double above = 0) { return new TextBlock { Text = t, FontSize = size, Foreground = c, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) }; }
    new void Top(string title, string sub)
    {
        _body.Children.Clear(); var i = new Image { Source = Pic("logo.png"), Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 10) }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); _body.Children.Add(i); var t = Txt(title, 25, Fg); t.FontWeight = FontWeights.SemiBold; t.TextAlignment = TextAlignment.Center; _body.Children.Add(t); var s = Txt(sub, 13.5, Dim, 4); s.TextAlignment = TextAlignment.Center; _body.Children.Add(s);
    }
    void Row(params Button[] b) { var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(-8, 24, 0, 0) }; foreach (var x in b) r.Children.Add(x); _body.Children.Add(r); }
    static CheckBox Tick(string t, bool on) { return new CheckBox { Content = new TextBlock { Text = t, Foreground = Fg, FontSize = 13.5, Margin = new Thickness(4, -2, 0, 0), TextWrapping = TextWrapping.Wrap }, IsChecked = on, Margin = new Thickness(0, 12, 0, 0) }; }
    void Start()
    {
        bool have = File.Exists(Path.Combine(_dir0, "app", "Snapback.exe")); Top(have ? "Update Snapback" : "Snapback", have ? "Version " + _p.Version + ". Your settings, tags and projects stay as they are." : "Watch, cut and share your game clips. Everything it needs is included.");
        _body.Children.Add(Txt("Install to", 12.5, Dim, 22)); var d = new DockPanel { Margin = new Thickness(0, 5, 0, 0) }; var box = new TextBox { Text = _dir0, FontSize = 13, Padding = new Thickness(9, 7, 9, 7), Background = C("#0D1320"), Foreground = Fg, CaretBrush = Fg, BorderBrush = C("#42587C"), IsReadOnly = have };
        if (!have) { var ch = Btn("Change…", false, () => { using (var f = new System.Windows.Forms.FolderBrowserDialog { Description = "Where should Snapback go?" }) if (f.ShowDialog() == System.Windows.Forms.DialogResult.OK) box.Text = Path.GetFileName(f.SelectedPath).Equals("Snapback", StringComparison.OrdinalIgnoreCase) ? f.SelectedPath : Path.Combine(f.SelectedPath, "Snapback"); }); DockPanel.SetDock(ch, Dock.Right); d.Children.Add(ch); } d.Children.Add(box); _body.Children.Add(d);
        var desk = Tick("Put a shortcut on the desktop", !have); if (!have) _body.Children.Add(desk); _body.Children.Add(Txt(string.Format("Uses about {0:0} MB. No administrator password needed.", _p.Total / 1e6), 12, Dim, 14));
        Row(Btn("Cancel", false, Close), Btn(have ? "Update" : "Install", true, () => Go(box.Text.Trim(), desk.IsChecked == true)));
    }
    void Bar(string what) { Top(what, "This takes a moment."); var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Raised, Margin = new Thickness(0, 26, 0, 0) }; _fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Main, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; track.Child = _fill; _body.Children.Add(track); _pct = Txt("", 12.5, Dim, 8); _pct.TextAlignment = TextAlignment.Center; _body.Children.Add(_pct); }
    void At(double v) { Dispatcher.BeginInvoke(new Action(() => { if (_fill == null) return; _fill.Width = _wide * Math.Max(0, Math.Min(1, v)); _pct.Text = string.Format("{0:0}%", v * 100); TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal; TaskbarItemInfo.ProgressValue = v; })); }
    async void Go(string dir, bool desk)
    {
        try { dir = Path.GetFullPath(dir); } catch { return; } _dir = dir; if (Work.Running(dir)) { Top("Snapback is open", "Save what you're working on and close it, then continue."); Row(Btn("Cancel", false, Close), Btn("Continue", true, () => Go(dir, desk))); return; }
        _busy = true; Bar("Installing"); Exception bad = null; try { await Task.Run(() => Work.Install(_p, dir, desk, _links, At)); } catch (Exception e) { bad = e is AggregateException ? e.GetBaseException() : e; } _busy = false; TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
        if (bad != null) { Top("That didn't work", bad.Message + "\nNothing was changed."); Row(Btn("Close", false, Close), Btn("Try again", true, Start)); return; }
        Top("Snapback is ready", "You'll find it in the Start menu."); Row(Btn("Close", false, Close), Btn("Open Snapback", true, () => { Work.Open(dir); Close(); }));
    }
    void AskRemove()
    {
        Top("Remove Snapback?", "Your clips, finished videos and saved project files stay where they are."); var t = Tick("Also delete my Snapback settings, tags and unsaved edits", false); _body.Children.Add(t);
        Row(Btn("Cancel", false, Close), Btn("Remove", true, async () =>
        {
            if (Work.Running(_dir0)) { Top("Snapback is open", "Save what you're working on and close it, then continue."); Row(Btn("Cancel", false, Close), Btn("Continue", true, AskRemove)); return; }
            bool all = t.IsChecked == true; _busy = true; Bar("Removing"); string bad = null; try { await Task.Run(() => Work.Uninstall(_dir0, all, _links)); } catch (Exception e) { bad = e.Message; } _busy = false; if (bad != null) { Top("That didn't work", bad); Row(Btn("Close", true, Close)); return; } Top("Snapback is removed", "Thanks for trying it."); Row(Btn("Close", true, () => { Work.Vanish(_dir0); Close(); }));
        }));
    }
}

static class Start
{
    [STAThread]
    static int Main(string[] a)
    {
        Func<string, bool> on = s => a.Contains(s, StringComparer.OrdinalIgnoreCase); Func<string, string> val = s => a.Where(x => x.StartsWith(s, StringComparison.OrdinalIgnoreCase)).Select(x => x.Substring(s.Length)).FirstOrDefault(); bool links = !on("/nolinks"), quiet = on("/quiet") || on("/update"); var dir = val("/dir=");
        try
        {
            if (!Environment.Is64BitOperatingSystem) throw new Exception("Snapback needs 64-bit Windows 10 or 11."); var p = Payload.Read(Work.Me); bool un = on("/uninstall") || p == null; if (un && dir == null) dir = Path.GetDirectoryName(Work.Me); if (dir == null) dir = Work.Existing() ?? Work.Usual;
            if (quiet) { int id; if (int.TryParse(val("/wait="), out id)) try { Process.GetProcessById(id).WaitForExit(60000); } catch { } for (int i = 0; i < 40 && Work.Running(dir); i++) Thread.Sleep(250); if (Work.Running(dir)) throw new Exception("Snapback is still open."); if (un) { Work.Uninstall(dir, false, links); Work.Vanish(dir); } else Work.Install(p, dir, false, links, x => { }); if (on("/open")) Work.Open(dir); return 0; }
            var shot = val("/shot="); var w = new Win(p, dir, un, links); if (shot != null) { w.ShowActivated = false; w.ShowInTaskbar = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -3000; w.ContentRendered += (s, e) => { var r = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32); r.Render(w); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(r)); using (var f = File.Create(shot)) enc.Save(f); w.Close(); }; } new Application().Run(w); return 0;
        }
        catch (Exception e) { if (quiet) { try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "SnapbackSetup.log"), DateTime.Now + " " + e + "\r\n"); } catch { } if (on("/open")) MessageBox.Show("The update couldn't be finished, so the version you had is still there.\n\n" + e.Message, "Snapback"); return 1; } MessageBox.Show(e.Message, "Snapback Setup"); return 1; }
    }
}
