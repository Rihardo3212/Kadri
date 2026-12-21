using Kadri.Core.Import;
using Kadri.Core.Library;

namespace Kadri.Google;

public sealed record PhotosUploadSummary(int Uploaded, int Failed, int Missing);

/// <summary>
/// Sends library files that are not in Google Photos yet (PLAN.md 5.7): an album per year created by Kadri,
/// batches of up to 50, every success recorded in the index so a stopped upload resumes.
/// </summary>
public sealed class PhotosUploader
{
    private readonly LibraryPaths _library;
    private readonly GooglePhotosClient _client;
    private readonly Func<int, string> _albumName;
    private readonly TimeProvider _clock;

    public PhotosUploader(LibraryPaths library, GooglePhotosClient client, Func<int, string> albumName, TimeProvider? clock = null)
    {
        _library = library;
        _client = client;
        _albumName = albumName;
        _clock = clock ?? TimeProvider.System;
    }

    public int CountPending()
    {
        using var index = LibraryIndex.Open(_library);
        return index.CountNotUploaded(UploadTargets.GooglePhotos);
    }

    /// <exception cref="SignInRequiredException">Sign-in expired; what was uploaded so far is kept.</exception>
    public async Task<PhotosUploadSummary> UploadAsync(IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        using var index = LibraryIndex.Open(_library);
        var files = index.FilesNotUploaded(UploadTargets.GooglePhotos);
        int uploaded = 0, failed = 0, missing = 0, done = 0;

        foreach (var group in files.GroupBy(f => f.DateTaken?.Year))
        {
            string? albumTitle = null;
            string? albumId = null;
            if (group.Key is { } year)
            {
                albumTitle = _albumName(year);
                albumId = index.FindAlbum(albumTitle);
                if (albumId is null)
                {
                    albumId = await _client.CreateAlbumAsync(albumTitle, cancellationToken).ConfigureAwait(false);
                    index.AddAlbum(albumTitle, albumId);
                }
            }

            foreach (var batch in group.Chunk(GooglePhotosClient.MaxBatchSize))
            {
                var tokens = new List<(string Token, string FileName, IndexedFile File)>();
                foreach (var file in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var path = _library.ToFull(file.LibraryPath);
                    progress?.Report(new ImportProgress("Google Photos", ImportStage.Importing, done++, files.Count, path));
                    if (!File.Exists(path))
                    {
                        missing++;
                        continue;
                    }

                    try
                    {
                        var token = await _client.UploadBytesAsync(path, cancellationToken).ConfigureAwait(false);
                        tokens.Add((token, Path.GetFileName(path), file));
                    }
                    catch (Exception ex) when (ex is GooglePhotosException or IOException or UnauthorizedAccessException or HttpRequestException)
                    {
                        failed++;
                    }
                }

                if (tokens.Count == 0)
                {
                    continue;
                }

                var results = await _client.BatchCreateAsync(albumId, [.. tokens.Select(t => (t.Token, t.FileName))], cancellationToken).ConfigureAwait(false);
                var byToken = results.ToDictionary(r => r.UploadToken, StringComparer.Ordinal);
                foreach (var (token, _, file) in tokens)
                {
                    if (byToken.TryGetValue(token, out var result) && result.Success)
                    {
                        index.AddUpload(file.Fingerprint, UploadTargets.GooglePhotos, result.MediaItemId, albumTitle, _clock.GetUtcNow().UtcDateTime);
                        uploaded++;
                    }
                    else
                    {
                        failed++;
                    }
                }
            }
        }

        progress?.Report(new ImportProgress("Google Photos", ImportStage.Importing, files.Count, files.Count, null));
        return new PhotosUploadSummary(uploaded, failed, missing);
    }
}
