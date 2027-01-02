using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Snapback;

/// <summary>The list on the left. Pinned and in proportion in a large window; in a small one it floats in from the left edge.</summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct MI { public int size, l, t, r, b, wl, wt, wr, wb; public uint flags; }
    [DllImport("user32")] static extern bool GetCursorPos(out PT p); [DllImport("user32")] static extern IntPtr WindowFromPoint(PT p); [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f); [DllImport("user32", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr m, ref MI i);

    Popup? _fly; Border _flyBox = null!; readonly DispatcherTimer _edge = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(25) }; bool _pinned = true, _pinShown, _told; int _dwell, _away; Point? _fakeMouse;
    /// <summary>About a quarter of the screen or less.</summary>
    bool Small()
    {
        if (_mini) return true; if (WindowState == WindowState.Maximized) return false; double w = ActualWidth, h = ActualHeight; if (Editing) return w < 1000; if (w < 820) return true; if (_tour is not null) return false; /* the tour points at the list and the sound tracks */ if (S.ListStays && w >= 1100) return false; var i = new MI { size = Marshal.SizeOf<MI>() }; var hw = new System.Windows.Interop.WindowInteropHelper(this).Handle; if (hw == 0 || !GetMonitorInfo(MonitorFromWindow(hw, 2), ref i)) return false; double d = VisualTreeHelper.GetDpi(this).DpiScaleX; return w <= (i.wr - i.wl) / d * 0.55 && h <= (i.wb - i.wt) / d * 0.7;
    }
    void InitSide()
    {
        _flyBox = new Border { Background = Ui.B("#0C1019"), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 0, 1, 1), CornerRadius = new CornerRadius(0, 10, 10, 0) };
        _fly = new Popup { AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Relative, PlacementTarget = Root, Child = _flyBox }; TextOptions.SetTextFormattingMode(_flyBox, TextFormattingMode.Ideal); Root.Children.Add(_fly);
        SizeChanged += (_, _) => Side(); StateChanged += (_, _) => Side(); LocationChanged += (_, _) => { Fly(false); GripAway(); }; Deactivated += (_, _) => { if (_fakeMouse is null) { Fly(false); GripAway(); } }; _edge.Tick += (_, _) => Edge(); Side();
    }
    /// <summary>Fit the list to the window.</summary>
    void Side()
    {
        if (_fly is null) return; bool pin = !Small(), show = pin && S.ExplorerVisible && !_full && !_mini; double full = Math.Max(ActualWidth, MinWidth), w = Math.Clamp(full * S.SideShare * Slim, 180, Math.Max(180, full - StageMin - 24)); StageCol.MinWidth = show ? StageMin : 0;
        if (pin != _pinned) { _pinned = pin; Fly(false); if (!pin && !_told && IsLoaded && !_mini) { _told = true; Say("Move the mouse to the left edge for your clips."); } }
        if (pin) Home(); _files.Scale(pin ? w : FlyWidth); FileCol.MinWidth = show ? 170 : 0; FileCol.Width = new GridLength(show ? w : 0); FileSplit.Visibility = show ? Visibility.Visible : Visibility.Collapsed; if (show && !_pinShown && IsLoaded) Motion.In(_files, -14, 0); _pinShown = show; Spread();
        InfoRow.Visibility = pin && !_mini ? Visibility.Visible : Visibility.Collapsed; bool edge = !pin && !_full; if (edge != _edge.IsEnabled) _edge.IsEnabled = edge; if (!edge || _grip?.IsOpen == true) GripAway();
    }
    /// <summary>What the picture side needs at least, so the divider stops there and doesn't jump back afterwards.</summary>
    double StageMin => Math.Min(Editing ? 560 : 460, Math.Max(300, ActualWidth - 260));
    void Home() { if (FileSlot.Content == _files) return; _fly!.IsOpen = false; _flyBox.Child = null; FileSlot.Content = _files; }
    double FlyWidth => Math.Clamp(ActualWidth * 0.32, 190, 320);
    /// <summary>The list gives up some of its share as the window gets smaller, so the picture keeps the room.</summary>
    double Slim => 0.72 + 0.28 * Math.Clamp((Math.Max(ActualWidth, MinWidth) - 820) / 540, 0, 1);
    /// <summary>The window fills the screen.</summary>
    bool Big => WindowState == WindowState.Maximized || _fakeBig; bool _fakeBig;
    /// <summary>Slide the list in over the clip, or put it away.</summary>
    void Fly(bool on)
    {
        if (_fly is null || _fly.IsOpen == on || on && (_pinned || _full)) return; if (!on) { _fly.IsOpen = false; _files.EndPeek(); return; }
        if (FileSlot.Content == _files) FileSlot.Content = null; _flyBox.Child ??= _files; double top = TopBar.IsVisible ? TopBar.ActualHeight : 0; _flyBox.Width = FlyWidth; _flyBox.Height = Math.Max(160, Root.ActualHeight - top); _files.Scale(FlyWidth); _fly.HorizontalOffset = 0; _fly.VerticalOffset = top; _away = 0; _fly.IsOpen = true; Ui.Behind(_fly); GripAway(); Motion.In(_flyBox, -36, 0, 95);
    }
    void Edge()
    {
        if (WindowState == WindowState.Minimized || !IsVisible) { GripAway(); return; } Point m; bool mine = true; if (_fakeMouse is { } f) m = f; else { if (!GetCursorPos(out var c)) return; m = PointFromScreen(new Point(c.x, c.y)); mine = IsActive || GetAncestor(WindowFromPoint(c), 2) == new System.Windows.Interop.WindowInteropHelper(this).Handle; }
        if (_fly!.IsOpen)
        {   // Stay while the mouse is on the list, a menu is open, something is being dragged or a search is being typed.
            bool on = m.X > -12 && m.X < _flyBox.ActualWidth + 24 && m.Y > _fly.VerticalOffset - 10 && m.Y < _fly.VerticalOffset + _flyBox.ActualHeight + 10; _away = on || Ui.MenuOpen || _files.Clip.Open || Mouse.LeftButton == MouseButtonState.Pressed || _files.Typing || _files.Peeking ? 0 : _away + 1; if (_away >= 14) { _away = 0; _dwell = 0; Fly(false); } return;
        }
        double t = TopBar.IsVisible ? TopBar.ActualHeight : 0; bool near = mine && m.X >= 0 && m.X < 26 && m.Y > t + 4 && m.Y < ActualHeight - 60 && Mouse.LeftButton == MouseButtonState.Released; _dwell = near ? _dwell + 1 : 0; if (_dwell >= 2) { _dwell = 0; Fly(true); return; }
        bool inside = mine && m.X >= 0 && m.X < ActualWidth && m.Y > t && m.Y < ActualHeight; Grip(!inside ? 0 : m.X < 130 ? 0.95 : 0.4);
    }
}
