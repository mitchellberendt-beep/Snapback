using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Snapback;

/// <summary>Space plays and pauses, wherever the keyboard is. It never presses a button, a tab or a box; Enter does that. Only while typing is it a space.</summary>
public static class PlayKey
{
    public static void Start() { EventManager.RegisterClassHandler(typeof(FrameworkElement), Keyboard.PreviewKeyDownEvent, new KeyEventHandler(Down)); EventManager.RegisterClassHandler(typeof(FrameworkElement), Keyboard.PreviewKeyUpEvent, new KeyEventHandler((_, e) => { if (Mine(e)) e.Handled = true; })); }
    static bool Typing(object o) => o is TextBoxBase { IsReadOnly: false } or PasswordBox;
    /// <summary>The window that asks for a shortcut needs Space together with other keys.</summary>
    public const string AsksKeys = "keys";
    static bool Mine(KeyEventArgs e) => e.Key == Key.Space && !Typing(e.OriginalSource) && !(Keyboard.Modifiers != ModifierKeys.None && e.OriginalSource is DependencyObject d && Window.GetWindow(d)?.Tag is AsksKeys);
    static void Down(object _, KeyEventArgs e)
    {
        if (Mine(e))
        {
            e.Handled = true; if (e.IsRepeat || Application.Current.MainWindow is not MainWindow m || e.OriginalSource is not DependencyObject d || d is MenuItem or ContextMenu) return;
            var w = Window.GetWindow(d); if (w is null || w == m || w is Tour || m.PlaysFrom(w)) m.PlayOrPause(); return;
        }
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is ToggleButton b) KeyboardNavigation.SetAcceptsReturn(b, true); else if (e.OriginalSource is ComboBox { IsDropDownOpen: false, IsEditable: false } c) { e.Handled = true; c.IsDropDownOpen = true; }
    }
}

public partial class MainWindow
{
    /// <summary>The small windows that belong to the player: the one for a clip's effects, and the bar in full screen.</summary>
    internal bool PlaysFrom(Window w) => w == _cw || w == _fsBar;
    /// <summary>In Capture, Help and the Render Queue there is nothing to play, so nothing happens.</summary>
    internal void PlayOrPause() { if (_queueOn || Editing && MicKey(Key.Space, false)) return; TogglePlay(); }
    /// <summary>After the mouse was used, the keyboard belongs to the player again, whatever had it before.</summary>
    void KeysBack() { if (Keyboard.FocusedElement is Control c && Pill.GetKeys(c) && Window.GetWindow(c) == this) Refocus(); }
}
