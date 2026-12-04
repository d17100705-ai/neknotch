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
    Typewriter, Wave, LetterDrop, Karaoke, Rainbow, Glow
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
        _ => a.ToString()
    };

    /// <summary>Colour used for plain lyric text (set from the user's settings).</summary>
    public static Brush LyricBrush { get; set; } = Brushes.White;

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
                var glow = new DropShadowEffect { Color = Color.FromRgb(0x4F, 0xD8, 0xFF), ShadowDepth = 0, BlurRadius = 4 };
                tb.Effect = glow;
                glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty,
                    new DoubleAnimation(4, 18, TimeSpan.FromMilliseconds(700))
                    { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                FadeIn(tb, 300);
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
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0x1E, 0xD7, 0x60), 0));
        b.GradientStops.Add(new GradientStop(Unsung, 0));
        return b;
    }

    static DoubleAnimation Tween(double from, double to, int ms, IEasingFunction ease) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };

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
        string[] colors = { "#FF6B6B", "#FFD93D", "#6BFF95", "#4FD8FF", "#B28DFF", "#FF6B6B" };
        for (int i = 0; i < colors.Length; i++)
            b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]),
                i / (double)(colors.Length - 1)));
        tb.Foreground = b;
        shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromSeconds(3)) { RepeatBehavior = RepeatBehavior.Forever });
    }
}
