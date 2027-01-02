using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Snapback;

/// <summary>Seeing a clip in View as YouTube or TikTok would show it. Only the preview changes: the clip itself and its screenshots stay as they are.</summary>
public partial class MainWindow
{
    ToggleButton _lookYt = null!, _lookTk = null!; bool _tall;

    void InitLook()
    {
        ToggleButton B(string name, string icon, string a, string b, Action click) { var t = new ToggleButton { Style = (Style)FindResource("Icon"), Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Badge(icon, a, b, 21), new TextBlock { Text = name, FontFamily = Caps.Font, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(7, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center } } }, Padding = new Thickness(5, 5, 5, 5) }; System.Windows.Automation.AutomationProperties.SetName(t, "Show as " + name); t.Click += (_, _) => click(); return t; }
        _lookYt = B("YouTube", "\uE768", YtA, YtB, () => SetTall(false)); _lookYt.ToolTip = "See it as a YouTube video, wide 16:9  (V)"; _lookTk = B("TikTok", "\uE8EA", TtA, TtB, () => SetTall(true)); ClipBtns.Children.Insert(0, _lookTk); ClipBtns.Children.Insert(0, _lookYt); _tb["vTik"] = _lookTk; Hovers("vTik", TallMenu, true); LookBtns();
    }
    void LookBtns() { _lookYt.IsChecked = !_tall; _lookTk.IsChecked = _tall; _lookYt.Opacity = _tall ? 0.55 : 1; _lookTk.Opacity = _tall ? 1 : 0.55; }
    void SetTall(bool on) { bool was = _tall; _tall = on; LookBtns(); if (was == on) return; _zv.Reset(); ApplyLook(true); Say(on ? "Showing it as a TikTok / Short" : "Showing it as a YouTube video"); }
    /// <summary>Open the options from the keyboard, with the first one ready to change. Esc closes them.</summary>
    void LookKeys() { SetTall(true); if (_lookTk.Visibility != Visibility.Visible) { Say("Make the window wider to see the TikTok options."); return; } OpenFor("vTik", TallMenu); if (_qp.Child is not FrameworkElement c) return; c.PreviewKeyDown += (_, e) => { if (e.Key != Key.Escape) return; e.Handled = true; CloseQuick(); Refocus(); }; Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => c.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))); }

    FrameworkElement TallMenu()
    {
        var s = Sheet("TikTok preview", "Only how you see it here. It carries over when this clip goes to Edit.", 290); var rest = new StackPanel(); var tiles = new UniformGrid { Columns = 3, Margin = new Thickness(-2, 2, -2, 0) }; var pick = new List<(ToggleButton b, double fill)>(); bool loading = false; Slider size = null!;
        void Go() { if (!_tall) SetTall(true); ApplyLook(false); Soon("looks", S.Save, 500); } static string Pc(double v) => $"{v * 100:0}%"; static string Side(double v, string a, string b) => Math.Abs(v - 0.5) < 0.005 ? "Middle" : v < 0.5 ? $"{(0.5 - v) * 200:0}% {a}" : $"{(v - 0.5) * 200:0}% {b}";
        Slider Sl(Panel to, string label, double val, Func<double, string> fmt, Action<double> set, double? snap, double reset)
        {
            var d = new DockPanel { Margin = new Thickness(0, 7, 0, 0) }; var v = Ui.Text(fmt(val), true, 12); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v); d.Children.Add(Ui.Text(label, false, 12.5)); to.Children.Add(d); var q = new Slider { Style = (Style)FindResource("Thin"), Maximum = 1, Value = val, SmallChange = 0.02, LargeChange = 0.1, Focusable = true, ToolTip = "Double-click to reset" };
            q.ValueChanged += (_, e) => { double x = snap is { } n && Math.Abs(e.NewValue - n) < 0.02 && Math.Abs(e.NewValue - e.OldValue) > 0.0201 ? n : e.NewValue; v.Text = fmt(x); set(x); if (!loading) Go(); }; q.MouseDoubleClick += (_, _) => q.Value = reset; to.Children.Add(q); return q;
        }
        CheckBox Ck(Panel to, string text, bool on, Action<bool> set) { var c = new CheckBox { Content = text, IsChecked = on, FontSize = 13, Margin = new Thickness(0, 10, 0, 0) }; c.Click += (_, _) => { set(c.IsChecked == true); Go(); }; to.Children.Add(c); return c; }
        void Rest()
        {
            foreach (var (b, f) in pick) b.IsChecked = Math.Abs(S.ViewFill - f) < 0.01; rest.Children.Clear(); if (S.ViewFill > 0.01) Sl(rest, "Left / right", S.ViewPan, v => Side(v, "left", "right"), v => S.ViewPan = v, 0.5, 0.5);
            if (S.ViewFill < 0.99) { Sl(rest, "Up / down", S.ViewVY, v => Side(v, "up", "down"), v => S.ViewVY = v, 0.5, 0.5); Ck(rest, "Blurred background", S.ViewBlur, v => { S.ViewBlur = v; Rest(); }); if (S.ViewBlur) Sl(rest, "Blur strength", S.ViewBlurAmount, Pc, v => S.ViewBlurAmount = v, 0.5, 0.5); }
        }
        foreach (var (t, fill, tip) in new[] { ("Fill", 1.0, "Fills the whole screen and cuts off the sides"), ("Middle", 0.35, "A bigger picture with some background"), ("Fit", 0.0, "The whole picture with background above and below") })
        { var b = new ToggleButton { Style = (Style)FindResource("Flat"), Background = Ui.R("Card"), BorderBrush = Ui.R("CardLine"), BorderThickness = new Thickness(1), Content = new TextBlock { Text = t, FontSize = 13, FontWeight = FontWeights.SemiBold }, Margin = new Thickness(2), Padding = new Thickness(4, 6, 4, 6), ToolTip = tip }; b.Click += (_, _) => { loading = true; size.Value = S.ViewFill = fill; loading = false; Rest(); Go(); }; pick.Add((b, fill)); tiles.Children.Add(b); }
        s.Children.Add(tiles); size = Sl(s, "Size", S.ViewFill, v => v <= 0.01 ? "Whole picture" : v >= 0.99 ? "Fills the screen" : Pc(v), v => { double was = S.ViewFill; S.ViewFill = v < 0.02 ? 0 : v > 0.98 ? 1 : v; if (was < 0.99 != S.ViewFill < 0.99 || was > 0.01 != S.ViewFill > 0.01) Rest(); else foreach (var (b, f) in pick) b.IsChecked = Math.Abs(S.ViewFill - f) < 0.01; }, null, 1);
        s.Children.Add(rest); Ck(s, "Show TikTok safe zone", S.SafeZone, v => S.SafeZone = v).ToolTip = "The shaded areas are covered by TikTok's buttons and caption. This is only a guide."; Rest(); return s;
    }

    /// <summary>The picture is reframed on the graphics card while it is drawn, so the clip plays as smoothly as before.</summary>
    void ApplyLook(bool whole)
    {
        if (_v is null) return; static string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        if (whole && !_tall) { _v.Command("change-list", "glsl-shaders", "clr", ""); _v.Set("video-aspect-override", "no"); return; } if (!_tall) return;
        _v.Set("glsl-shader-opts", $"fill={N(S.ViewFill)},pan={N(S.ViewPan)},vy={N(S.ViewVY)},blur={(S.ViewBlur && S.ViewFill < 0.995 ? 1 : 0)},amount={N(S.ViewBlurAmount)},guide={(S.SafeZone ? 1 : 0)}"); if (!whole) return;
        var f = Paths.In("tall.glsl"); try { if (!File.Exists(f) || File.ReadAllText(f) != TallGl) File.WriteAllText(f, TallGl); } catch (Exception e) { Log.Write("look: " + e.Message); } _v.Command("change-list", "glsl-shaders", "set", f); _v.Set("video-aspect-override", "9:16");
    }

    // The same framing as Comp's, for the player in View.
    static string Par(string n, double v) => $"//!PARAM {n}\n//!TYPE DYNAMIC float\n//!MINIMUM 0.0\n//!MAXIMUM 1.0\n{Mpv.N(v)}\n\n";
    static string Gauss(string from, string to, string dir) => $$"""
        //!HOOK MAIN
        //!DESC tall blur {{dir}}
        //!BIND {{from}}
        //!SAVE {{to}}
        //!WIDTH 216
        //!HEIGHT 384
        //!COMPONENTS 3
        //!WHEN blur 0.5 >
        vec4 hook() { float sig = 9.82 * (0.3 + 1.4 * amount); vec3 s = vec3(0.0); float w = 0.0; int n = int(ceil(sig * 2.6));
          for (int i = -n; i <= n; i++) { float x = float(i), k = exp(-x * x / (2.0 * sig * sig)); s += {{from}}_tex({{from}}_pos + {{from}}_pt * vec2({{dir}}) * x).rgb * k; w += k; } return vec4(s / w, 1.0); }


        """;
    static readonly string TallGl = Par("fill", 1) + Par("pan", 0.5) + Par("vy", 0.5) + Par("blur", 0) + Par("amount", 0.5) + Par("guide", 1) + """
        //!HOOK MAIN
        //!DESC tall background
        //!BIND HOOKED
        //!SAVE BGA
        //!WIDTH 216
        //!HEIGHT 384
        //!COMPONENTS 3
        //!WHEN blur 0.5 >
        vec4 hook() { vec2 O = vec2(216.0, 384.0), S = HOOKED_size; float s = max(O.x / S.x, O.y / S.y); vec2 u = (BGUV - 0.5) * O / s / S + 0.5; vec3 c = vec3(0.0);
          for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) c += HOOKED_tex(u + ((vec2(x, y) + 0.5) / 4.0 - 0.5) / s / S).rgb; return vec4(c / 16.0, 1.0); }


        """.Replace("BGUV", "HOOKED_pos") + Gauss("BGA", "BGB", "1.0, 0.0") + Gauss("BGB", "BGC", "0.0, 1.0") + Last(true) + Last(false);
    static string Last(bool blur) => $$"""
        //!HOOK MAIN
        //!DESC tall framing
        //!BIND HOOKED
        {{(blur ? "//!BIND BGC\n//!WHEN blur 0.5 >" : "//!WHEN blur 0.5 <")}}
        //!WIDTH 1080
        //!HEIGHT 1920
        float bx(vec2 p, vec4 r) { vec2 q = max(r.xy - p, p - r.zw); return max(q.x, q.y); }
        vec3 cubic(vec2 u) { vec2 sz = HOOKED_size, p = u * sz, c = floor(p - 0.5) + 0.5, f = p - c; vec2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f)), w1 = 1.0 + f * f * (-2.5 + 1.5 * f), w2 = f * (0.5 + f * (2.0 - 1.5 * f)), w3 = f * f * (-0.5 + 0.5 * f), w12 = w1 + w2; vec2 a = (c - 1.0) / sz, b = (c + w2 / w12) / sz, d = (c + 2.0) / sz; vec3 r = vec3(0.0);
          r += HOOKED_tex(vec2(a.x, a.y)).rgb * w0.x * w0.y; r += HOOKED_tex(vec2(b.x, a.y)).rgb * w12.x * w0.y; r += HOOKED_tex(vec2(d.x, a.y)).rgb * w3.x * w0.y; r += HOOKED_tex(vec2(a.x, b.y)).rgb * w0.x * w12.y; r += HOOKED_tex(b).rgb * w12.x * w12.y; r += HOOKED_tex(vec2(d.x, b.y)).rgb * w3.x * w12.y;
          r += HOOKED_tex(vec2(a.x, d.y)).rgb * w0.x * w3.y; r += HOOKED_tex(vec2(b.x, d.y)).rgb * w12.x * w3.y; r += HOOKED_tex(d).rgb * w3.x * w3.y; return clamp(r, 0.0, 1.0); }
        vec3 pic(vec2 u, float r) { if (r <= 1.05) return cubic(u); int n = int(clamp(ceil(r), 2.0, 6.0)); vec3 s = vec3(0.0); for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) s += HOOKED_tex(u + ((vec2(x, y) + 0.5) / float(n) - 0.5) * r / HOOKED_size).rgb; return s / float(n * n); }
        vec3 shade(vec3 c, vec2 p) { float safe = bx(p, vec4(60.0, 130.0, 940.0, 1520.0)); if (safe > 0.0) c *= 0.5; c = mix(c, vec3(0.44, 0.83, 0.95), clamp(3.0 - abs(safe), 0.0, 1.0) * 0.85); float a = 0.0, y = 850.0;
          for (int i = 0; i < 5; i++) { y = i == 0 ? 850.0 : i == 1 ? 1010.0 : i == 2 ? 1160.0 : i == 3 ? 1310.0 : 1450.0; a = max(a, clamp(44.5 - length(p - vec2(1008.0, y)), 0.0, 1.0) * 0.7); }
          a = max(a, clamp(0.5 - bx(p, vec4(60.0, 1580.0, 420.0, 1612.0)), 0.0, 1.0) * 0.7); a = max(a, clamp(0.5 - bx(p, vec4(60.0, 1640.0, 800.0, 1666.0)), 0.0, 1.0) * 0.55); a = max(a, clamp(0.5 - bx(p, vec4(60.0, 1690.0, 660.0, 1716.0)), 0.0, 1.0) * 0.55); return mix(c, vec3(1.0), a); }
        vec4 hook() { vec2 O = vec2(1080.0, 1920.0), S = HOOKED_size, uv = HOOKED_pos; float fit = min(O.x / S.x, O.y / S.y), cov = max(O.x / S.x, O.y / S.y), s = mix(fit, cov, fill); vec2 vis = min(S, O / s), f = vis * s, at = vec2((O.x - f.x) * 0.5, (O.y - f.y) * vy), p = uv * O - at;
          vec3 b = vec3(0.0); {{(blur ? "b = BGC_tex(uv).rgb; float l = dot(b, vec3(0.2126, 0.7152, 0.0722)); b = clamp(mix(vec3(l), b, 1.1) - 0.07, 0.0, 1.0);" : "")}}
          vec2 e = min(p, f - p) + 0.5; float m = clamp(min(e.x, e.y), 0.0, 1.0); vec2 org = vec2((S.x - vis.x) * pan, (S.y - vis.y) * 0.5); vec3 c = m > 0.0 ? mix(b, pic((org + p / s) / S, 1.0 / s), m) : b; if (guide > 0.5) c = shade(c, uv * O); return vec4(c, 1.0); }


        """;
}
