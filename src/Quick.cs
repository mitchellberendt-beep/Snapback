using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Snapback;

/// <summary>A picture of the clip that follows the mouse while it is dragged out of the list.</summary>
public sealed class DragGhost
{
    readonly Window _w; public DragGhost(FileItem i, Window owner)
    {
        var s = new StackPanel { Width = 176 }; var pic = new Border { Height = 99, Background = Ui.B("#0A0E17"), ClipToBounds = true }; if (i.Thumb is { } t) pic.Child = new Image { Source = t, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; else pic.Child = new TextBlock { Text = i.Audio ? "\uE8D6" : "\uE714", FontFamily = Ui.Icons, FontSize = 30, Foreground = Ui.R("Dim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(pic); s.Children.Add(new TextBlock { Text = Caps.Up(i.Name), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.R("Fg"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 5, 8, 6) });
        _w = new Window { Owner = owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowActivated = false, ShowInTaskbar = false, IsHitTestVisible = false, SizeToContent = SizeToContent.WidthAndHeight, ThemeMode = ThemeMode.None, FontFamily = owner.FontFamily, Opacity = 0.9, Title = "Snapback drag", Content = new Border { Background = Ui.B("#1B2436"), BorderBrush = Ui.R("Accent"), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(7), Child = s } };
        var h = new WindowInteropHelper(_w).EnsureHandle(); SetWindowLongPtrW(h, -20, (IntPtr)(GetWindowLongPtrW(h, -20).ToInt64() | 0x08000000 | 0x80 | 0x20)); Follow(); _w.Show(); if (!Settings.Current.Moves) return; var c = (FrameworkElement)_w.Content; c.RenderTransformOrigin = new Point(0, 0.5); var z = new ScaleTransform(); c.RenderTransform = z; z.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 120, 0.97)); z.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 120, 0.97)); c.BeginAnimation(UIElement.OpacityProperty, Motion.To(1, 110, 0));
    }
    public void Follow() { GetCursorPos(out var p); double k = VisualTreeHelper.GetDpi(_w.Owner).DpiScaleX; _w.Left = p.X / k + 16; _w.Top = p.Y / k - 62; }
    public IntPtr Handle => new WindowInteropHelper(_w).Handle;
    /// <summary>Shrink away where it was let go.</summary>
    public void Close() { if (!Settings.Current.Moves || ((FrameworkElement)_w.Content).RenderTransform is not ScaleTransform z) { _w.Close(); return; } var a = Motion.To(0, 120); a.Completed += (_, _) => _w.Close(); z.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(0.97, 120)); z.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(0.97, 120)); ((FrameworkElement)_w.Content).BeginAnimation(UIElement.OpacityProperty, a); }
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; } [DllImport("user32")] static extern bool GetCursorPos(out PT p); [DllImport("user32")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int i); [DllImport("user32")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v);
}

/// <summary>Quick effects and waveform choices in the Edit tab.</summary>
public partial class MainWindow
{
    // ---- quick effects
    readonly Popup _qp = new() { AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Bottom, HorizontalOffset = -6, VerticalOffset = -4 }; readonly DispatcherTimer _qWait = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(380) }, _qWatch = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(90) }; Clip? _qClip; Func<bool>? _qOver; Action? _qPlace; int _qAway; bool _qFake, _qEdit;
    /// <summary>The effects you used last. The rest of the spaces are filled in alphabetical order.</summary>
    static List<FxDef> QuickList() { var l = S.FxUsed.Select(FxDef.Of).OfType<FxDef>().Take(6).ToList(); l.AddRange(FxDef.All.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).Where(d => !l.Contains(d)).Take(6 - l.Count)); return l; }
    static void Used(string id) { S.FxUsed.Remove(id); S.FxUsed.Insert(0, id); if (S.FxUsed.Count > 12) S.FxUsed.RemoveRange(12, S.FxUsed.Count - 12); S.Save(); }
    void InitQuick()
    {
        _qWait.Tick += (_, _) => { _qWait.Stop(); OpenQuick(); }; _qWatch.Tick += (_, _) => { if (_qFake) return; bool on = _qp.Child is { IsMouseOver: true } or { IsKeyboardFocusWithin: true } or { IsMouseCaptureWithin: true } || _qOver?.Invoke() == true; _qAway = on ? 0 : _qAway + 1; if (_qAway >= 4 || Editing != _qEdit) CloseQuick(); }; _qp.Opened += (_, _) => Ui.Behind(_qp);
        InitHovers();
        Line.FxHover += (c, r) => { if (c is null) { if (!_qp.IsOpen) _qWait.Stop(); return; } QuickOver(c, () => Line.OnFx == c, () => { _qp.PlacementTarget = Line; _qp.Placement = PlacementMode.Top; _qp.PlacementRectangle = r; _qp.HorizontalOffset = -6; _qp.VerticalOffset = 4; }); };
    }
    void QuickOver(Clip? c, Func<bool> over, Action place) { if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed) return; if (_qp.IsOpen && _qClip == c) return; CloseQuick(); _qClip = c; _qOver = over; _qPlace = place; _qMake = FxMenu; _qBtn = null; _qWait.Start(); }
    void CloseQuick() { _qWait.Stop(); _qWatch.Stop(); _qp.IsOpen = false; }
    void OpenQuick()
    {
        if (_qMake?.Invoke() is not { } s) return;
        var bd = new Border { Background = Ui.B("#141B29"), BorderBrush = Ui.B("#3E5478"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(11, 9, 11, 10), Margin = new Thickness(6), Child = s }; TextOptions.SetTextFormattingMode(bd, TextFormattingMode.Ideal); _qp.Child = bd; _qPlace?.Invoke(); _qAway = 0; _qEdit = Editing; _qp.IsOpen = true; _qWatch.Start(); Motion.In(bd, 0, 6, 110);
    }
    /// <summary>Put an effect on a clip, or on the whole video, and open its sliders. The same effect again takes it off.</summary>
    void AddFx(string id, Clip? c)
    {
        var d = FxDef.Of(id)!; var l = c is null ? _p.Fx : c.Fx; if (l.Find(f => f.Type == id) is { } have) { l.Remove(have); Commit(); return; } l.Add(d.New()); _p.NoFx = false; Used(id); _fxAll = c is null; if (c is not null) Line.Selected = c; Commit(); if (_tool != "fx") SetTool("fx");
    }

    // ---- everything off, everything on
    /// <summary>Small switches at the top left of the timeline.</summary>
    FrameworkElement Switches()
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 2, 0, 2) }; void B(string text, string tip, bool off, Action a) { var b = new Button { Style = (Style)FindResource("Flat"), Content = text, FontSize = 12.5, Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(0, 0, 4, 0), Foreground = off ? Ui.B("#F7CE6E") : Ui.R("Dim"), Background = off ? Ui.B("#33F0BC4B") : Ui.B("#12FFFFFF"), ToolTip = tip }; b.Click += (_, _) => a(); s.Children.Add(b); }
        B(_p.NoFx ? "FX off" : "FX", _p.NoFx ? "All effects are off. Click to bring them back" : "Disable every effect, in the preview and in renders", _p.NoFx, () => Bypass(!_p.NoFx, _p.NoCrop)); B(_p.NoCrop ? "Crops off" : "Crops", _p.NoCrop ? "All crops are off. Click to bring them back" : "Disable every crop and zoom, in the preview and in renders", _p.NoCrop, () => Bypass(_p.NoFx, !_p.NoCrop)); if (_p.NoFx || _p.NoCrop) B("All on", "Turn everything back on", false, () => Bypass(false, false)); return s;
    }
    void Bypass(bool fx, bool crop) { if (crop && _tool == "crop") SetTool(""); (_p.NoFx, _p.NoCrop) = (fx, crop); Commit(); Say(fx && crop ? "Effects and crops are off" : fx ? "Effects are off" : crop ? "Crops are off" : "Effects and crops are on"); }

    // ---- waveforms
    void SetWaves(string mode) { S.WaveMode = mode; if (mode != "off") S.WaveLast = mode; S.Save(); ApplyWaves(true); }
    void ApplyWaves(bool grow)
    {
        Line.Wave = i => S.WaveMode switch { "off" => false, "all" => true, "pick" => S.WavePick.Contains(i), _ => i == 0 }; Line.Refresh(); if (_h is null) return; BuildHeads(); if (!grow || !Editing) return; double want = Math.Min(Line.WantedHeight + 62, ActualHeight - 400); if (EditRow.ActualHeight < want) { EditRow.Height = new GridLength(want); S.TimeShare = want / ActualHeight; }
    }
    void ToggleWaves() => SetWaves(S.WaveMode == "off" ? S.WaveLast : "off");
    List<object> WaveItems()
    {
        var rec = _p.Clips.Find(c => !c.Gap)?.Path is { } f && System.IO.File.Exists(f) ? Library.I.Get(f) : null; bool off = S.WaveMode == "off";
        var l = new List<object> { Ui.Item("\uE9D9", "Show waveforms", "L, L", ToggleWaves, true, !off), new Separator(), Ui.Item("\uE8D6", "Only the first track", null, () => SetWaves("first"), true, S.WaveMode == "first"), Ui.Item("\uE8A9", "All tracks", null, () => SetWaves("all"), true, S.WaveMode == "all"), new Separator() };
        for (int k = 0; k < Line.Lanes; k++) { if (!Line.HasRow(k)) continue; int i = k; l.Add(Games.Pick(RowName(i), Ui.TrackColor[i], () => Line.Wave(i), () => { var now = Enumerable.Range(0, 8).Where(n => Line.Wave(n)).ToList(); if (!now.Remove(i)) now.Add(i); S.WavePick = now; SetWaves(now.Count == 0 ? "off" : "pick"); })); }
        return l;
    }
}
