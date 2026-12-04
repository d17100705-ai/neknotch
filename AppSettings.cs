using System.IO;
using System.Text.Json;

namespace NekNotch;

/// <summary>User preferences, stored in %AppData%\NekNotch\settings.json.</summary>
public class AppSettings
{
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

    public static bool IsHex(string? s) =>
        s != null && System.Text.RegularExpressions.Regex.IsMatch(s, "^#[0-9A-Fa-f]{6}$");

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
