using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace NekNotch;

public enum LyricAnimation
{
    None, Fade, SlideUp, SlideDown, SlideLeft, SlideRight, Zoom, Pop, Flip, Blur,
    Typewriter, Wave, LetterDrop, Karaoke, Rainbow, Glow,
    // Added later. Keep new ones at the end so saved settings still point at the same effect.
    Bounce, Shake, Pulse, Swing, Shimmer, Neon, Glitch
}

/// <summary>Plays the chosen entrance effect on a lyric line.</summary>
public static class LyricAnimator
{
    static readonly Color Unsung = Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF);

    public static string Label(LyricAnimation a) => a switch
    {
        LyricAnimation.SlideUp => "Slide up",
        LyricAnimation.SlideDown => "Slide down",
        LyricAnimation.SlideLeft => "Slide left",
        LyricAnimation.SlideRight => "Slide right",
        LyricAnimation.Zoom => "Zoom in",
        LyricAnimation.Blur => "Blur to sharp",
        LyricAnimation.LetterDrop => "Letter drop",
        LyricAnimation.Karaoke => "Karaoke fill",
        LyricAnimation.Bounce => "Bounce in",
        LyricAnimation.Shake => "Shake",
        LyricAnimation.Pulse => "Pulse",
        LyricAnimation.Swing => "Swing",
        LyricAnimation.Shimmer => "Shimmer sweep",
        LyricAnimation.Neon => "Neon flicker",
        LyricAnimation.Glitch => "Glitch",
        _ => a.ToString()
    };

    /// <summary>Colour used for plain lyric text (set from the user's settings).</summary>
    public static Brush LyricBrush { get; set; } = Brushes.White;

    // ---- Animation colours (set from the user's settings by SetColors) ----
    public static Color KaraokeColor { get; set; } = Color.FromRgb(0x1E, 0xD7, 0x60);
    public static Color GlowColor { get; set; } = Color.FromRgb(0x4F, 0xD8, 0xFF);
    public static Color ShimmerColor { get; set; } = Colors.White;
    public static Color NeonColor { get; set; } = Color.FromRgb(0xFF, 0x2B, 0xD6);
    public static Color[] RainbowColors { get; set; } = ParsePalette(AppSettings.DefaultRainbow);

    public static void SetColors(AppSettings s)
    {
        KaraokeColor = Parse(s.KaraokeColor, KaraokeColor);
        GlowColor = Parse(s.GlowColor, GlowColor);
        ShimmerColor = Parse(s.ShimmerColor, ShimmerColor);
        NeonColor = Parse(s.NeonColor, NeonColor);
        RainbowColors = ParsePalette(s.RainbowColors);
    }

    static Color Parse(string? hex, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex ?? ""); }
        catch { return fallback; }
    }

    static Color[] ParsePalette(string? s)
    {
        if (!AppSettings.IsPalette(s)) s = AppSettings.DefaultRainbow;
        return s!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                 .Select(h => Parse(h, Colors.White)).ToArray();
    }

    static Color LyricColor() => LyricBrush is SolidColorBrush b ? b.Color : Colors.White;

    static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Removes any running effect and shows plain text in the lyric colour.</summary>
    public static void SetPlain(TextBlock tb, string text)
    {
        tb.BeginAnimation(UIElement.OpacityProperty, null);
        tb.Opacity = 1;
        tb.RenderTransform = Transform.Identity;
        tb.Effect = null;
        tb.TextEffects = null;
        tb.Foreground = LyricBrush;
        tb.Text = text;
    }

    public static void Show(TextBlock tb, string text, LyricAnimation style)
    {
        SetPlain(tb, text);
        tb.RenderTransformOrigin = new Point(0.5, 0.5);

        switch (style)
        {
            case LyricAnimation.Fade:
                FadeIn(tb, 450);
                break;
            case LyricAnimation.SlideUp:
                Slide(tb, 0, 18);
                break;
            case LyricAnimation.SlideDown:
                Slide(tb, 0, -18);
                break;
            case LyricAnimation.SlideLeft:
                Slide(tb, 60, 0);
                break;
            case LyricAnimation.SlideRight:
                Slide(tb, -60, 0);
                break;
            case LyricAnimation.Zoom:
                Scale(tb, 0.5, 0.5, new CubicEase(), 350);
                break;
            case LyricAnimation.Pop:
                Scale(tb, 0.6, 0.6, new BackEase { Amplitude = 0.9 }, 450);
                break;
            case LyricAnimation.Flip:
                Scale(tb, 1, 0, new BackEase { Amplitude = 0.4 }, 450);
                break;
            case LyricAnimation.Blur:
                var blur = new BlurEffect { Radius = 0 };
                tb.Effect = blur;
                blur.BeginAnimation(BlurEffect.RadiusProperty, Tween(14, 0, 500, new CubicEase()));
                FadeIn(tb, 350);
                break;
            case LyricAnimation.Typewriter:
                Typewriter(tb);
                break;
            case LyricAnimation.Wave:
                PerLetter(tb, 0, -6, new SineEase { EasingMode = EasingMode.EaseInOut }, true);
                break;
            case LyricAnimation.LetterDrop:
                PerLetter(tb, -22, 0, new BounceEase { Bounces = 2, Bounciness = 3 }, false);
                break;
            case LyricAnimation.Karaoke:
                tb.Foreground = KaraokeBrush();
                break;
            case LyricAnimation.Rainbow:
                Rainbow(tb);
                FadeIn(tb, 300);
                break;
            case LyricAnimation.Glow:
                var glow = new DropShadowEffect { Color = GlowColor, ShadowDepth = 0, BlurRadius = 4 };
                tb.Effect = glow;
                glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty,
                    new DoubleAnimation(4, 18, TimeSpan.FromMilliseconds(700))
                    { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                FadeIn(tb, 300);
                break;
            case LyricAnimation.Bounce:
            {
                var t = new TranslateTransform();
                tb.RenderTransform = t;
                t.BeginAnimation(TranslateTransform.YProperty,
                    Tween(26, 0, 650, new BounceEase { Bounces = 3, Bounciness = 2.5 }));
                FadeIn(tb, 200);
                break;
            }
            case LyricAnimation.Shake:
            {
                var t = new TranslateTransform();
                tb.RenderTransform = t;
                Keys(t, TranslateTransform.XProperty,
                    (0, 0), (50, -9), (110, 9), (170, -7), (230, 7), (290, -4), (350, 4), (420, 0));
                FadeIn(tb, 150);
                break;
            }
            case LyricAnimation.Pulse:
            {
                var t = new ScaleTransform(1, 1);
                tb.RenderTransform = t;
                var pulse = new DoubleAnimation(1, 1.07, TimeSpan.FromMilliseconds(650))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                t.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
                t.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                FadeIn(tb, 250);
                break;
            }
            case LyricAnimation.Swing:
            {
                var r = new RotateTransform();
                tb.RenderTransform = r;
                r.BeginAnimation(RotateTransform.AngleProperty,
                    Tween(-14, 0, 800, new ElasticEase { Oscillations = 2, Springiness = 5 }));
                FadeIn(tb, 250);
                break;
            }
            case LyricAnimation.Shimmer:
                Shimmer(tb);
                FadeIn(tb, 250);
                break;
            case LyricAnimation.Neon:
                Neon(tb);
                break;
            case LyricAnimation.Glitch:
                Glitch(tb);
                break;
        }
    }

    /// <summary>Moves the karaoke fill to <paramref name="progress"/> (0..1) over the given time.</summary>
    public static void SetKaraokeProgress(TextBlock tb, double progress, int ms)
    {
        if (tb.Foreground is not LinearGradientBrush b || b.IsFrozen || b.GradientStops.Count != 2) return;
        foreach (var stop in b.GradientStops)
            stop.BeginAnimation(GradientStop.OffsetProperty,
                new DoubleAnimation(Math.Clamp(progress, 0, 1), TimeSpan.FromMilliseconds(ms)));
    }

    static LinearGradientBrush KaraokeBrush()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        b.GradientStops.Add(new GradientStop(KaraokeColor, 0));
        b.GradientStops.Add(new GradientStop(Unsung, 0));
        return b;
    }

    static DoubleAnimation Tween(double from, double to, int ms, IEasingFunction ease) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };

    static void Keys(IAnimatable target, DependencyProperty dp, params (int ms, double v)[] frames)
    {
        var a = new DoubleAnimationUsingKeyFrames();
        foreach (var (ms, v) in frames)
            a.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        target.BeginAnimation(dp, a);
    }

    static void FadeIn(TextBlock tb, int ms) =>
        tb.BeginAnimation(UIElement.OpacityProperty, Tween(0, 1, ms, new SineEase()));

    static void Slide(TextBlock tb, double x, double y)
    {
        var t = new TranslateTransform();
        tb.RenderTransform = t;
        t.BeginAnimation(TranslateTransform.XProperty, Tween(x, 0, 380, new CubicEase()));
        t.BeginAnimation(TranslateTransform.YProperty, Tween(y, 0, 380, new CubicEase()));
        FadeIn(tb, 300);
    }

    static void Scale(TextBlock tb, double fromX, double fromY, IEasingFunction ease, int ms)
    {
        var t = new ScaleTransform();
        tb.RenderTransform = t;
        t.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(fromX, 1, ms, ease));
        t.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(fromY, 1, ms, ease));
        FadeIn(tb, 250);
    }

    static void Typewriter(TextBlock tb)
    {
        int length = tb.Text.Length;
        if (length == 0) return;
        // Everything from PositionStart onward is invisible; moving it reveals the line.
        var hidden = new TextEffect { PositionStart = 0, PositionCount = 10000, Foreground = Brushes.Transparent };
        tb.TextEffects = new TextEffectCollection { hidden };
        hidden.BeginAnimation(TextEffect.PositionStartProperty,
            new Int32Animation(0, length, TimeSpan.FromMilliseconds(Math.Min(length * 40, 1200))));
    }

    static void PerLetter(TextBlock tb, double from, double to, IEasingFunction ease, bool reverse)
    {
        var effects = new TextEffectCollection();
        var moves = new List<TranslateTransform>();
        var letters = StringInfo.GetTextElementEnumerator(tb.Text);
        while (letters.MoveNext())
        {
            var move = new TranslateTransform(0, from);
            moves.Add(move);
            effects.Add(new TextEffect
            {
                PositionStart = letters.ElementIndex,
                PositionCount = letters.GetTextElement().Length,
                Transform = move
            });
        }
        tb.TextEffects = effects;
        double step = Math.Min(35, 800.0 / Math.Max(1, moves.Count));
        for (int i = 0; i < moves.Count; i++)
        {
            var a = Tween(from, to, reverse ? 220 : 450, ease);
            a.AutoReverse = reverse;
            a.BeginTime = TimeSpan.FromMilliseconds(i * step);
            moves[i].BeginAnimation(TranslateTransform.YProperty, a);
        }
        if (!reverse) FadeIn(tb, 250);
    }

    static void Rainbow(TextBlock tb)
    {
        var shift = new TranslateTransform();
        var b = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
            SpreadMethod = GradientSpreadMethod.Repeat, RelativeTransform = shift
        };
        // Repeat the first colour at the end so the loop has no visible seam.
        var colors = RainbowColors.Append(RainbowColors[0]).ToArray();
        for (int i = 0; i < colors.Length; i++)
            b.GradientStops.Add(new GradientStop(colors[i], i / (double)(colors.Length - 1)));
        tb.Foreground = b;
        shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromSeconds(3)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    /// <summary>A bright band sweeps across the lyric colour over and over.</summary>
    static void Shimmer(TextBlock tb)
    {
        var baseColor = LyricColor();
        var shift = new TranslateTransform();
        var b = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), RelativeTransform = shift
        };
        b.GradientStops.Add(new GradientStop(baseColor, 0));
        b.GradientStops.Add(new GradientStop(baseColor, 0.35));
        b.GradientStops.Add(new GradientStop(ShimmerColor, 0.5));
        b.GradientStops.Add(new GradientStop(baseColor, 0.65));
        b.GradientStops.Add(new GradientStop(baseColor, 1));
        tb.Foreground = b;
        shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-1.2, 1.2, TimeSpan.FromMilliseconds(2200))
            { RepeatBehavior = RepeatBehavior.Forever });
    }

    /// <summary>Tinted text with a flickering neon glow.</summary>
    static void Neon(TextBlock tb)
    {
        tb.Foreground = new SolidColorBrush(Blend(NeonColor, Colors.White, 0.55));
        var fx = new DropShadowEffect { Color = NeonColor, ShadowDepth = 0, BlurRadius = 12 };
        tb.Effect = fx;
        var flicker = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        foreach (var (ms, v) in new[] { (0, 10.0), (180, 16.0), (260, 7.0), (420, 18.0), (900, 12.0), (1400, 10.0) })
            flicker.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        fx.BeginAnimation(DropShadowEffect.BlurRadiusProperty, flicker);
        FadeIn(tb, 300);
    }

    /// <summary>Quick horizontal jitter with a colour flash that settles back to the lyric colour.</summary>
    static void Glitch(TextBlock tb)
    {
        var t = new TranslateTransform();
        tb.RenderTransform = t;
        Keys(t, TranslateTransform.XProperty,
            (0, -9), (50, 8), (100, -6), (150, 5), (200, -3), (250, 2), (300, 0));

        var brush = new SolidColorBrush(NeonColor);
        tb.Foreground = brush;
        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(NeonColor, LyricColor(), TimeSpan.FromMilliseconds(450)));

        var fx = new DropShadowEffect { Color = NeonColor, ShadowDepth = 0, BlurRadius = 10 };
        tb.Effect = fx;
        fx.BeginAnimation(DropShadowEffect.OpacityProperty, Tween(1, 0, 450, new SineEase()));
    }
}
