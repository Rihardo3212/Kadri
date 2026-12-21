using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Kadri.Google.Tests;

/// <summary>A pretend Google Photos Library API that remembers what it was sent.</summary>
public sealed class FakePhotosApi : HttpMessageHandler
{
    private int _nextToken;
    private int _nextAlbum;

    public List<string> Requests { get; } = [];

    public List<(string Title, string Id)> Albums { get; } = [];

    /// <summary>Media items created: file name and album id.</summary>
    public List<(string FileName, string? AlbumId)> Created { get; } = [];

    public Dictionary<string, string> UploadedMimeTypes { get; } = [];

    /// <summary>Status codes to answer before behaving normally, per path ("uploads", "albums", "mediaItems:batchCreate").</summary>
    public Dictionary<string, Queue<HttpStatusCode>> Failures { get; } = [];

    /// <summary>File names whose batchCreate item fails.</summary>
    public HashSet<string> RejectedFileNames { get; } = [];

    public string? LastAuthorization { get; private set; }

    public void FailNext(string path, params HttpStatusCode[] codes) => Failures[path] = new Queue<HttpStatusCode>(codes);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath.Replace("/v1/", "", StringComparison.Ordinal);
        Requests.Add(path);
        LastAuthorization = request.Headers.Authorization?.ToString();

        if (Failures.TryGetValue(path, out var queue) && queue.Count > 0)
        {
            return new HttpResponseMessage(queue.Dequeue()) { Content = new StringContent("""{"error":{"message":"try later"}}""") };
        }

        switch (path)
        {
            case "uploads":
                var bytes = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                var token = $"token-{++_nextToken}-{bytes.Length}";
                UploadedMimeTypes[token] = request.Headers.GetValues("X-Goog-Upload-Content-Type").Single();
                return Text(token);

            case "albums":
                var album = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
                var id = $"album-{++_nextAlbum}";
                Albums.Add((album["album"]!["title"]!.GetValue<string>(), id));
                return Json(new JsonObject { ["id"] = id, ["title"] = album["album"]!["title"]!.GetValue<string>() });

            case "mediaItems:batchCreate":
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
                var albumId = body["albumId"]?.GetValue<string>();
                var results = new JsonArray();
                foreach (var item in body["newMediaItems"]!.AsArray())
                {
                    var simple = item!["simpleMediaItem"]!;
                    var fileName = simple["fileName"]!.GetValue<string>();
                    var uploadToken = simple["uploadToken"]!.GetValue<string>();
                    if (RejectedFileNames.Contains(fileName))
                    {
                        results.Add(new JsonObject { ["uploadToken"] = uploadToken, ["status"] = new JsonObject { ["code"] = 3, ["message"] = "Failed" } });
                        continue;
                    }

                    Created.Add((fileName, albumId));
                    results.Add(new JsonObject
                    {
                        ["uploadToken"] = uploadToken,
                        ["status"] = new JsonObject { ["message"] = "Success" },
                        ["mediaItem"] = new JsonObject { ["id"] = $"item-{Created.Count}", ["filename"] = fileName },
                    });
                }

                return Json(new JsonObject { ["newMediaItemResults"] = results });

            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };

    private static HttpResponseMessage Json(JsonNode json) => new(HttpStatusCode.OK) { Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json") };
}

/// <summary>A token source that counts refreshes and can pretend the sign-in expired.</summary>
public sealed class FakeTokens : IAccessTokenSource
{
    public int Refreshes { get; private set; }

    public bool Expired { get; set; }

    public Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (Expired)
        {
            throw new SignInRequiredException();
        }

        if (forceRefresh)
        {
            Refreshes++;
        }

        return Task.FromResult($"access-{Refreshes}");
    }
}
