using Kadri.Core.Dates;
using Kadri.Core.Duplicates;
using Kadri.Core.Scanning;

namespace Kadri.Core.Library;

/// <param name="Moved">Indexed files found again at another place in the library.</param>
/// <param name="Found">Files that were in the library folder but not in the index.</param>
public sealed record LibraryRefresh(int Moved, int Found);

/// <summary>
/// Brings the index in step with the library folder (PLAN.md 5.4), because people move, rename and add files there
/// themselves. Only reads the photos; only the index changes.
/// </summary>
public static class LibraryRefresher
{
    private const int SaveEvery = 200;

    /// <summary>
    /// Finds moved files and adds files the index does not know, as <see cref="LibraryIndex.FoundInLibrary"/>.
    /// Stopping keeps what was found so far.
    /// </summary>
    /// <param name="progress">Receives how many of the unknown files were read.</param>
    public static LibraryRefresh Run(
        LibraryPaths library,
        LibraryIndex index,
        DateDetector dates,
        TimeProvider clock,
        Action<int, int>? progress = null,
        CancellationToken cancellationToken = default) =>
        Refresh(library, index, dates, clock, progress, cancellationToken);

    /// <summary>Only finds files that moved. Quick: reads just the files whose size matches a missing one.</summary>
    public static int FindMoved(LibraryPaths library, LibraryIndex index, CancellationToken cancellationToken = default) =>
        Refresh(library, index, null, TimeProvider.System, null, cancellationToken).Moved;

    private static LibraryRefresh Refresh(
        LibraryPaths library,
        LibraryIndex index,
        DateDetector? dates,
        TimeProvider clock,
        Action<int, int>? progress,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(library.Root))
        {
            return new LibraryRefresh(0, 0);
        }

        var indexed = index.AllFiles();
        var knownPaths = indexed.Select(f => f.LibraryPath).ToHashSet(PathUtil.Comparer);
        var unknown = FolderScanner.Scan(library.Root, [library.KadriFolder], null, cancellationToken)
            .Where(f => !knownPaths.Contains(library.ToRelative(f.FullPath)))
            .ToList();
        if (unknown.Count == 0)
        {
            return new LibraryRefresh(0, 0);
        }

        var missing = indexed.Where(f => !File.Exists(library.ToFull(f.LibraryPath))).ToDictionary(f => f.Fingerprint, StringComparer.Ordinal);
        if (dates is null)
        {
            var sizes = missing.Values.Select(f => f.Size).ToHashSet();
            unknown.RemoveAll(f => !sizes.Contains(f.Size));
        }

        int moved = 0, found = 0;
        var changes = new List<Action>();
        var added = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            for (var i = 0; i < unknown.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(i, unknown.Count);
                var file = unknown[i];
                var path = library.ToRelative(file.FullPath);
                try
                {
                    var fingerprint = Fingerprint.Compute(file.FullPath, cancellationToken);
                    if (TakeMissing(missing, fingerprint, file.FullPath, cancellationToken) is { } lost)
                    {
                        changes.Add(() => index.SetLibraryPath(lost, path));
                        moved++;
                    }
                    else if (dates is not null && !added.Contains(fingerprint) && index.FindByFingerprint(fingerprint) is null)
                    {
                        var date = dates.Detect(file.FullPath);
                        var entry = new IndexedFile(
                            fingerprint, path, file.Size, date.Value, date.Source, LibraryIndex.FoundInLibrary, clock.GetUtcNow().UtcDateTime);
                        changes.Add(() => index.AddFile(entry));
                        added.Add(fingerprint);
                        found++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use or unreadable: looked at again next time.
                }

                if (changes.Count >= SaveEvery)
                {
                    Save();
                }
            }
        }
        finally
        {
            Save();
        }

        return new LibraryRefresh(moved, found);

        // Reading photos is slow and saving is quick, so the index is locked only while saving.
        void Save()
        {
            if (changes.Count > 0)
            {
                index.InTransaction(() => changes.ForEach(change => change()));
                changes.Clear();
            }
        }
    }

    /// <summary>The missing entry for this file, taken off the list; null when it is none of them.</summary>
    private static string? TakeMissing(Dictionary<string, IndexedFile> missing, string fingerprint, string path, CancellationToken cancellationToken)
    {
        if (missing.Remove(fingerprint))
        {
            return fingerprint;
        }

        if (missing.Keys.Any(k => Fingerprint.IsFullFormOf(k, fingerprint)))
        {
            var full = Fingerprint.ComputeFull(path, cancellationToken);
            return missing.Remove(full) ? full : null;
        }

        return null;
    }
}
