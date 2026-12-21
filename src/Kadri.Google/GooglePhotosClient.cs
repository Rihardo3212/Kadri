using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kadri.Google;

/// <summary>One item of a <c>mediaItems:batchCreate</c> answer.</summary>
public sealed record BatchItemResult(string UploadToken, bool Success, string? MediaItemId, string? Message);

/// <summary>
/// The few Google Photos Library API calls Kadri needs (PLAN.md 5.7): upload bytes, create an album,
/// create media items. Retries with backoff on rate limits and server errors.
/// </summary>
public sealed class GooglePhotosClient
{
    public const string ApiBase = "https://photoslibrary.googleapis.com/v1/";
    public const int MaxBatchSize = 50;
    private const int MaxAttempts = 6;
    private static readonly TimeSpan DefaultStallTimeout = TimeSpan.FromMinutes(3);

    private readonly HttpClient _http;
    private readonly IAccessTokenSource _tokens;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly TimeSpan _stallTimeout;

    /// <param name="http">
    /// Its own timeout must be off: a long video can take hours. A request ends when nothing was sent or received for
    /// <paramref name="stallTimeout"/> instead.
    /// </param>
    public GooglePhotosClient(
        HttpClient http,
        IAccessTokenSource tokens,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        TimeSpan? stallTimeout = null)
    {
        _stallTimeout = stallTimeout ?? DefaultStallTimeout;
        _http = http;
        _tokens = tokens;
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Uploads the file's bytes and returns the upload token.</summary>
    public async Task<string> UploadBytesAsync(string path, CancellationToken cancellationToken)
    {
        var mime = MimeTypes.For(path);
        using var response = await SendAsync(
            bytesSent =>
            {
                var content = new FileUploadContent(path, bytesSent);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                var request = new HttpRequestMessage(HttpMethod.Post, ApiBase + "uploads") { Content = content };
                request.Headers.Add("X-Goog-Upload-Content-Type", mime);
                request.Headers.Add("X-Goog-Upload-Protocol", "raw");
                return request;
            },
            cancellationToken).ConfigureAwait(false);
        var token = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(token) ? throw new GooglePhotosException("Google Photos returned no upload token.") : token.Trim();
    }

    /// <summary>Creates an album owned by Kadri and returns its id.</summary>
    public async Task<string> CreateAlbumAsync(string title, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["album"] = new JsonObject { ["title"] = title } };
        using var response = await SendAsync(_ => JsonRequest("albums", body), cancellationToken).ConfigureAwait(false);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        return json?["id"]?.GetValue<string>() ?? throw new GooglePhotosException("Google Photos returned no album id.");
    }

    /// <summary>Turns up to 50 upload tokens into photos, optionally in an album.</summary>
    public async Task<IReadOnlyList<BatchItemResult>> BatchCreateAsync(
        string? albumId,
        IReadOnlyList<(string UploadToken, string FileName)> items,
        CancellationToken cancellationToken)
    {
        if (items.Count is 0 or > MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(items), $"Between 1 and {MaxBatchSize} items.");
        }

        var newItems = new JsonArray();
        foreach (var (token, fileName) in items)
        {
            newItems.Add(new JsonObject { ["simpleMediaItem"] = new JsonObject { ["uploadToken"] = token, ["fileName"] = fileName } });
        }

        var body = new JsonObject { ["newMediaItems"] = newItems };
        if (albumId is not null)
        {
            body["albumId"] = albumId;
        }

        using var response = await SendAsync(_ => JsonRequest("mediaItems:batchCreate", body), cancellationToken).ConfigureAwait(false);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var results = new List<BatchItemResult>();
        foreach (var item in json?["newMediaItemResults"]?.AsArray() ?? [])
        {
            var code = item?["status"]?["code"]?.GetValue<int>() ?? 0;
            var id = item?["mediaItem"]?["id"]?.GetValue<string>();
            results.Add(new BatchItemResult(
                item?["uploadToken"]?.GetValue<string>() ?? "",
                code == 0 && id is not null,
                id,
                item?["status"]?["message"]?.GetValue<string>()));
        }

        return results;
    }

    private static HttpRequestMessage JsonRequest(string path, JsonNode body) =>
        new(HttpMethod.Post, ApiBase + path) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    /// <param name="makeRequest">Gets an action to call whenever bytes were sent.</param>
    private async Task<HttpResponseMessage> SendAsync(Func<Action, HttpRequestMessage> makeRequest, CancellationToken cancellationToken)
    {
        var refreshed = false;
        for (var attempt = 1; ; attempt++)
        {
            var token = await _tokens.GetAccessTokenAsync(refreshed, cancellationToken).ConfigureAwait(false);
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            stall.CancelAfter(_stallTimeout);
            using var request = makeRequest(() => stall.CancelAfter(_stallTimeout));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, stall.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Nothing moved for too long; the user did not press Stop.
                if (attempt >= MaxAttempts)
                {
                    throw new GooglePhotosException("Google Photos did not answer in time.", ex) { AffectsEverything = true };
                }

                await _delay(Backoff(attempt, null), cancellationToken).ConfigureAwait(false);
                continue;
            }
            catch (HttpRequestException) when (attempt < MaxAttempts)
            {
                await _delay(Backoff(attempt, null), cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                var status = response.StatusCode;
                if (status == HttpStatusCode.Unauthorized)
                {
                    if (refreshed)
                    {
                        throw new SignInRequiredException("Google Photos did not accept the sign-in.");
                    }

                    refreshed = true;
                    continue;
                }

                if (IsTemporary(status) && attempt < MaxAttempts)
                {
                    await _delay(Backoff(attempt, response.Headers.RetryAfter), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new GooglePhotosException($"Google Photos answered {(int)status} {status}: {Shorten(body)}")
                {
                    AffectsEverything = IsTemporary(status) || status == HttpStatusCode.Forbidden,
                };
            }
        }
    }

    private static bool IsTemporary(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    internal static TimeSpan Backoff(int attempt, RetryConditionHeaderValue? retryAfter)
    {
        if (retryAfter?.Delta is { } delta)
        {
            return delta;
        }

        return TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, attempt - 1)));
    }

    private static string Shorten(string text)
    {
        try
        {
            var message = JsonNode.Parse(text)?["error"]?["message"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(message))
            {
                return message;
            }
        }
        catch (JsonException)
        {
        }

        return text.Length > 200 ? text[..200] : text;
    }
}
