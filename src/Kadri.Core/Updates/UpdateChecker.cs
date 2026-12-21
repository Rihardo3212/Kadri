using System.Net.Http.Headers;
using System.Text.Json;

namespace Kadri.Core.Updates;

/// <summary>A newer release.</summary>
/// <param name="Url">The release page.</param>
/// <param name="DownloadUrl">Its <c>Kadri.exe</c>, or null when the release has none (then only the page can be opened).</param>
/// <param name="ChecksumUrl">Its <c>Kadri.exe.sha256</c>, or null.</param>
public sealed record UpdateInfo(Version Version, string Tag, string Url, string? DownloadUrl = null, string? ChecksumUrl = null)
{
    /// <summary>True when the app can download and install it itself.</summary>
    public bool CanInstall => DownloadUrl is not null && ChecksumUrl is not null;
}

/// <summary>Looks for a newer Kadri on GitHub Releases (PLAN.md 5.10), at start-up (can be turned off) or when asked.</summary>
public static class UpdateChecker
{
    public const string ReleasesPage = "https://github.com/Rihardo3212/Kadri/releases";
    private const string ReleasesApi = "https://api.github.com/repos/Rihardo3212/Kadri/releases?per_page=30";

    /// <summary>The newest release that is newer than <paramref name="current"/>, or null.</summary>
    public static async Task<UpdateInfo?> CheckAsync(HttpClient http, Version current, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Kadri", current.ToString(3)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return FindNewer(json, current);
    }

    internal static UpdateInfo? FindNewer(string releasesJson, Version current)
    {
        using var doc = JsonDocument.Parse(releasesJson);
        UpdateInfo? best = null;
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            {
                continue;
            }

            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (ParseTag(tag) is { } version && version > current && (best is null || version > best.Version))
            {
                best = new UpdateInfo(
                    version,
                    tag,
                    release.GetProperty("html_url").GetString() ?? ReleasesPage,
                    AssetUrl(release, UpdateInstaller.ExeName),
                    AssetUrl(release, UpdateInstaller.ExeName + ".sha256"));
            }
        }

        return best;
    }

    /// <summary>The download link of the asset called <paramref name="name"/>, if it points at this project's releases.</summary>
    private static string? AssetUrl(JsonElement release, string name)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.TryGetProperty("name", out var assetName) && assetName.GetString() == name
                && asset.TryGetProperty("browser_download_url", out var url) && UpdateInstaller.IsTrustedUrl(url.GetString()))
            {
                return url.GetString();
            }
        }

        return null;
    }

    /// <summary>"v0.2.0" → 0.2.0. Anything after a dash ("-beta") is ignored.</summary>
    public static Version? ParseTag(string tag)
    {
        var text = tag.TrimStart('v', 'V').Split('-', '+')[0];
        if (!Version.TryParse(text, out var version))
        {
            return null;
        }

        return new Version(version.Major, version.Minor, Math.Max(version.Build, 0));
    }
}
