using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NekNotch;

public record LyricLine(double Time, string Text);

/// <summary>Fetches time-synced lyrics (LRC format) from https://lrclib.net (free, no API key).</summary>
public static class LyricsService
{
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NekNotch/1.0");
        return c;
    }

    static string E(string s) => Uri.EscapeDataString(s ?? "");

    public static async Task<List<LyricLine>?> GetAsync(
        string title, string artist, string album, double durationSeconds, CancellationToken ct)
    {
        try
        {
            // 1) exact match
            var url = $"https://lrclib.net/api/get?track_name={E(title)}&artist_name={E(artist)}" +
                      $"&album_name={E(album)}&duration={(int)Math.Round(durationSeconds)}";
            using (var r = await Http.GetAsync(url, ct))
            {
                if (r.IsSuccessStatusCode)
                {
                    var lines = ParseDoc(await r.Content.ReadAsStringAsync(ct));
                    if (lines != null) return lines;
                }
            }

            // 2) fuzzy search, pick the result whose duration is closest
            var surl = $"https://lrclib.net/api/search?track_name={E(Clean(title))}&artist_name={E(artist)}";
            using var r2 = await Http.GetAsync(surl, ct);
            if (!r2.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await r2.Content.ReadAsStringAsync(ct));
            string? bestLrc = null;
            double bestDiff = double.MaxValue;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (!el.TryGetProperty("syncedLyrics", out var sl) || sl.ValueKind != JsonValueKind.String) continue;
                var lrc = sl.GetString();
                if (string.IsNullOrWhiteSpace(lrc)) continue;
                double diff = el.TryGetProperty("duration", out var dv) && dv.ValueKind == JsonValueKind.Number
                    ? Math.Abs(dv.GetDouble() - durationSeconds) : 999;
                if (diff < bestDiff) { bestDiff = diff; bestLrc = lrc; }
            }
            return bestLrc == null ? null : Parse(bestLrc);
        }
        catch
        {
            return null;
        }
    }

    static List<LyricLine>? ParseDoc(string json)
    {
        using var d = JsonDocument.Parse(json);
        if (d.RootElement.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String)
        {
            var lrc = s.GetString();
            if (!string.IsNullOrWhiteSpace(lrc)) return Parse(lrc);
        }
        return null;
    }

    static readonly Regex Ts = new(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);

    public static List<LyricLine>? Parse(string lrc)
    {
        var result = new List<LyricLine>();
        foreach (var raw in lrc.Split('\n'))
        {
            var matches = Ts.Matches(raw);
            if (matches.Count == 0) continue;
            var text = Ts.Replace(raw, "").Trim();
            foreach (Match m in matches)
            {
                double t = int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value);
                if (m.Groups[3].Success)
                    t += double.Parse("0." + m.Groups[3].Value, CultureInfo.InvariantCulture);
                result.Add(new LyricLine(t, text));
            }
        }
        result.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result.Count > 0 ? result : null;
    }

    /// <summary>Strips things like "- Remastered 2011" or "(feat. X)" that break matching.</summary>
    static string Clean(string title)
    {
        title = Regex.Replace(title, @"\s*[-–]\s*(Remaster|Live|Mono|Stereo|Radio|Single|Version|\d{4}).*$", "",
            RegexOptions.IgnoreCase);
        title = Regex.Replace(title, @"\s*[\(\[].*?[\)\]]", "");
        return title.Trim();
    }
}
