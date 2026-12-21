using System.Net.Http.Headers;
using System.Text.Json;

namespace Kadri.Core.Updates;

public sealed record UpdateInfo(Version Version, string Tag, string Url);

/// <summary>Looks for a newer Kadri on GitHub Releases (PLAN.md 5.10). Only runs when the user asks.</summary>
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
                best = new UpdateInfo(version, tag, release.GetProperty("html_url").GetString() ?? ReleasesPage);
            }
        }

        return best;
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
