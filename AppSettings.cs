using System.IO;
using System.Text.Json;

namespace NekNotch;

/// <summary>Animations for the lights under the notch (when not synced to the music).</summary>
public enum LightAnim { Running, Bounce, Breathing, Wave, Sparkle, Rainbow }

/// <summary>User preferences, stored in %AppData%\NekNotch\settings.json.</summary>
public class AppSettings
{
    public const string DefaultRainbow = "#FF6B6B,#FFD93D,#6BFF95,#4FD8FF,#B28DFF";

    public double CompactWidth { get; set; } = 360;
    public double CompactHeight { get; set; } = 54;
    public double ExpandedWidth { get; set; } = 460;
    public double ExpandedHeight { get; set; } = 160;
    public double Scale { get; set; } = 1.0;
    public bool Hidden { get; set; }

    /// <summary>Process names (e.g. "chrome") in which the notch stays hidden while that app is in front.</summary>
    public List<string> HiddenApps { get; set; } = new();

    public LyricAnimation Animation { get; set; } = LyricAnimation.SlideUp;

    /// <summary>Notch background colour as #RRGGBB.</summary>
    public string NotchColor { get; set; } = "#000000";

    /// <summary>Lyric text colour as #RRGGBB.</summary>
    public string LyricColor { get; set; } = "#FFFFFF";

    // ---- Animation colours (used by the animations that paint their own colour) ----

    /// <summary>Karaoke fill colour.</summary>
    public string KaraokeColor { get; set; } = "#1ED760";
    /// <summary>Glow animation colour.</summary>
    public string GlowColor { get; set; } = "#4FD8FF";
    /// <summary>Shimmer highlight colour.</summary>
    public string ShimmerColor { get; set; } = "#FFFFFF";
    /// <summary>Neon and Glitch colour.</summary>
    public string NeonColor { get; set; } = "#FF2BD6";
    /// <summary>Rainbow animation palette: two or more #RRGGBB colours separated by commas.</summary>
    public string RainbowColors { get; set; } = DefaultRainbow;

    // ---- Side lights (soft glow around the notch) ----
    /// <summary>Brightness of the side lights, 0 (off) to 100.</summary>
    public int SideLightIntensity { get; set; } = 70;
    /// <summary>Side light colour as #RRGGBB.</summary>
    public string SideLightColor { get; set; } = "#FF6BB5";
    /// <summary>Animation of the lights when they are not synced to the music.</summary>
    public LightAnim SideLightAnimation { get; set; } = LightAnim.Running;
    /// <summary>True: the lights pulse with the sound being played. False: a slow steady pulse.</summary>
    public bool SideLightSync { get; set; } = true;

    // ---- Info shown when hovering the notch ----
    public bool ShowCpu { get; set; }
    public bool ShowRam { get; set; }
    public bool ShowGpu { get; set; }
    public bool ShowBattery { get; set; }

    // ---- Low battery alert ----
    public bool LowBatteryAlert { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20;

    // ---- Message notifications (Messenger etc.) ----
    public bool MessageAlerts { get; set; } = true;
    /// <summary>True: notifications from every app pop the notch. False: only browsers and chat apps.</summary>
    public bool AllNotifications { get; set; } = true;

    // ---- Updates ----
    public bool AutoCheckUpdates { get; set; } = true;

    public static bool IsHex(string? s) =>
        s != null && System.Text.RegularExpressions.Regex.IsMatch(s, "^#[0-9A-Fa-f]{6}$");

    /// <summary>True if <paramref name="s"/> is two or more comma-separated #RRGGBB colours.</summary>
    public static bool IsPalette(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        var parts = s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts.All(IsHex);
    }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NekNotch", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            s.CompactWidth = Math.Clamp(s.CompactWidth, 240, 700);
            s.CompactHeight = Math.Clamp(s.CompactHeight, 46, 90);
            s.ExpandedWidth = Math.Clamp(s.ExpandedWidth, 360, 800);
            s.ExpandedHeight = Math.Clamp(s.ExpandedHeight, 150, 260);
            s.Scale = Math.Clamp(s.Scale, 0.7, 1.6);
            s.HiddenApps = (s.HiddenApps ?? new()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (!Enum.IsDefined(s.Animation)) s.Animation = LyricAnimation.SlideUp;
            if (!IsHex(s.NotchColor)) s.NotchColor = "#000000";
            if (!IsHex(s.LyricColor)) s.LyricColor = "#FFFFFF";
            if (!IsHex(s.KaraokeColor)) s.KaraokeColor = "#1ED760";
            if (!IsHex(s.GlowColor)) s.GlowColor = "#4FD8FF";
            if (!IsHex(s.SideLightColor)) s.SideLightColor = "#FF6BB5";
            s.SideLightIntensity = Math.Clamp(s.SideLightIntensity, 0, 100);
            if (!Enum.IsDefined(s.SideLightAnimation)) s.SideLightAnimation = LightAnim.Running;
            if (!IsHex(s.ShimmerColor)) s.ShimmerColor = "#FFFFFF";
            if (!IsHex(s.NeonColor)) s.NeonColor = "#FF2BD6";
            if (!IsPalette(s.RainbowColors)) s.RainbowColors = DefaultRainbow;
            s.LowBatteryThreshold = Math.Clamp(s.LowBatteryThreshold, 5, 50);
            return s;
        }
        catch { return new AppSettings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* not critical */ }
    }
}
