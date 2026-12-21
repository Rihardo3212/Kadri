using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Google.Tests;

public sealed class PhotosUploaderTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly TestClock _clock = new();
    private readonly FakePhotosApi _api = new();
    private readonly FakeTokens _tokens = new();

    public void Dispose()
    {
        _temp.Dispose();
        _api.Dispose();
    }

    private LibraryPaths Library => new(_temp.Combine("Photos"));

    private PhotosUploader NewUploader() => new(
        Library,
        new GooglePhotosClient(new HttpClient(_api), _tokens, (_, _) => Task.CompletedTask),
        year => $"Kadri {year}",
        _clock);

    private void Import(params (string Name, byte[] Content)[] files)
    {
        var folder = _temp.Folder("camera-" + Guid.NewGuid().ToString("N")[..6]);
        foreach (var (name, content) in files)
        {
            TestFiles.Write(folder, name, content);
        }

        new Importer(Library.Root, null, _clock, TestClock.PlusTwo).Import([new ImportSource(folder, "Camera")]);
    }

    [Fact]
    public async Task Uploads_into_an_album_per_year()
    {
        Import(
            ("IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1)),
            ("IMG_20190801_100000.jpg", TestFiles.Jpeg(seed: 2)),
            ("IMG_20200101_100000.jpg", TestFiles.Jpeg(seed: 3)),
            ("holiday.jpg", TestFiles.Jpeg(seed: 4)));
        var uploader = NewUploader();

        Assert.Equal(4, uploader.CountPending());
        var summary = await uploader.UploadAsync();

        Assert.Equal(new PhotosUploadSummary(4, 0, 0), summary);
        Assert.Equal([("Kadri 2019", "album-1"), ("Kadri 2020", "album-2")], _api.Albums);
        Assert.Contains(("IMG_20190712_143005.jpg", (string?)"album-1"), _api.Created);
        Assert.Contains(("IMG_20200101_100000.jpg", (string?)"album-2"), _api.Created);
        Assert.Contains(("holiday.jpg", (string?)null), _api.Created);
        Assert.Equal(0, uploader.CountPending());
    }

    [Fact]
    public async Task Never_uploads_the_same_photo_twice_and_reuses_albums()
    {
        Import(("IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1)));
        await NewUploader().UploadAsync();
        Import(("IMG_20190901_100000.jpg", TestFiles.Jpeg(seed: 2)));

        var summary = await NewUploader().UploadAsync();

        Assert.Equal(1, summary.Uploaded);
        Assert.Equal(2, _api.Created.Count);
        Assert.Single(_api.Albums);
        Assert.Equal(2, _api.Created.Count(c => c.AlbumId == "album-1"));
    }

    [Fact]
    public async Task Rejected_items_are_tried_again_next_time()
    {
        Import(("IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1)), ("IMG_20190713_143005.jpg", TestFiles.Jpeg(seed: 2)));
        _api.RejectedFileNames.Add("IMG_20190713_143005.jpg");

        var first = await NewUploader().UploadAsync();
        _api.RejectedFileNames.Clear();
        var second = await NewUploader().UploadAsync();

        Assert.Equal(new PhotosUploadSummary(1, 1, 0, "Failed"), first);
        Assert.Equal(new PhotosUploadSummary(1, 0, 0), second);
    }

    [Fact]
    public async Task Sends_at_most_50_items_per_batch()
    {
        Import([.. Enumerable.Range(0, 120).Select(i => ($"IMG_20190712_{i:D6}.jpg", TestFiles.Jpeg(seed: i)))]);

        await NewUploader().UploadAsync();

        Assert.Equal(3, _api.Requests.Count(r => r == "mediaItems:batchCreate"));
        Assert.Equal(120, _api.Created.Count);
    }

    [Fact]
    public async Task Expired_sign_in_stops_and_keeps_what_was_uploaded()
    {
        Import(("IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1)));
        await NewUploader().UploadAsync();
        Import(("IMG_20200712_143005.jpg", TestFiles.Jpeg(seed: 2)));
        _tokens.Expired = true;

        await Assert.ThrowsAsync<SignInRequiredException>(() => NewUploader().UploadAsync());

        Assert.Equal(1, NewUploader().CountPending());
    }

    [Fact]
    public async Task Photos_sorted_by_hand_are_uploaded()
    {
        Import(("holiday.jpg", TestFiles.Jpeg(seed: 1)));
        var target = _temp.Folder("Photos", "2005", "2005-06");
        File.Move(Path.Combine(Library.NoDateFolder, "holiday.jpg"), Path.Combine(target, "holiday.jpg"));

        Assert.Equal(new PhotosUploadSummary(1, 0, 0), await NewUploader().UploadAsync());
    }

    [Fact]
    public async Task A_stuck_file_is_skipped_and_the_rest_is_uploaded()
    {
        Import(
            ("IMG_20190101_100000.jpg", TestFiles.Jpeg(seed: 1)),
            ("VID_20190102_100000.mp4", TestFiles.Random(200_000, 1)),
            ("IMG_20190103_100000.jpg", TestFiles.Jpeg(seed: 3)));
        using var slow = new SlowNetwork(_api) { StuckAbove = 50_000 };

        var summary = await UploadOver(slow, TimeSpan.FromMilliseconds(100));

        Assert.Equal((2, 1), (summary.Uploaded, summary.Failed));
        Assert.NotNull(summary.Problem);
    }

    [Fact]
    public async Task A_slow_upload_may_take_longer_than_the_limit_for_standing_still()
    {
        Import(("VID_20190102_100000.mp4", TestFiles.Random(2_000_000, 1)));
        using var slow = new SlowNetwork(_api) { DelayPerWrite = TimeSpan.FromMilliseconds(150) };
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var summary = await UploadOver(slow, TimeSpan.FromSeconds(1));

        Assert.Equal(new PhotosUploadSummary(1, 0, 0), summary);
        Assert.True(clock.Elapsed > TimeSpan.FromSeconds(1.5), "The upload was too quick to prove anything.");
        Assert.Single(_api.Requests, r => r == "uploads");
    }

    [Fact]
    public async Task A_refused_batch_does_not_stop_the_other_years()
    {
        Import(("IMG_20190101_100000.jpg", TestFiles.Jpeg(seed: 1)), ("IMG_20200101_100000.jpg", TestFiles.Jpeg(seed: 2)));
        _api.FailNext("mediaItems:batchCreate", System.Net.HttpStatusCode.BadRequest);

        var summary = await NewUploader().UploadAsync();

        Assert.Equal((1, 1), (summary.Uploaded, summary.Failed));
        Assert.Contains("try later", summary.Problem, StringComparison.Ordinal);
        Assert.Equal(1, NewUploader().CountPending());
    }

    [Fact]
    public async Task Gives_up_when_google_refuses_everything()
    {
        Import([.. Enumerable.Range(0, 20).Select(i => ($"IMG_20190101_1000{i:00}.jpg", TestFiles.Jpeg(seed: i)))]);
        _api.FailNext("uploads", [.. Enumerable.Repeat(System.Net.HttpStatusCode.Forbidden, 100)]);

        await Assert.ThrowsAsync<GooglePhotosException>(() => NewUploader().UploadAsync());

        Assert.Equal(5, _api.Requests.Count(r => r == "uploads"));
    }

    private async Task<PhotosUploadSummary> UploadOver(HttpMessageHandler network, TimeSpan stallTimeout)
    {
        using var http = new HttpClient(network, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GooglePhotosClient(http, _tokens, (_, _) => Task.CompletedTask, stallTimeout);
        return await new PhotosUploader(Library, client, year => $"Kadri {year}", _clock).UploadAsync();
    }

    /// <summary>Takes request bodies slowly, or not at all.</summary>
    private sealed class SlowNetwork(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public long StuckAbove { get; init; } = long.MaxValue;

        public TimeSpan DelayPerWrite { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content?.Headers.ContentLength > StuckAbove)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (DelayPerWrite > TimeSpan.Zero && request.Content is FileUploadContent file)
            {
                await file.CopyToAsync(new SlowStream(DelayPerWrite), cancellationToken);
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class SlowStream(TimeSpan delay) : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            await Task.Delay(delay, cancellationToken);
    }

    [Fact]
    public async Task Files_missing_from_the_library_are_counted_not_uploaded()
    {
        Import(("IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1)));
        File.Delete(Path.Combine(Library.Root, "2019", "2019-07", "IMG_20190712_143005.jpg"));

        var summary = await NewUploader().UploadAsync();

        Assert.Equal(new PhotosUploadSummary(0, 0, 1), summary);
        Assert.DoesNotContain("mediaItems:batchCreate", _api.Requests);
    }
}
