using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace NekNotch;

public sealed record UpdateInfo(Version Version, string Tag, string PageUrl, string? AssetName, string? AssetUrl);

/// <summary>
/// Checks the GitHub Releases of the repo for a newer version and downloads its installer.
/// Publish a release whose tag is higher than the installed version (e.g. v1.1.0) and attach the
/// NekNotch-Setup-*.exe installer to it.
/// </summary>
public sealed class UpdateChecker
{
    const string Repo = "d17100705-ai/neknotch";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("NekNotch-Updater");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// <summary>The version of the running app.</summary>
    public static Version Current { get; } = DetectCurrent();

    /// <summary>Reads the installed version from every place it is stored and uses the highest one.</summary>
    static Version DetectCurrent()
    {
        var found = new List<Version>();

        static Version? Clean(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().TrimStart('v', 'V');
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) s = s[..cut];
            return Version.TryParse(s, out var v) ? v : null;
        }

        try { if (Assembly.GetEntryAssembly()?.GetName().Version is Version a) found.Add(a); } catch { }
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var fi = FileVersionInfo.GetVersionInfo(path);
                if (Clean(fi.FileVersion) is Version f) found.Add(f);
                if (Clean(fi.ProductVersion) is Version p) found.Add(p);
            }
        }
        catch { }

        return found.Count > 0 ? found.Max()! : new Version(1, 0, 0);
    }

    public static string Fmt(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";

    static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Set when a newer release exists.</summary>
    public UpdateInfo? Available { get; private set; }

    /// <summary>Human-readable result of the last check.</summary>
    public string Status { get; private set; } = "Not checked yet.";

    static bool TryParse(string tag, out Version v)
    {
        var s = tag.Trim().TrimStart('v', 'V');
        int cut = s.IndexOfAny(new[] { '-', '+' });
        if (cut >= 0) s = s[..cut];
        if (!s.Contains('.')) s += ".0";
        return Version.TryParse(s, out v!);
    }

    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));

            using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", cts.Token);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Available = null;
                Status = "No releases published yet.";
                return null;
            }
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            string page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
            if (page.Length == 0) page = $"https://github.com/{Repo}/releases";

            if (!TryParse(tag, out var latest))
            {
                Available = null;
                Status = $"Couldn't read the release version \"{tag}\".";
                return null;
            }

            string? assetName = null, assetUrl = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var a in assets.EnumerateArray())
                {
                    string n = a.GetProperty("name").GetString() ?? "";
                    if (!n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (assetName == null || n.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                    {
                        assetName = n;
                        assetUrl = a.GetProperty("browser_download_url").GetString();
                    }
                }
            }

            if (Norm(latest) > Norm(Current))
            {
                Available = new UpdateInfo(latest, tag, page, assetName, assetUrl);
                Status = $"Update v{Fmt(latest)} is available (installed v{Fmt(Current)}).";
            }
            else
            {
                Available = null;
                Status = $"You're up to date (installed v{Fmt(Current)}, latest release v{Fmt(latest)}).";
            }
            return Available;
        }
        catch (Exception ex)
        {
            Status = "Couldn't check for updates: " + ex.Message;
            return Available;
        }
    }

    /// <summary>Downloads the installer to a temp folder. Returns its path, or null on failure.</summary>
    public async Task<string?> DownloadAsync(UpdateInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (info.AssetUrl is null || info.AssetName is null) return null;

        // Only ever download from this repo's own release assets over HTTPS.
        if (!Uri.TryCreate(info.AssetUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith($"/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "NekNotch-update");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, Path.GetFileName(info.AssetName));

            using var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? -1;

            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = File.Create(file))
            {
                var buf = new byte[81920];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            return file;
        }
        catch
        {
            return null;
        }
    }
}
