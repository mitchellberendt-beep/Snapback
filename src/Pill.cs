using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Snapback;

/// <summary>The rounded shape behind every button. Ends are fully round on a normal button, and a tall tile gets the corners of a card.</summary>
public sealed class Pill : Border
{
    public const double Card = 14; public const double Tall = 54;
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); double r = ActualHeight > Tall ? Card : Math.Min(ActualHeight, ActualWidth) / 2; if (Math.Abs(CornerRadius.TopLeft - r) > 0.25) CornerRadius = new CornerRadius(r); }

    // ---- keyboard
    /// <summary>A control that Tab can reach. Clicking it doesn't take the keyboard away from the player, so Space keeps playing and pausing.</summary>
    public static readonly DependencyProperty KeysProperty = DependencyProperty.RegisterAttached("Keys", typeof(bool), typeof(Pill), new PropertyMetadata(false));
    public static bool GetKeys(DependencyObject o) => (bool)o.GetValue(KeysProperty); public static void SetKeys(DependencyObject o, bool v) => o.SetValue(KeysProperty, v);
    static Pill() => EventManager.RegisterClassHandler(typeof(Control), Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => { if (s is Control c && e.NewFocus == s && GetKeys(c) && InputManager.Current.MostRecentInputDevice is MouseDevice) e.Handled = true; }));
    /// <summary>A button or slider that was reached with Tab gets its own keys. Everything else stays with the player and the timeline.</summary>
    public static bool Takes(Key k) => Keyboard.FocusedElement is Control c && GetKeys(c) && (k is Key.Tab || c is ButtonBase && k is Key.Space or Key.Enter || c is RangeBase && k is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown);
    /// <summary>A short note in a pill, such as "No shortcut". Warn makes it stand out.</summary>
    public static Border Note(string text, bool warn, string icon = "") { var s = new StackPanel { Orientation = Orientation.Horizontal }; if (icon != "") s.Children.Add(new TextBlock { Text = icon, FontFamily = Ui.Icons, FontSize = 12, Foreground = warn ? Ui.B("#F7CE6E") : Ui.R("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }); s.Children.Add(new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = warn ? Ui.B("#F7CE6E") : Ui.R("Dim"), VerticalAlignment = VerticalAlignment.Center }); return new Pill { Child = s, Background = Ui.B(warn ? "#26F0BC4B" : "#149DB4DC"), Padding = new Thickness(11, 4, 11, 5), HorizontalAlignment = HorizontalAlignment.Left }; }
}
