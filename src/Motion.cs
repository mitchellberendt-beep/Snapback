using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Snapback;

/// <summary>Short entrance effects. They only change how something is drawn, never its layout, and nothing waits for them.</summary>
public static class Motion
{
    static readonly IEasingFunction Ease = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
    public static DoubleAnimation To(double to, int ms = 150, double? from = null) => new() { To = to, From = from, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = Ease };

    /// <summary>Fade in with a slight bump: never more than a few pixels, whatever is asked for.</summary>
    public static void In(FrameworkElement? e, double dx = 0, double dy = 0, int ms = 150)
    {
        if (e is null || !Settings.Current.Animations) return;
        if (e.RenderTransform is not TranslateTransform t || t.IsFrozen) e.RenderTransform = t = new TranslateTransform();
        var fade = To(1, ms, 0); fade.FillBehavior = FillBehavior.Stop; e.BeginAnimation(UIElement.OpacityProperty, fade);
        void Slide(DependencyProperty p, double from) { if (from == 0) return; from = Math.Clamp(from * 0.3, -3, 3); var a = To(0, ms, from); a.FillBehavior = FillBehavior.Stop; t.BeginAnimation(p, a); }
        Slide(TranslateTransform.XProperty, dx); Slide(TranslateTransform.YProperty, dy);
    }
}
