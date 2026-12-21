using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Sorting;

namespace Kadri.Core.Backup;

public sealed record MirrorSummary(int Copied, int AlreadyThere, int Missing, int Failed);

/// <summary>
/// The optional Google Drive copy (PLAN.md 5.6): copies library files into a folder that Google Drive for
/// desktop syncs, for example <c>G:\My Drive\Photos</c>. Never deletes or overwrites anything there.
/// </summary>
public sealed class DriveMirror
{
    private readonly LibraryPaths _library;
    private readonly TimeProvider _clock;
    private readonly bool _includeFound;

    /// <param name="includeFound">Also copy files that were in the library folder without being imported.</param>
    public DriveMirror(LibraryPaths library, string targetFolder, TimeProvider? clock = null, bool includeFound = false)
    {
        _includeFound = includeFound;
        _library = library;
        TargetFolder = Path.GetFullPath(targetFolder);
        _clock = clock ?? TimeProvider.System;
        if (library.Contains(TargetFolder) || PathUtil.IsSameOrInside(library.Root, TargetFolder))
        {
            throw new ArgumentException("The Google Drive folder must be outside the library, and the library outside it.", nameof(targetFolder));
        }
    }

    public string TargetFolder { get; }

    /// <summary>Library files not copied to Google Drive yet.</summary>
    public int CountPending()
    {
        using var index = LibraryIndex.Open(_library);
        return index.CountNotUploaded(UploadTargets.GoogleDrive, _includeFound);
    }

    public Task<MirrorSummary> RunAsync(IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Run(progress, cancellationToken), cancellationToken);

    public MirrorSummary Run(IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        using var index = LibraryIndex.Open(_library);
        var files = index.FilesNotUploaded(UploadTargets.GoogleDrive, _includeFound);
        if (files.Any(f => !File.Exists(_library.ToFull(f.LibraryPath))) && LibraryRefresher.FindMoved(_library, index, cancellationToken) > 0)
        {
            files = index.FilesNotUploaded(UploadTargets.GoogleDrive, _includeFound);
        }

        int copied = 0, already = 0, missing = 0, failed = 0;

        for (var i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[i];
            var source = _library.ToFull(file.LibraryPath);
            progress?.Report(new ImportProgress("Google Drive", ImportStage.Importing, i, files.Count, source));

            if (!File.Exists(source))
            {
                missing++;
                continue;
            }

            try
            {
                var relativeFolder = Path.GetDirectoryName(file.LibraryPath.Replace('/', Path.DirectorySeparatorChar)) ?? "";
                var size = new FileInfo(source).Length;
                // Comparing sizes only: reading a file in Drive could make Drive for desktop download it.
                var result = SafeFilePlacer.Place(
                    source,
                    existing => new FileInfo(existing).Length == size,
                    Path.Combine(TargetFolder, relativeFolder),
                    Path.GetFileName(source),
                    move: false,
                    cancellationToken);
                index.AddUpload(file.Fingerprint, UploadTargets.GoogleDrive, null, Path.GetRelativePath(TargetFolder, result.Path), _clock.GetUtcNow().UtcDateTime);
                if (result.Outcome == PlaceOutcome.Placed)
                {
                    copied++;
                }
                else
                {
                    already++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        progress?.Report(new ImportProgress("Google Drive", ImportStage.Importing, files.Count, files.Count, null));
        return new MirrorSummary(copied, already, missing, failed);
    }

    /// <summary>Finds Google Drive for desktop's "My Drive" folder (a drive letter or in the user profile), or null.</summary>
    public static string? FindMyDrive() =>
        FindMyDrive(
            DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => d.RootDirectory.FullName),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string? FindMyDrive(IEnumerable<string> driveRoots, string userProfile)
    {
        var candidates = driveRoots.Select(root => Path.Combine(root, "My Drive"))
            .Append(Path.Combine(userProfile, "My Drive"))
            .Append(Path.Combine(userProfile, "Google Drive", "My Drive"));
        return candidates.FirstOrDefault(Directory.Exists);
    }
}
