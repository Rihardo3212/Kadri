using Kadri.Core.Import;
using Kadri.Core.Library;

namespace Kadri.Google;

/// <param name="Problem">What Google Photos said about the last file it refused, or null.</param>
public sealed record PhotosUploadSummary(int Uploaded, int Failed, int Missing, string? Problem = null);

/// <summary>
/// Sends library files that are not in Google Photos yet (PLAN.md 5.7): an album per year created by Kadri,
/// batches of up to 50, every success recorded in the index so a stopped upload resumes. A file, batch or year that
/// fails is counted and tried again next time; the rest goes on.
/// </summary>
public sealed class PhotosUploader
{
    private readonly LibraryPaths _library;
    private readonly GooglePhotosClient _client;
    private readonly Func<int, string> _albumName;
    private const int GiveUpAfterFilesInARow = 5;
    private const int GiveUpAfterBatchesInARow = 2;
    private readonly TimeProvider _clock;
    private readonly bool _includeFound;

    /// <param name="includeFound">Also upload files that were in the library folder without being imported.</param>
    public PhotosUploader(
        LibraryPaths library,
        GooglePhotosClient client,
        Func<int, string> albumName,
        TimeProvider? clock = null,
        bool includeFound = false)
    {
        _includeFound = includeFound;
        _library = library;
        _client = client;
        _albumName = albumName;
        _clock = clock ?? TimeProvider.System;
    }

    public int CountPending()
    {
        using var index = LibraryIndex.Open(_library);
        return index.CountNotUploaded(UploadTargets.GooglePhotos, _includeFound);
    }

    /// <exception cref="SignInRequiredException">Sign-in expired; what was uploaded so far is kept.</exception>
    /// <exception cref="GooglePhotosException">Google or the network is down; what was uploaded so far is kept.</exception>
    public Task<PhotosUploadSummary> UploadAsync(IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => RunAsync(progress, cancellationToken), cancellationToken);

    private async Task<PhotosUploadSummary> RunAsync(IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        using var index = LibraryIndex.Open(_library);
        var files = index.FilesNotUploaded(UploadTargets.GooglePhotos, _includeFound);
        if (files.Any(f => !File.Exists(_library.ToFull(f.LibraryPath))) && LibraryRefresher.FindMoved(_library, index, cancellationToken) > 0)
        {
            files = index.FilesNotUploaded(UploadTargets.GooglePhotos, _includeFound);
        }

        int uploaded = 0, failed = 0, missing = 0, done = 0, filesInARow = 0, batchesInARow = 0;
        string? problem = null;

        // Throws when it is no use to go on; otherwise the failure is only counted.
        void Failed(Exception ex, int count, ref int inARow, int limit)
        {
            failed += count;
            problem = ex.Message;
            inARow = ex is HttpRequestException or GooglePhotosException { AffectsEverything: true } ? inARow + 1 : 0;
            if (inARow >= limit)
            {
                throw new GooglePhotosException(ex.Message, ex) { AffectsEverything = true };
            }
        }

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
                    try
                    {
                        albumId = await _client.CreateAlbumAsync(albumTitle, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is GooglePhotosException or HttpRequestException)
                    {
                        done += group.Count();
                        Failed(ex, group.Count(), ref batchesInARow, GiveUpAfterBatchesInARow);
                        continue;
                    }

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
                        filesInARow = 0;
                    }
                    catch (Exception ex) when (ex is GooglePhotosException or IOException or UnauthorizedAccessException or HttpRequestException)
                    {
                        Failed(ex, 1, ref filesInARow, GiveUpAfterFilesInARow);
                    }
                }

                if (tokens.Count == 0)
                {
                    continue;
                }

                IReadOnlyList<BatchItemResult> results;
                try
                {
                    results = await _client.BatchCreateAsync(albumId, [.. tokens.Select(t => (t.Token, t.FileName))], cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is GooglePhotosException or HttpRequestException)
                {
                    Failed(ex, tokens.Count, ref batchesInARow, GiveUpAfterBatchesInARow);
                    continue;
                }

                batchesInARow = 0;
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
                        problem = result?.Message ?? problem;
                    }
                }
            }
        }

        progress?.Report(new ImportProgress("Google Photos", ImportStage.Importing, files.Count, files.Count, null));
        return new PhotosUploadSummary(uploaded, failed, missing, problem);
    }
}
