using System.IO;
using System.Text.Json.Serialization;

namespace Snapback;

/// <summary>How the picture travels from one crop key to the next.</summary>
public enum Ease { Smooth, Linear, Fast, Slow, Hold }

/// <summary>What part of the picture is showing: centre and size as fractions of the frame, plus rotation in degrees.</summary>
public readonly record struct CropBox(double X, double Y, double W, double H, double Angle)
{
    public static readonly CropBox Full = new(0.5, 0.5, 1, 1, 0);
    public bool IsFull => Math.Abs(X - 0.5) < 1e-5 && Math.Abs(Y - 0.5) < 1e-5 && Math.Abs(W - 1) < 1e-5 && Math.Abs(H - 1) < 1e-5 && Math.Abs(Angle) < 1e-4;
}

/// <summary>A setting pinned to one moment, and how things move from there to the next key.</summary>
public abstract class Pin
{
    public double T { get; set; }
    public Ease Ease { get; set; }
    public abstract bool Same(Pin o);
    /// <summary>The keys on either side of a time, and how far along it is between them.</summary>
    public static (int a, int b, double f) Find<K>(List<K> k, double t) where K : Pin
    {
        int i = k.FindLastIndex(x => x.T <= t + 1e-6); if (i < 0) return (0, 0, 0); if (i == k.Count - 1) return (i, i, 0); double f = Math.Clamp((t - k[i].T) / Math.Max(1e-9, k[i + 1].T - k[i].T), 0, 1);
        return (i, i + 1, k[i].Ease switch { Ease.Smooth => f * f * (3 - 2 * f), Ease.Fast => 1 - Math.Pow(1 - f, 3), Ease.Slow => f * f * f, Ease.Hold => 0, _ => f });
    }
}
public sealed class CropKey : Pin
{
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.5;
    public double W { get; set; } = 1;
    public double H { get; set; } = 1;
    public double Angle { get; set; }
    public override bool Same(Pin o) => o is CropKey k && k.Box == Box;
    [JsonIgnore] public CropBox Box { get => new(X, Y, W, H, Angle); set { X = value.X; Y = value.Y; W = value.W; H = value.H; Angle = value.Angle; } }
    public CropKey Copy() => (CropKey)MemberwiseClone();

    public static CropBox At(List<CropKey> k, double t)
    {
        if (k.Count == 0) return CropBox.Full; var (i, j, f) = Pin.Find(k, t); var a = k[i]; var b = k[j]; if (i == j) return a.Box;
        double L(double p, double q) => p + (q - p) * f; return new(L(a.X, b.X), L(a.Y, b.Y), L(a.W, b.W), L(a.H, b.H), L(a.Angle, b.Angle));
    }
    public static string Name(Ease e) => e switch { Ease.Smooth => "Smooth", Ease.Linear => "Linear", Ease.Fast => "Fast start", Ease.Slow => "Slow start", _ => "Hold (jump cut)" };
}

/// <summary>An effect on a clip or on the whole timeline.</summary>
public sealed class Fx
{
    public string Type { get; set; } = "";
    public bool On { get; set; } = true;
    public double A { get; set; }
    public double B { get; set; }
    /// <summary>When there are any, these take over from A and B. On a clip the times are in the source file, like crop keys; on the whole video they are timeline times.</summary>
    public List<FxKey> Keys { get; set; } = [];
    public Fx Copy() { var f = (Fx)MemberwiseClone(); f.Keys = Keys.Select(k => k.Copy()).ToList(); return f; }
    public (double a, double b) At(double t) { if (Keys.Count == 0) return (A, B); var (i, j, f) = Pin.Find(Keys, t); var p = Keys[i]; var q = Keys[j]; return (p.A + (q.A - p.A) * f, p.B + (q.B - p.B) * f); }
}
/// <summary>An effect's settings pinned to one moment.</summary>
public sealed class FxKey : Pin
{
    public double A { get; set; }
    public double B { get; set; }
    public FxKey Copy() => (FxKey)MemberwiseClone(); public override bool Same(Pin o) => o is FxKey k && k.A == A && k.B == B;
}
public sealed record FxParam(string Label, double Min, double Max, double Def, Func<double, string> Fmt);
public sealed record FxDef(string Id, int Code, string Name, string Icon, string From, string To, FxParam A, FxParam? B = null)
{
    static string Pc(double v) => $"{v * 100:0}%"; static string Sg(double v) => $"{v:+0.0;-0.0;0}"; static string SPc(double v) => $"{v * 100:+0;-0;0}%"; static string Dg(double v) => $"{v:0}°"; static string Px(double v) => $"{v:0.#}";
    public static readonly FxDef[] All =
    [
        new("exposure", 1, "Exposure", "\uE706", "#FFC24B", "#F0643B", new("Stops", -3, 3, 0.5, Sg)),
        new("contrast", 2, "Contrast", "\uE793", "#8E9BB8", "#3B4663", new("Amount", -1, 1, 0.2, SPc)),
        new("saturation", 3, "Saturation", "\uE790", "#FF6FA8", "#8A3DE8", new("Amount", 0, 2.5, 1.3, Pc)),
        new("warmth", 4, "Warmth", "\uE9CA", "#FF9F4B", "#2B8BF0", new("Cool / warm", -1, 1, 0.3, SPc)),
        new("bw", 5, "Black & white", "\uE7F4", "#D8DCE6", "#4A5268", new("Amount", 0, 1, 1, Pc)),
        new("gaussian", 20, "Gaussian blur", "\uEB42", "#5BD0F5", "#3568E0", new("Strength", 0, 100, 12, Px)),
        new("fastblur", 21, "Fast blur", "\uE945", "#6FE3C1", "#1D8FA8", new("Strength", 0, 100, 15, Px)),
        new("motion", 6, "Motion blur", "\uEBE7", "#7CB8FF", "#4A4FE0", new("Length", 0, 1, 0.25, Pc), new("Direction", 0, 180, 0, Dg)),
        new("zoomblur", 7, "Zoom blur", "\uE71E", "#B48CFF", "#5A35D0", new("Strength", 0, 1, 0.3, Pc)),
        new("sharpen", 8, "Sharpen", "\uE76E", "#7FF0B0", "#1C9C6C", new("Amount", 0, 3, 0.8, Pc)),
        new("glow", 22, "Glow", "\uE781", "#FFE27A", "#F08A2B", new("Strength", 0, 2, 0.6, Pc), new("Spread", 2, 80, 25, Px)),
        new("vignette", 9, "Vignette", "\uEA3A", "#5F6B8A", "#141A2C", new("Darkness", 0, 1, 0.5, Pc), new("Size", 0, 1, 0.5, Pc)),
        new("rgb", 10, "RGB split", "\uE81E", "#25D9E8", "#F0336B", new("Distance", 0, 40, 6, Px), new("Direction", 0, 180, 0, Dg)),
        new("pixelate", 11, "Pixelate", "\uE80A", "#FF8F70", "#C2338A", new("Block size", 2, 80, 16, Px)),
        new("grain", 12, "Film grain", "\uE9F5", "#C9B79A", "#6B5A45", new("Amount", 0, 1, 0.3, Pc)),
        new("shake", 13, "Camera shake", "\uE877", "#FF6F6F", "#A8234A", new("Amount", 0, 1, 0.3, Pc), new("Speed", 0.5, 15, 7, Px)),
        new("invert", 14, "Invert", "\uE746", "#E8EAED", "#2B3350", new("Amount", 0, 1, 1, Pc)),
    ];
    public static FxDef? Of(string id) => All.FirstOrDefault(d => d.Id == id);
    public Fx New() => new() { Type = Id, A = A.Def, B = B?.Def ?? 0 };
}

/// <summary>A way of getting from one clip to the next. Lives on the later clip and lasts as long as the two overlap.</summary>
public sealed record Trans(string Id, int Code, double Dx, double Dy, string Name, string Icon, string From, string To, double Length, string Sound)
{
    public static readonly Trans[] All =
    [
        new("fade", 0, 0, 0, "Crossfade", "\uE81E", "#7FA8FF", "#3A55D0", 0.5, ""),
        new("fastfade", 0, 0, 0, "Fast fade", "\uE945", "#6FD8FF", "#2B7DE0", 0.15, ""),
        new("black", 1, 0, 0, "Dip to black", "\uE708", "#5F6B8A", "#141A2C", 0.5, ""),
        new("flash", 2, 0, 0, "Flash", "\uE706", "#FFF0B0", "#F0A03B", 0.5, "hit"),
        new("whipleft", 3, 1, 0, "Whip left", "\uE72B", "#FF8A5B", "#E0336B", 0.5, "whoosh"),
        new("whipright", 3, -1, 0, "Whip right", "\uE72A", "#FF8A5B", "#E0336B", 0.5, "whoosh"),
        new("whipup", 3, 0, 1, "Whip up", "\uE74A", "#FF8A5B", "#E0336B", 0.5, "whoosh"),
        new("whipdown", 3, 0, -1, "Whip down", "\uE74B", "#FF8A5B", "#E0336B", 0.5, "whoosh"),
        new("flip", 11, 0, 0, "Quick flip", "\uE7AD", "#C77DFF", "#6A3DE8", 0.5, "flip"),
        new("spin", 12, 0, 0, "Spin", "\uE72C", "#C77DFF", "#6A3DE8", 0.5, "deep"),
        new("zoom", 13, 0, 0, "Zoom punch", "\uE8A3", "#C77DFF", "#6A3DE8", 0.5, "deep"),
        new("glitch", 15, 0, 0, "Glitch", "\uE9F5", "#25D9E8", "#F0336B", 0.5, "glitch"),
        new("filmroll", 17, 0, 1, "Film roll", "\uE8B2", "#6FE3C1", "#1D8FA8", 0.5, "flip"),
        new("pageroll", 10, 0, 0, "Page roll", "\uE7C3", "#6FE3C1", "#1D8FA8", 0.5, "soft"),
        new("push", 4, 1, 0, "Push", "\uE8AB", "#6FE3C1", "#1D8FA8", 0.5, ""),
        new("slide", 5, 1, 0, "Slide over", "\uE8A0", "#6FE3C1", "#1D8FA8", 0.5, ""),
        new("wipe", 6, 1, 0, "Wipe", "\uE76B", "#8FE388", "#2C9C5C", 0.5, ""),
        new("barn", 7, 0, 0, "Barn doors", "\uE78B", "#8FE388", "#2C9C5C", 0.5, ""),
        new("clock", 8, 0, 0, "Clock wipe", "\uE823", "#8FE388", "#2C9C5C", 0.5, ""),
        new("iris", 9, 0, 0, "Iris", "\uEA3A", "#8FE388", "#2C9C5C", 0.5, ""),
        new("blinds", 14, 0, 0, "Blinds", "\uE8FD", "#8FE388", "#2C9C5C", 0.5, ""),
        new("blurfade", 16, 0, 0, "Blur dissolve", "\uEB42", "#7FA8FF", "#3A55D0", 0.5, ""),
    ];
    public static Trans Of(string? id) => All.FirstOrDefault(d => d.Id == id) ?? All[0];
}

/// <summary>Transition sounds, made from scratch so there is nothing to license and they always fit the length.</summary>
public static class Sfx
{
    const int R = 48000;
    public static double LengthFor(string kind, double overlap) => kind switch { "hit" => 0.6, "glitch" => Math.Max(0.3, overlap), _ => Math.Clamp(overlap * 1.7, 0.4, 1.8) };
    /// <summary>Where the loudest moment falls, so it can be lined up with the middle of the transition.</summary>
    public static double Peak(string kind, double len) => kind switch { "hit" => 0.02, "glitch" => len * 0.5, _ => len * 0.45 };
    public static string File(string kind, double overlap, double pan)
    {
        double len = Math.Round(LengthFor(kind, overlap), 2); var f = Path.Combine(Paths.Dir("cache"), $"sfx2_{kind}_{(int)(len * 100)}_{(int)(pan * 10)}.wav"); if (System.IO.File.Exists(f)) return f;
        var s = Make(kind, len, pan); var tmp = f + "." + Guid.NewGuid().ToString("N")[..6]; Write(tmp, s); try { System.IO.File.Move(tmp, f, true); } catch { } return f;
    }
    static float[] Make(string kind, double len, double pan)
    {
        int n = (int)(len * R); var o = new float[n * 2]; var rnd = new Random(7); double lo = 0, band = 0, lo2 = 0, band2 = 0, ph = 0, peak = Peak(kind, len) / len; double hold = 0, burst = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / n, w = rnd.NextDouble() * 2 - 1, v, d = t < peak ? t / peak : (1 - t) / (1 - peak), env = Math.Pow(Math.Sin(Math.Clamp(d, 0, 1) * Math.PI / 2), 3);
            switch (kind)
            {
                case "hit": { double q = i / (double)R; ph += (50 + 90 * Math.Exp(-q * 22)) / R; v = Math.Sin(ph * 2 * Math.PI) * Math.Exp(-q * 9) * 0.9 + w * Math.Exp(-q * 38) * 0.35; break; }
                case "glitch": { if (i % 1400 == 0) { hold = rnd.NextDouble() * 2 - 1; burst = rnd.NextDouble() < 0.6 ? 1 : 0; } ph += (180 + 900 * Math.Abs(hold)) / R; v = burst * (Math.Sign(Math.Sin(ph * 2 * Math.PI)) * 0.25 + w * 0.3) * Math.Min(1, 6 * Math.Min(t, 1 - t)); break; }
                default:
                    {   // A band of noise that sweeps up and back down: the sound of something rushing past.
                        double top = kind == "deep" ? 1300 : kind == "soft" ? 2600 : 3600, bottom = kind == "deep" ? 90 : 260; if (kind == "flip") env = Math.Max(Math.Exp(-Math.Pow((t - 0.3) / 0.11, 2)) * 0.75, Math.Exp(-Math.Pow((t - 0.5) / 0.13, 2)));
                        double fc = bottom * Math.Pow(top / bottom, env), k = 2 * Math.Sin(Math.PI * Math.Min(fc, 9000) / R), dq = 0.75; lo += k * band; double hi = w - lo - dq * band; band += k * hi; double k2 = k * 0.45; lo2 += k2 * band2; double hi2 = w - lo2 - dq * band2; band2 += k2 * hi2;
                        v = (band * 0.8 + band2 * 0.9) * env * (kind == "soft" ? 0.55 : 1); break;
                    }
            }
            double side = pan * (t * 2 - 1) * 0.8; o[i * 2] = (float)(v * Math.Sqrt((1 - side) / 2)); o[i * 2 + 1] = (float)(v * Math.Sqrt((1 + side) / 2));
        }
        float m = 1e-6f; foreach (var x in o) m = Math.Max(m, Math.Abs(x)); float g = (kind == "soft" ? 0.4f : 0.7f) / m; for (int i = 0; i < o.Length; i++) o[i] *= g; return o;
    }
    static void Write(string f, float[] s)
    {
        using var w = new BinaryWriter(System.IO.File.Create(f)); int bytes = s.Length * 2; w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(R); w.Write(R * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(bytes); foreach (var x in s) w.Write((short)(Math.Clamp(x, -1, 1) * 32767));
    }
}

// ------------------------------------------------------------------ one moment of the timeline
public readonly record struct FxV(int Code, float A, float B);
/// <param name="Clip">index in Project.Clips</param>
public sealed record Layer(int Clip, double Local, int W, int H, CropBox Box, FxV[] Fx, double Pan, double Show = 1);

/// <summary>Everything needed to draw the timeline at one instant. The preview and the renderer both draw from this, so they match.</summary>
public sealed class Scene
{
    public int W, H; public Layer? A, B; public int Trans; public float Dx, Dy, Prog; public CropBox Over = CropBox.Full; public FxV[] Fx = []; public double Time;
    public bool Vertical; public double Fill, VY, BlurAmount; public bool Blur, Guide;
    /// <summary>The crop box being edited on screen, if any: on one clip, or on the whole video.</summary>
    public CropBox? Edit; public bool EditClip; public int DeckA = -1, DeckB = -1;
    /// <summary>The same moment without effects, shown beside the result. While cropping, Raw asks for that in the crop frame.</summary>
    public Scene? Before; public bool Raw; /// <summary>The closer look on screen: size against the normal fit, and how far it is moved.</summary>
    public (double z, double x, double y) Look = (1, 0, 0);
    /// <summary>This moment without its effects, and without its crop too if asked. Or only one clip's own.</summary>
    public Scene Plain(bool crop, int only = -1)
    {
        var s = (Scene)MemberwiseClone(); s.Before = null; Layer? L(Layer? l) => l is null || only >= 0 && l.Clip != only ? l : l with { Fx = [], Box = crop ? CropBox.Full : l.Box }; s.A = L(A); s.B = L(B); if (only < 0) { s.Fx = []; if (crop) s.Over = CropBox.Full; } return s;
    }
    public (int w, int h) Out => Vertical ? (1080, 1920) : (W, H);

    static FxV[] V(List<Fx> l, double t) => l.Count == 0 ? [] : l.Where(f => f.On && FxDef.Of(f.Type) is not null).Select(f => { var (a, b) = f.At(t); return new FxV(FxDef.Of(f.Type)!.Code, (float)a, (float)b); }).ToArray();
    static Layer? Lay(Project p, int i, double local) { var c = p.Clips[i]; return c.Gap || c.W == 0 ? null : new Layer(i, local, c.W, c.H, p.NoCrop ? CropBox.Full : c.BoxAt(local), p.NoFx ? [] : V(c.Fx, c.KeyTime(local)), c.Pan, c.ShowAt(local) * Math.Clamp(p.VideoOpacity, 0, 1)); }

    public static Scene At(Project p, double t, bool vertical, (int w, int h) size)
    {
        var s = new Scene { W = size.w, H = size.h, Time = t, Vertical = vertical, Fill = p.VFill, VY = p.VY, Blur = p.VBlur, BlurAmount = p.VBlurAmount, Over = p.NoCrop ? CropBox.Full : CropKey.At(p.Crop, t), Fx = p.NoFx ? [] : V(p.Fx, t) }; if (p.Clips.Count == 0) return s;
        double start = 0; int i = 0; for (; i < p.Clips.Count; i++) { if (i > 0) start += p.Clips[i - 1].Length - p.Clips[i].Over; if (t < start + p.Clips[i].Length - 1e-6) break; }
        if (i >= p.Clips.Count) { if (p.PastVideo(t)) return s; i = p.Clips.Count - 1; }
        var a = p.Clips[i]; s.A = Lay(p, i, Math.Clamp(t - start, 0, a.Length));
        if (i + 1 < p.Clips.Count && p.Clips[i + 1] is { Over: > 0 } b)
        {
            double bs = start + a.Length - b.Over; if (t >= bs) { var tr = Snapback.Trans.Of(b.Trans); s.B = Lay(p, i + 1, t - bs); s.Trans = tr.Code; s.Dx = (float)tr.Dx; s.Dy = (float)tr.Dy; s.Prog = (float)Math.Clamp((t - bs) / b.Over, 0, 1); }
        }
        return s;
    }
}
