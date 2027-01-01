using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace Snapback;

/// <summary>The marks of the sites a render is made for, drawn as shapes so they are sharp at any size.</summary>
public static class Logos
{
    static readonly Geometry Yt = Shape("M23.498 6.186a3.016 3.016 0 0 0-2.122-2.136C19.505 3.545 12 3.545 12 3.545s-7.505 0-9.377.505A3.017 3.017 0 0 0 .502 6.186C0 8.07 0 12 0 12s0 3.93.502 5.814a3.016 3.016 0 0 0 2.122 2.136c1.871.505 9.376.505 9.376.505s7.505 0 9.377-.505a3.015 3.015 0 0 0 2.122-2.136C24 15.93 24 12 24 12s0-3.93-.502-5.814z");
    static readonly Geometry Play = Shape("M9.545 15.568V8.432L15.818 12l-6.273 3.568z");
    static readonly Geometry Tt = Shape("M12.525.02c1.31-.02 2.61-.01 3.91-.02.08 1.53.63 3.09 1.75 4.17 1.12 1.11 2.7 1.62 4.24 1.79v4.03c-1.44-.05-2.89-.35-4.2-.97-.57-.26-1.1-.59-1.62-.93-.01 2.92.01 5.84-.02 8.75-.08 1.4-.54 2.79-1.35 3.94-1.31 1.92-3.58 3.17-5.91 3.21-1.43.08-2.86-.31-4.08-1.03-2.02-1.19-3.44-3.37-3.65-5.71-.02-.5-.03-1-.01-1.49.18-1.9 1.12-3.72 2.58-4.96 1.66-1.44 3.98-2.13 6.15-1.72.02 1.48-.04 2.96-.04 4.44-.99-.32-2.15-.23-3.02.37-.63.41-1.11 1.04-1.36 1.75-.21.51-.15 1.07-.14 1.61.24 1.64 1.82 3.02 3.5 2.87 1.12-.01 2.19-.66 2.77-1.61.19-.33.4-.67.41-1.06.1-1.79.06-3.57.07-5.36.01-4.03-.01-8.05.02-12.07z");
    static Geometry Shape(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }
    /// <summary>The mark for a format, or null if it has none.</summary>
    public static FrameworkElement? Mark(string id, double size)
    {
        if (id is not ("youtube" or "tiktok")) return null; var c = new Canvas { Width = 24, Height = 24 }; void Add(Geometry g, Brush b, double dx = 0, double dy = 0) { var p = new Path { Data = g, Fill = b }; Canvas.SetLeft(p, dx); Canvas.SetTop(p, dy); c.Children.Add(p); }
        if (id == "youtube") { Add(Yt, Ui.B("#FF0033")); Add(Play, Brushes.White); } else { Add(Tt, Ui.B("#25F4EE"), -0.9, -0.7); Add(Tt, Ui.B("#FE2C55"), 0.9, 0.7); Add(Tt, Brushes.White); }
        return new Viewbox { Child = c, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }
}

public partial class MainWindow
{
    TextBlock _dcSub = null!;
    /// <summary>A button of the Render section. Tab and Enter reach it too; Space stays play and pause.</summary>
    Button RenderBtn(object content, string name, string tip, Action go)
    {
        var b = new Button { Style = (Style)FindResource("Flat"), Content = content, ToolTip = tip, Focusable = true, IsTabStop = true, HorizontalContentAlignment = HorizontalAlignment.Center }; AutomationProperties.SetName(b, name); AutomationProperties.SetHelpText(b, tip);
        KeyboardNavigation.SetTabNavigation(b, KeyboardNavigationMode.Local); b.Click += (_, _) => { bool keys = b.IsKeyboardFocused && Keyboard.IsKeyDown(Key.Enter); if (!keys) Refocus(); go(); }; return b;
    }
    /// <summary>One rounded box split into a few choices.</summary>
    Border Group(params Button[] parts)
    {
        var g = new Grid(); for (int i = 0; i < parts.Length; i++)
        {
            g.ColumnDefinitions.Add(new()); Grid.SetColumn(parts[i], i); parts[i].Margin = new Thickness(2); parts[i].Padding = new Thickness(4, 6, 4, 6); parts[i].MinHeight = 36; g.Children.Add(parts[i]);
            if (i > 0) { var l = new Border { Width = 1, Background = Ui.R("CardLine"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 9, 0, 9), IsHitTestVisible = false }; Grid.SetColumn(l, i); g.Children.Add(l); }
        }
        return new Border { Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = g };
    }
    Grid RenderRow(Border group, string? side)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 8), MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Stretch }; g.ColumnDefinitions.Add(new() { Width = new GridLength(68) }); g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var t = Ui.Text("Render as", false, 13); t.TextWrapping = TextWrapping.NoWrap; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(2, 0, 0, 0); g.Children.Add(t); Grid.SetColumn(group, 1); g.Children.Add(group);
        if (side is not null) { var s = Ui.Text(side, true, 12); s.TextWrapping = TextWrapping.NoWrap; s.VerticalAlignment = VerticalAlignment.Center; s.Margin = new Thickness(9, 0, 2, 0); Grid.SetColumn(s, 2); g.Children.Add(s); } return g;
    }
    Button RenderCard(string icon, string a, string b, string title, TextBlock sub, string tip, Action go)
    {
        var d = new DockPanel(); var i = Ui.Badge(icon, a, b, 28); i.Margin = new Thickness(0, 0, 10, 0); d.Children.Add(i); var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold }); s.Children.Add(sub); d.Children.Add(s);
        var x = RenderBtn(d, title, tip, go); x.Background = Ui.R("Card"); x.BorderBrush = Ui.R("CardLine"); x.BorderThickness = new Thickness(1); x.HorizontalContentAlignment = HorizontalAlignment.Stretch; x.Padding = new Thickness(9, 7, 8, 7); x.Margin = new Thickness(0, 0, 0, 6); x.MaxWidth = 380; return x;
    }
    void BuildRender()
    {
        var h = Ui.Text("Render", false, 15); h.FontWeight = FontWeights.SemiBold; RenderBox.Children.Add(h); _hint.Foreground = Ui.R("Dim"); RenderBox.Children.Add(_hint);
        static TextBlock T(string s) => new() { Text = s, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        RenderBox.Children.Add(RenderRow(Group(
            RenderBtn(Logos.Mark("youtube", 25)!, "Render as YouTube", "YouTube: an MP4 at the clip's full size and frame rate, high quality", () => Render("youtube")),
            RenderBtn(Logos.Mark("tiktok", 22)!, "Render as TikTok", "TikTok: a 1080×1920 MP4 using your TikTok framing, kept small enough for the phone app", () => Render("tiktok")),
            RenderBtn(T("Both"), "Render as both YouTube and TikTok", "Both: one YouTube file and one TikTok file, named to match", () => Render("both"))), null));
        RenderBox.Children.Add(RenderRow(Group(
            RenderBtn(T("MP3"), "Render as MP3", "MP3: just the sound of your edit, in a small file that plays anywhere", () => Render("mp3")),
            RenderBtn(T("WAV"), "Render as WAV", "WAV: just the sound of your edit, uncompressed, for other editing programs", () => Render("wav"))), "Sound only"));
        _dcSub = Ui.Text("", true, 11.5); RenderBox.Children.Add(RenderCard("\uE8F2", "#7C8CFF", "#4A55D8", "Copy for Discord", _dcSub, "Make a small version and copy it, so you can paste it into a chat with Ctrl+V", DiscordEdit));
        RenderBox.Children.Add(RenderCard("\uE713", "#5AA9FF", "#3466E0", "Custom render…", Ui.Text("Shape, size, quality, file type and more", true, 11.5), "Choose everything yourself. It remembers what you picked last  (Ctrl+E)", () => Render("custom")));
    }
    void RenderHint()
    {
        _hint.Foreground = Lit ? Ui.B("#F2C14E") : Ui.R("Dim"); _hint.Text = Line.Range is { } r ? $"Highlighted part only, {Ui.Time(r.b - r.a, true)}" : !Full ? "Nothing on the timeline yet" : $"Whole timeline, {Ui.Time(_p.Length - _p.ContentStart, true)}";
        _dcSub.Text = $"Shrinks it to under {S.DiscordMB:0.#} MB and copies it, ready to paste";
    }
}
