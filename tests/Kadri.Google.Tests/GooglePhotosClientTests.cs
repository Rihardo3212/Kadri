using System.Net;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Google.Tests;

public sealed class GooglePhotosClientTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly FakePhotosApi _api = new();
    private readonly FakeTokens _tokens = new();
    private readonly List<TimeSpan> _waits = [];

    public void Dispose()
    {
        _temp.Dispose();
        _api.Dispose();
    }

    private GooglePhotosClient NewClient() => new(new HttpClient(_api), _tokens, (delay, _) =>
    {
        _waits.Add(delay);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Uploads_bytes_with_the_mime_type_and_a_bearer_token()
    {
        var path = TestFiles.Write(_temp.Path, "IMG_1.HEIC", new byte[1234]);

        var token = await NewClient().UploadBytesAsync(path, CancellationToken.None);

        Assert.Equal("token-1-1234", token);
        Assert.Equal("image/heic", _api.UploadedMimeTypes[token]);
        Assert.Equal("Bearer access-0", _api.LastAuthorization);
    }

    [Fact]
    public async Task Retries_rate_limits_and_server_errors_with_backoff()
    {
        var path = TestFiles.Write(_temp.Path, "a.jpg", new byte[10]);
        _api.FailNext("uploads", HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable, HttpStatusCode.InternalServerError);

        var token = await NewClient().UploadBytesAsync(path, CancellationToken.None);

        Assert.StartsWith("token-", token, StringComparison.Ordinal);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], _waits);
    }

    [Fact]
    public async Task Gives_up_after_several_attempts()
    {
        var path = TestFiles.Write(_temp.Path, "a.jpg", new byte[10]);
        _api.FailNext("uploads", Enumerable.Repeat(HttpStatusCode.ServiceUnavailable, 10).ToArray());

        var ex = await Assert.ThrowsAsync<GooglePhotosException>(() => NewClient().UploadBytesAsync(path, CancellationToken.None));

        Assert.Contains("503", ex.Message, StringComparison.Ordinal);
        Assert.Equal(5, _waits.Count);
    }

    [Fact]
    public async Task Refreshes_the_token_once_on_401()
    {
        _api.FailNext("albums", HttpStatusCode.Unauthorized);

        var id = await NewClient().CreateAlbumAsync("Kadri 2019", CancellationToken.None);

        Assert.Equal("album-1", id);
        Assert.Equal(1, _tokens.Refreshes);
        Assert.Equal("Bearer access-1", _api.LastAuthorization);
    }

    [Fact]
    public async Task Asks_to_sign_in_again_when_401_persists()
    {
        _api.FailNext("albums", HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized);

        await Assert.ThrowsAsync<SignInRequiredException>(() => NewClient().CreateAlbumAsync("Kadri 2019", CancellationToken.None));
    }

    [Fact]
    public async Task Does_not_retry_a_bad_request()
    {
        _api.FailNext("albums", HttpStatusCode.BadRequest);

        await Assert.ThrowsAsync<GooglePhotosException>(() => NewClient().CreateAlbumAsync("Kadri 2019", CancellationToken.None));
        Assert.Empty(_waits);
    }

    [Fact]
    public async Task Batch_create_reports_each_item()
    {
        _api.RejectedFileNames.Add("bad.jpg");

        var results = await NewClient().BatchCreateAsync("album-1", [("t1", "good.jpg"), ("t2", "bad.jpg")], CancellationToken.None);

        Assert.Equal(2, results.Count);
        Assert.True(results[0].Success);
        Assert.Equal("item-1", results[0].MediaItemId);
        Assert.False(results[1].Success);
        Assert.Equal([("good.jpg", (string?)"album-1")], _api.Created);
    }

    [Fact]
    public async Task Batch_create_refuses_more_than_50_items()
    {
        var items = Enumerable.Range(0, 51).Select(i => ($"t{i}", $"{i}.jpg")).ToList();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => NewClient().BatchCreateAsync(null, items, CancellationToken.None));
    }
}
