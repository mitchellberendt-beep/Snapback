using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
namespace Snapback.Capture;

/// <summary>Shortcuts that work while a game is in front.</summary>
public sealed class Shortcuts
{
    const int First = 0x5B00; readonly nint _h; readonly Deck _d; readonly bool[] _on = new bool[4], _bad = new bool[4]; readonly string[] _was = ["", "", "", ""]; public Shortcuts(Window w, Deck d) { _d = d; _h = new WindowInteropHelper(w).EnsureHandle(); HwndSource.FromHwnd(_h)!.AddHook(Hook); Apply(); }
    /// <summary>Another program already has these keys, so they don't work here.</summary>
    public bool Taken(int i) => _bad[i];
    /// <summary>Take only the keys that do something now: the lengths while replay is on, and recording once capture has been used.</summary>
    public void Apply() { for (int i = 0; i < 4; i++) { bool want = _d.S.Keys[i] != "" && (i == 3 ? _d.S.Used : _d.Replay); if (want && _on[i] && _was[i] == _d.S.Keys[i]) continue; if (_on[i]) { UnregisterHotKey(_h, First + i); _on[i] = false; } _bad[i] = false; if (!want) continue; _was[i] = _d.S.Keys[i]; if (Read(_was[i]) is var (m, k) && k != 0) { _on[i] = RegisterHotKey(_h, First + i, m | 0x4000, k); _bad[i] = !_on[i]; } } }
    /// <summary>Whether another program has these keys. They are taken for a moment and let go again.</summary>
    public bool Free(string s) { var (m, k) = Read(s); if (k == 0) return false; for (int i = 0; i < 4; i++) if (_on[i] && _was[i] == s) return true; if (!RegisterHotKey(_h, First + 9, m | 0x4000, k)) return false; UnregisterHotKey(_h, First + 9); return true; }
    static (uint m, uint k) Read(string s) { uint m = 0; var p = s.Split('+'); foreach (var x in p[..^1]) m |= x switch { "Ctrl" => 2u, "Shift" => 4u, "Alt" => 1u, "Win" => 8u, _ => 0u }; return Enum.TryParse<Key>(p[^1].Length == 1 && char.IsDigit(p[^1][0]) ? "D" + p[^1] : p[^1], out var k) ? (m, (uint)KeyInterop.VirtualKeyFromKey(k)) : (0, 0); }
    static readonly string[] Ideas = ["Ctrl+Shift+F9", "Ctrl+Shift+F10", "Ctrl+Shift+F11", "Ctrl+Shift+F12"];
    public static string Shown(string s) => s == "" ? "No shortcut" : s.Replace("+", " + ");
    public void Do(int i) { if (i == 3) _ = _d.Record(); else _ = _d.Save(i); }
    nint Hook(nint h, int msg, nint w, nint l, ref bool handled) { if (msg == 0x312 && (int)w is >= First and < First + 4) { Do((int)w - First); handled = true; } return 0; }
    [DllImport("user32")] static extern bool RegisterHotKey(nint h, int id, uint m, uint k); [DllImport("user32")] static extern bool UnregisterHotKey(nint h, int id);

    public static readonly string[] What = ["Save the short replay", "Save the medium replay", "Save the long replay", "Start or stop recording"];
    public static string? Write(Key k, ModifierKeys m) { if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None or Key.DeadCharProcessed or Key.ImeProcessed) return null; string n = k is >= Key.D0 and <= Key.D9 ? ((int)k - (int)Key.D0).ToString() : k.ToString(); return (m.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (m.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (m.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + n; }
    /// <summary>What is wrong with a choice, and whether it can be used anyway.</summary>
    public (string text, bool ok) Judge(int i, string s)
    {
        if (s is "Space" or "Shift+Space") return ("Space is for play and pause. Pick other keys.", false); int j = Array.IndexOf(_d.S.Keys, s); if (j >= 0 && j != i) return ($"You already use these for \"{What[j]}\".", false); bool f = s.Split('+')[^1] is ['F', >= '1' and <= '9', ..] && s.Split('+')[^1].Length > 1; if (!s.Contains('+') && !f || s.StartsWith("Shift+") && s.Count(c => c == '+') == 1 && !f) return ("Add Ctrl or Alt, so typing and playing don't set it off.", false); if (!Free(s)) return ("Another program already uses these keys. Pick others, or change them there.", false);
        return s is "Alt+F4" or "Ctrl+C" or "Ctrl+V" or "Ctrl+X" or "Ctrl+Z" or "Ctrl+S" or "Ctrl+A" or "Alt+Tab" or "Ctrl+F4" ? ("Windows and most programs use these keys, and they would stop working everywhere.", false) : !s.Contains('+') ? ("This works, but the key won't do anything else in your games while it's in use here.", true) : ("These are free.", true);
    }
    public void Ask(Window owner, int i, Action done)
    {
        var w = Ui.Dialog(owner, What[i], 420); w.Tag = PlayKey.AsksKeys; string pick = _d.S.Keys[i]; var s = new StackPanel { Margin = new Thickness(18) }; s.Children.Add(Ui.Text("Press the keys you want. They work while a game is in front.")); var t = Ui.Text(pick == "" ? "Press keys now…" : Shown(pick), false, 22); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 18, 0, 10); t.FontWeight = FontWeights.SemiBold; s.Children.Add(t); var say = Ui.Text("Some programs, such as OBS, don't tell Windows which keys they use. Snapback can't warn about those.", true, 12); say.MinHeight = 34; s.Children.Add(say);
        var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) }; var ok = Ui.Btn("Save", () => { _d.S.Keys[i] = pick; _d.S.Save(); Apply(); w.Close(); done(); }, true); ok.IsEnabled = pick != ""; if (pick == "" && Free(Ideas[i]) && !_d.S.Keys.Contains(Ideas[i])) r.Children.Add(Ui.Btn("Use " + Shown(Ideas[i]), () => { pick = Ideas[i]; t.Text = Shown(pick); say.Text = "These are free."; ok.IsEnabled = true; })); else if (pick != "") r.Children.Add(Ui.Btn("Remove", () => { pick = ""; t.Text = Shown(""); say.Text = ""; ok.IsEnabled = true; })); r.Children.Add(Ui.Btn("Cancel", w.Close)); r.Children.Add(ok); s.Children.Add(r); w.Content = s;
        w.PreviewKeyDown += (_, e) => { var k = e.Key == Key.System ? e.SystemKey : e.Key; if (k == Key.Escape || k is Key.Tab or Key.Enter or Key.Space && Keyboard.Modifiers == ModifierKeys.None) return; e.Handled = true; if (Write(k, Keyboard.Modifiers) is not { } n) return; pick = n; t.Text = Shown(n); var (x, good) = Judge(i, n); say.Text = x; say.Foreground = good ? Ui.R("Dim") : Ui.B("#F7CE6E"); ok.IsEnabled = good; }; w.ShowDialog();
    }
}
