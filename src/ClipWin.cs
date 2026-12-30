using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Snapback;

/// <summary>The pop-out for one clip's effects and crop, with its picture before and after. And the switch between ways of looking at the picture.</summary>
public partial class MainWindow
{
    Window? _cw; StackPanel? _cwBox; Image _cwA = null!, _cwB = null!; Border _cwSlot = null!; TextBlock _cwName = null!; ToggleButton _cwFx = null!, _cwCrop = null!; Button _cwPlay = null!; Slider _cwBar = null!; DispatcherTimer? _cwT; Rect _cwAt; bool _cwMove; double _cwPos = -1; int _cwVer = -1; Clip? _cwClip;
    /// <summary>The one clip a tool is set to work on, if it is not the whole video.</summary>
    Clip? PopClip => _tool == "fx" && !_fxAll ? Here : _tool == "crop" ? CropOf as Clip : null;
    void ShowPop(Clip c)
    {
        _cwClip = c; if (_cw is null) MakePop(); _cwName.Text = Caps.Up(System.IO.Path.GetFileNameWithoutExtension(c.Path)); _cwFx.IsChecked = _tool == "fx"; _cwCrop.IsChecked = _tool == "crop"; _cwBar.Maximum = Math.Max(0.1, c.Length); _cwVer = -1;
        if (CropBar.Parent is Grid g) { g.Children.Remove(CropBar); _cwSlot.Child = CropBar; }
    }
    void MakePop()
    {
        _cwBox = new StackPanel { Margin = new Thickness(14, 4, 14, 14) }; var g = new Grid(); g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star), MinHeight = 90 }); foreach (var _ in new int[3]) g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new() { Height = new GridLength(1.25, GridUnitType.Star), MinHeight = 90 });
        void At(UIElement e, int row) { Grid.SetRow(e, row); g.Children.Add(e); }
        var top = new DockPanel { Margin = new Thickness(12, 9, 12, 7) }; var segs = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(segs, Dock.Right); top.Children.Add(segs);
        ToggleButton Seg(string icon, string t, string a, string b, Action go) { var x = new ToggleButton { Style = (Style)FindResource("Flat"), Content = Ui.Tool(icon, t, a, b, 22, 12.5), Padding = new Thickness(7, 4, 10, 4), Margin = new Thickness(4, 0, 0, 0) }; x.Click += (_, _) => { go(); BuildProps(); }; segs.Children.Add(x); return x; }
        _cwFx = Seg("\uE790", "Effects", "#FFC24B", "#F0643B", () => { if (_cwClip is { } c) Line.Selected = c; _fxAll = false; _fxOne = null; SetTool("fx"); }); _cwCrop = Seg("\uE7A8", "Crop", "#C77DFF", "#6A3DE8", () => { if (_cwClip is { } c) OpenCrop(c); });
        _cwName = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; top.Children.Add(_cwName); At(top, 0);
        var pics = new UniformGrid { Columns = 2, Margin = new Thickness(9, 0, 9, 0) }; Image Pic(string t) { var i = new Image { Stretch = Stretch.Uniform }; var d = new DockPanel { Margin = new Thickness(3, 0, 3, 0) }; var l = new TextBlock { Text = t, FontSize = 12, Foreground = Ui.R("Dim"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) }; DockPanel.SetDock(l, Dock.Top); d.Children.Add(l); d.Children.Add(new Border { Background = Brushes.Black, Child = i }); pics.Children.Add(d); return i; }
        _cwA = Pic("Before"); _cwB = Pic("After"); At(pics, 1);
        var bar = new DockPanel { Margin = new Thickness(9, 4, 14, 4) }; _cwPlay = new Button { Style = (Style)FindResource("Icon"), FontSize = 18, Content = "\uE768", ToolTip = "Play or pause  (Space)" }; _cwPlay.Click += (_, _) => Eng?.Toggle(); bar.Children.Add(_cwPlay); _cwBar = new Slider { Style = (Style)FindResource("Thin"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        _cwBar.ValueChanged += (_, e) => { if (_cwMove || _cwClip is not { } c || _p.Clips.IndexOf(c) is var i && i < 0) return; Drag(_p.StartOf(i) + Math.Min(e.NewValue, c.Length - 0.5 / c.Fps), !_cwBar.IsMouseCaptureWithin); }; _cwBar.PreviewMouseLeftButtonUp += (_, _) => { if (_cwClip is { } c && _p.Clips.IndexOf(c) is var i && i >= 0) Drag(_p.StartOf(i) + Math.Min(_cwBar.Value, c.Length - 0.5 / c.Fps), true); }; bar.Children.Add(_cwBar); At(bar, 2);
        _cwSlot = new Border(); At(_cwSlot, 3); At(new GridSplitter { Height = 8, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Background = (Brush)FindResource("SplitH"), Focusable = false, Visibility = Visibility.Collapsed }, 4); At(new ScrollViewer { Content = _cwBox, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, 5);
        var w = _cw = new Window { Owner = this, Title = "This clip", Width = Math.Clamp(S.PopWidth, 460, 1600), Height = Math.Clamp(S.PopHeight, 420, SystemParameters.WorkArea.Height), MinWidth = 440, MinHeight = 400, FontFamily = Caps.Font, ShowInTaskbar = false, ShowActivated = ShowActivated, Background = Ui.R("Bg"), Foreground = Ui.R("Fg"), WindowStartupLocation = WindowStartupLocation.Manual, Content = g };
        if (_cwAt.Width > 0) { w.Left = _cwAt.X; w.Top = _cwAt.Y; } else if (PresentationSource.FromVisual(this) is { } src) { var o = src.CompositionTarget.TransformFromDevice.Transform(PointToScreen(new Point(14, 62))); w.Left = o.X; w.Top = o.Y; }
        w.SourceInitialized += (_, _) => Ui.DarkTitle(w); w.PreviewKeyDown += (s, e) => { if (e.OriginalSource is not TextBox) OnKey(s, e); };
        w.Closing += (_, _) => { _cwAt = new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight); S.PopWidth = w.ActualWidth; S.PopHeight = w.ActualHeight; S.Save(); if (_cw != w) return; Forget(); SetTool(""); };
        _cwT = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) }; _cwT.Tick += (_, _) => DrawPop(); _cwT.Start(); w.Show(); Motion.In(g, 0, 10, 140);
    }
    void Forget() { _cwT?.Stop(); _cwT = null; _cwSlot.Child = null; if (CropBar.Parent is null) EditStage.Children.Add(CropBar); _cw = null; _cwBox = null; _cwClip = null; }
    void ClosePop() { if (_cw is not { } w) return; Forget(); w.Close(); }
    void DrawPop()
    {
        if (Eng is null || _cwClip is not { } c || _p.Clips.IndexOf(c) is var i && i < 0) return; double a = _p.StartOf(i), t = Eng.Position; _cwPlay.Content = Eng.Playing ? "\uE769" : "\uE768"; if (!_cwBar.IsMouseCaptureWithin) { _cwMove = true; _cwBar.Value = Math.Clamp(t - a, 0, c.Length); _cwMove = false; }
        // Drawn again after every change of place or look, and for a moment afterwards while the new frame arrives.
        if (t < a - 1e-6 || t > a + c.Length + 1e-6) return; int v = (int)Eng.Stage.Draws; if (t == _cwPos && v == _cwVer) return; _cwPos = t; _cwVer = v; var s = Eng.Moment(); int m = Math.Clamp((int)_cwB.ActualWidth, 320, 960); _cwA.Source = Bmp(Eng.Stage.Grab(s.Plain(true, i), m)) ?? _cwA.Source; _cwB.Source = Bmp(Eng.Stage.Grab(s, m)) ?? _cwB.Source;
    }
    static BitmapSource? Bmp((byte[] rgba, int w, int h)? q)
    {
        if (q is not { } g) return null; for (int z = 0; z < g.rgba.Length; z += 4) (g.rgba[z], g.rgba[z + 2]) = (g.rgba[z + 2], g.rgba[z]); var b = BitmapSource.Create(g.w, g.h, 96, 96, PixelFormats.Bgr32, null, g.rgba, g.w * 4); b.Freeze(); return b;
    }

    // ---- ways of looking at the picture
    Button _viewBtn = null!; bool Comparing => Eng?.Compare == true; bool Normal => _tool is not ("crop" or "fx") && !Comparing;
    /// <summary>Everyday view is the default. In any other one this button is the way back.</summary>
    void MakeViewBtn() { _viewBtn = new Button { Style = (Style)FindResource("Flat"), VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5, Padding = new Thickness(9, 5, 10, 5), Margin = new Thickness(0, 0, 4, 0) }; _viewBtn.Click += (_, _) => { if (Normal) Dispatcher.BeginInvoke(() => OpenFor("View", () => Rows("View", ViewItems()))); else NormalView(); }; _viewBtn.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.Popup(ViewItems()); }; DockPanel.SetDock(_viewBtn, Dock.Right); EditTools.Children.Add(_viewBtn); ShowViewBtn(); }
    void ShowViewBtn()
    {
        if (_viewBtn is null) return; bool n = Normal; var s = new StackPanel { Orientation = Orientation.Horizontal }; s.Children.Add(new TextBlock { Text = n ? "\uE8A9" : "\uE72B", FontFamily = Ui.Icons, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) }); s.Children.Add(new TextBlock { Text = n ? "Toggle view" : "Back to normal view", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        _viewBtn.Content = s; _viewBtn.Background = n ? Brushes.Transparent : Ui.B("#33F0BC4B"); _viewBtn.Foreground = n ? Ui.R("Fg") : Ui.B("#F7CE6E"); _viewBtn.ToolTip = n ? "Choose how the picture is shown" : "Close the crop or effects view and go back to the normal picture  (Esc)\nRight-click for the other views"; Squeeze();
    }
    void NormalView() { Compare(false); if (_tool.Length > 0) SetTool(""); ShowViewBtn(); }
    void Compare(bool on) { if (Eng is not null) { Eng.Compare = on; Eng.Redraw(); } ShowViewBtn(); }
    List<object> ViewItems()
    {
        bool crop = _tool == "crop", fx = Comparing; void Crop(bool on) { if (on == (_tool == "crop")) return; if (!on) SetTool(""); else if (_p.Clips.Count == 0) Say("Add a clip to the timeline first."); else OpenCrop(null); }
        return [Ui.Item("", "Normal view", "Esc", NormalView, true, Normal), new Separator(), Ui.Item("", "Crop view", "C", () => { bool f = fx && !crop; Crop(!crop); Compare(f); }, true, crop && !fx), Ui.Item("", "Effects view, before and after", null, () => { bool on = !(fx && !crop); Crop(false); Compare(on); }, true, fx && !crop), Ui.Item("", "Crop and effects together", null, () => { bool on = !(fx && crop); Crop(on); Compare(on); }, true, fx && crop)];
    }
}
