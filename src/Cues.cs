using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Snapback;

/// <summary>Small cues drawn over the video: the play and pause flash, and the bar that shows where the hidden list is.</summary>
public partial class MainWindow
{
    [DllImport("user32")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int i); [DllImport("user32")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v);
    /// <summary>Clicks and double-clicks go straight through to the video.</summary>
    static void Through(Popup p) { if (p.Child is { } c && PresentationSource.FromVisual(c) is HwndSource s) SetWindowLongPtrW(s.Handle, -20, (IntPtr)(GetWindowLongPtrW(s.Handle, -20).ToInt64() | 0x20 | 0x08000000)); Ui.Behind(p); }

    // ---- play and pause
    Popup? _cue; TextBlock _cueIcon = null!; Border _cueDisc = null!; int _cueTurn;
    void Flash(bool playing)
    {
        if (!S.Animations || !IsVisible || Video.ActualHeight < 60) return;
        if (_cue is null)
        {
            _cueIcon = new TextBlock { FontFamily = Ui.Icons, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; _cueDisc = new Border { Background = Ui.Fix("#A6090D16"), Child = _cueIcon, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _cue = new Popup { AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false, Placement = PlacementMode.Center, PlacementTarget = Video, Child = new Grid { Children = { _cueDisc } } }; _cue.Opened += (_, _) => Through(_cue);
        }
        double d = Math.Clamp(Video.ActualHeight * 0.12, 38, 76); _cueDisc.Width = _cueDisc.Height = d; _cueDisc.CornerRadius = new CornerRadius(d / 2); _cueIcon.FontSize = d * 0.42; _cueIcon.Text = playing ? "\uE768" : "\uE769"; _cueIcon.Margin = new Thickness(playing ? d * 0.05 : 0, 0, 0, 0); var g = (Grid)_cue.Child; g.Width = g.Height = d * 1.35;
        int turn = ++_cueTurn; _cue.IsOpen = false; _cue.IsOpen = true; const int ms = 320; var s = (ScaleTransform)_cueDisc.RenderTransform; s.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 140, 0.96)); s.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 140, 0.96));
        var f = new DoubleAnimationUsingKeyFrames(); f.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero))); f.KeyFrames.Add(new LinearDoubleKeyFrame(0.75, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70)))); f.KeyFrames.Add(new LinearDoubleKeyFrame(0.7, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170)))); f.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)))); f.Completed += (_, _) => { if (turn == _cueTurn) _cue.IsOpen = false; }; _cueDisc.BeginAnimation(OpacityProperty, f);
        // The round button answers as well, unless the mouse is on it: then it already moves with the press.
        if (BtnPlay.IsMouseOver) return;
        if (BtnPlay.RenderTransform is not ScaleTransform b || b.IsFrozen) { BtnPlay.RenderTransform = b = new ScaleTransform(); BtnPlay.RenderTransformOrigin = new Point(0.5, 0.5); } b.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 140, 0.97)); b.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 140, 0.97));
    }

    // ---- the hidden list
    Popup? _grip; Border _gripBar = null!; double _gripTo;
    /// <summary>A little gray bar at the left edge while the list is hidden. Faint when the mouse is in the window, clear when it comes near.</summary>
    void Grip(double to)
    {
        if (to == _gripTo) return; _gripTo = to; if (_grip is null)
        {
            _gripBar = new Border { Width = 5, CornerRadius = new CornerRadius(2.5), Background = Ui.Fix("#C3CAD6"), BorderBrush = Ui.Fix("#66000000"), BorderThickness = new Thickness(0.5), Opacity = 0 };
            _grip = new Popup { AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false, Placement = PlacementMode.Relative, PlacementTarget = Root, Child = _gripBar }; _grip.Opened += (_, _) => Through(_grip);
        }
        if (to > 0 && !_grip.IsOpen) { double t = TopBar.IsVisible ? TopBar.ActualHeight : 0, h = Math.Clamp((Root.ActualHeight - t) * 0.16, 40, 84); _gripBar.Height = h; _grip.HorizontalOffset = 5; _grip.VerticalOffset = t + (Root.ActualHeight - t) * 0.44 - h / 2; _grip.IsOpen = true; }
        var a = Motion.To(to, S.Animations ? to > 0 ? 160 : 220 : 0); a.Completed += (_, _) => { if (_gripTo == 0) _grip.IsOpen = false; }; _gripBar.BeginAnimation(OpacityProperty, a);
    }
    void GripAway() { _gripTo = 0; if (_grip is null) return; _gripBar.BeginAnimation(OpacityProperty, null); _grip.IsOpen = false; }

    // ---- sharing out the Edit tab
    /// <summary>The list, the picture, the panel and the timeline keep their share of the window, whatever its size.</summary>
    void Spread()
    {
        if (!Editing || EditStage is null || ActualWidth < 100) return; double list = FileCol.Width.IsAbsolute ? FileCol.Width.Value : FileCol.ActualWidth, stage = ActualWidth - 16 - list - (list > 0 ? 8 : 0), h = ActualHeight;
        // In a narrow window the picture gives way, so nothing in the Render section is cut off.
        PicCol.MinWidth = Math.Clamp(stage - 262, 60, 300); PropCol.Width = new GridLength(Math.Clamp(stage * S.PropShare, 254, Math.Clamp(stage - 308, 254, 620))); EditRow.Height = new GridLength(Math.Clamp(h * S.TimeShare, 150, Math.Max(150, h - 320)));
    }
    /// <summary>Remember where the dividers were put, as shares.</summary>
    void KeepShares() { if (!Editing) return; if (EditStage.ActualWidth > 300) S.PropShare = Math.Clamp(PropCol.ActualWidth / EditStage.ActualWidth, 0.1, 0.6); if (EditRow.ActualHeight > 100) S.TimeShare = Math.Clamp(EditRow.ActualHeight / ActualHeight, 0.12, 0.8); S.Save(); }
}
