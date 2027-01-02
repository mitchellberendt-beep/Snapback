using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Snapback.Capture;

/// <summary>The colors of the replay and recording signs. Their shapes never change: replay is a disc with an arrow ring inside and recording a plain dot, so they differ without color too.</summary>
public static class Signs
{
    public const string Red = "#E02B20"; static readonly (string name, string color)[] Ready = [("Red", Red), ("Orange", "#E8740C"), ("Green", "#1E9E4A"), ("Blue", "#1466C8"), ("Purple", "#8A3FD1"), ("Pink", "#D6308A")];
    public static string Of(bool rec) { var s = Deck.I?.S; var c = rec ? s?.RecordColor : s?.ReplayColor; return Good(c) ? c! : Red; }
    static bool Good(string? c) { if (string.IsNullOrEmpty(c)) return false; try { ColorConverter.ConvertFromString(c); return true; } catch { return false; } }
    public static Color Parse(string c) => (Color)ColorConverter.ConvertFromString(c);
    /// <summary>What a color is shown against: white, or dark for a pale color that white would swallow.</summary>
    public static Brush Behind(Color c) => Ui.Fix(Theme.Contrast(c, Colors.White) >= 2.2 ? "#FFFFFF" : "#141821");

    /// <summary>A row for Settings: the sign as it will look, the ready colors, one of your own, and the way back. Get gives what was picked, empty for the standard color.</summary>
    public static (UIElement row, Func<string> get) Row(Window owner, string name, bool rec, string now)
    {
        string at = Good(now) ? now : ""; var pic = new Image { Width = 34, Height = 34, Margin = new(-4, -4, 6, -4), VerticalAlignment = VerticalAlignment.Center }; var w = new WrapPanel { Margin = new(0, 8, 0, 0) }; w.Children.Add(pic); var t = Ui.Text(name); t.Width = 128; t.VerticalAlignment = VerticalAlignment.Center; w.Children.Add(t); var dots = new List<(Border b, string c)>(); Button back = null!; back = Ui.Btn("Default", () => Set("")); var own = Ui.Btn("Custom…", () => { if (Ask(owner, name, at == "" ? Red : at) is { } c) Set(c); });
        foreach (var (n, c) in Ready) { var b = new Border { Width = 24, Height = 24, CornerRadius = new(12), Background = Ui.Fix(c), BorderThickness = new(2.5) }; var k = Ui.Btn("", () => Set(c == Red ? "" : c)); k.Content = b; k.Background = Brushes.Transparent; k.Padding = new(3); k.Margin = new(0); k.ToolTip = n; k.VerticalAlignment = VerticalAlignment.Center; System.Windows.Automation.AutomationProperties.SetName(k, $"{name}: {n}"); dots.Add((b, c)); w.Children.Add(k); }
        foreach (var b in new[] { own, back }) { b.FontSize = 13; b.Padding = new(11, 4, 11, 5); b.Margin = new(5, 0, 0, 0); w.Children.Add(b); } back.ToolTip = "Back to red"; void Set(string c) { at = c; Show(); } Show(); return (w, () => at);
        void Show() { string c = at == "" ? Red : at; pic.Source = Tray.Small(rec, false, c, 64); foreach (var (b, x) in dots) b.BorderBrush = x.Equals(c, StringComparison.OrdinalIgnoreCase) ? Ui.R("Fg") : Brushes.Transparent; back.IsEnabled = at != ""; }
    }
    static string? Ask(Window owner, string name, string at)
    {
        string? got = null; string c = at; var w = Ui.Dialog(owner, name, 360); var s = new StackPanel { Margin = new(18) }; s.Children.Add(new ColorsWindow.Picker("Color", at, x => c = x)); var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 16, 0, 0) }; r.Children.Add(Ui.Btn("Cancel", w.Close)); r.Children.Add(Ui.Btn("Use this color", () => { got = c; w.Close(); }, true)); s.Children.Add(r); w.Content = s; w.ShowDialog(); return got;
    }
}
