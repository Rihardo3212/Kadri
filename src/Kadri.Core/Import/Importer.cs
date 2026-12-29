using System.Text.RegularExpressions;
using Kadri.Core.Dates;
using Kadri.Core.Duplicates;
using Kadri.Core.Library;
using Kadri.Core.Logging;
using Kadri.Core.Scanning;
using Kadri.Core.Sorting;

namespace Kadri.Core.Import;

/// <summary>
/// Imports photos and videos into the library: scan, skip duplicates, find the date, sort into date
/// folders, record in the index and log every file. Sources are only read, except Kadri's own staging
/// folders, whose files are moved (PLAN.md 5.2, 5.9).
/// </summary>
public sealed partial class Importer
{
    private readonly LibraryPaths _library;
    private readonly ImportOptions _options;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _zone;
    private readonly DateDetector _dates;

    public Importer(string libraryRoot, ImportOptions? options = null, TimeProvider? clock = null, TimeZoneInfo? zone = null)
    {
        _library = new LibraryPaths(libraryRoot);
        _options = options ?? new ImportOptions();
        _clock = clock ?? TimeProvider.System;
        _zone = zone ?? TimeZoneInfo.Local;
        _dates = new DateDetector(_options.UseModifiedDateFallback, _clock, _zone);
    }

    public LibraryPaths Library => _library;

    /// <summary>Raised on the import thread after each file, whatever the result.</summary>
    public event EventHandler<FileImportedEventArgs>? FileImported;

    /// <summary>Runs <see cref="Import"/> on a background thread.</summary>
    public Task<ImportSummary> ImportAsync(
        IReadOnlyList<ImportSource> sources,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Import(sources, progress, cancellationToken), cancellationToken);

    /// <summary>
    /// Imports every source. Stopping (<paramref name="cancellationToken"/>) throws
    /// <see cref="OperationCanceledException"/>; what was done so far is kept, indexed and logged.
    /// </summary>
    public ImportSummary Import(
        IReadOnlyList<ImportSource> sources,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default) => Import(sources, [], [], progress, cancellationToken);

    /// <param name="failures">Phone files that did not get as far as staging: they belong in this import's log and summary.</param>
    /// <param name="problems">What went wrong with the phones as a whole.</param>
    internal ImportSummary Import(
        IReadOnlyList<ImportSource> sources,
        IReadOnlyList<ImportFailure> failures,
        IReadOnlyList<ImportProblem> problems,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        foreach (var source in sources)
        {
            Validate(source);
        }

        Directory.CreateDirectory(_library.Root);
        var summary = new ImportSummary();
        using var index = LibraryIndex.Open(_library);
        using var log = ImportLog.Create(_library.LogsFolder, NowLocal());
        summary.LogPath = log.Path;
        foreach (var failure in failures)
        {
            summary.AddFailure(failure);
            log.Write(new ImportLogEntry(NowLocal(), failure.SourceName, failure.Path, null, null, "", nameof(ImportResult.Failed), failure.Reason));
        }

        foreach (var problem in problems)
        {
            log.Write(new ImportLogEntry(NowLocal(), problem.SourceName, "", null, null, "", "SourceFailed", problem.Detail));
        }

        try
        {
            RefreshLibrary(sources, index, progress, cancellationToken);
            foreach (var source in sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ImportSource(source, index, log, summary, progress, cancellationToken);
            }
        }
        catch (Exception ex) when (DiskSpace.IsFull(ex))
        {
            // Every other file would fail the same way. What was done so far is kept.
            summary.AddProblem(new ImportProblem(_library.Root, ImportProblemKind.DiskFull, ex.Message));
        }

        // A full drive is one problem, however many sources ran into it.
        foreach (var problem in problems.Where(p => p.Kind != ImportProblemKind.DiskFull || summary.Problems.All(s => s.Kind != p.Kind)))
        {
            summary.AddProblem(problem);
        }

        return summary;
    }

    /// <summary>People move, rename and add files in the library themselves: find out before looking for duplicates.</summary>
    private void RefreshLibrary(
        IReadOnlyList<ImportSource> sources,
        LibraryIndex index,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (sources.Count == 0)
        {
            return;
        }

        progress?.Report(new ImportProgress(sources[0].Name, ImportStage.CheckingLibrary, 0, 0, null));
        LibraryRefresher.Run(
            _library,
            index,
            _dates,
            _clock,
            (done, total) => progress?.Report(new ImportProgress(sources[0].Name, ImportStage.CheckingLibrary, done, total, null)),
            cancellationToken);
    }

    private void Validate(ImportSource source)
    {
        var path = Path.GetFullPath(source.Path);
        if (source.Kind == SourceKind.Staging)
        {
            // Safety: files are only ever moved and deleted inside Kadri's own staging folder.
            if (!_library.IsInStaging(path) || PathUtil.IsSameOrInside(_library.StagingFolder, path))
            {
                throw new ArgumentException($"A staging source must be a folder inside {_library.StagingFolder}.", nameof(source));
            }
        }
        else if (_library.Contains(path))
        {
            throw new ArgumentException($"The folder {path} is inside the library and can't be imported.", nameof(source));
        }
    }

    private void ImportSource(
        ImportSource source,
        LibraryIndex index,
        ImportLog log,
        ImportSummary summary,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var isStaging = source.Kind == SourceKind.Staging;
        IReadOnlyList<MediaFile> files;
        try
        {
            progress?.Report(new ImportProgress(source.Name, ImportStage.Scanning, 0, 0, null));
            var scanProgress = progress is null
                ? null
                : new SyncProgress<int>(found => progress.Report(new ImportProgress(source.Name, ImportStage.Scanning, found, 0, null)));
            // A folder source may contain the library (for example D:\ with D:\Photos): never import the library itself.
            files = FolderScanner.Scan(source.Path, isStaging ? null : [_library.Root], scanProgress, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            summary.AddProblem(new ImportProblem(
                source.Name,
                ex is DirectoryNotFoundException ? ImportProblemKind.SourceNotFound : ImportProblemKind.SourceUnreadable,
                ex.Message));
            log.Write(new ImportLogEntry(NowLocal(), source.Name, source.Path, null, null, "", "SourceFailed", ex.Message));
            return;
        }

        var leftInStaging = new List<string>();
        for (var i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[i];
            progress?.Report(new ImportProgress(source.Name, ImportStage.Importing, i, files.Count, file.FullPath));

            var (result, libraryPath) = ImportFile(source, file, index, log, summary, cancellationToken);
            FileImported?.Invoke(this, new FileImportedEventArgs(source, file.FullPath, result, libraryPath));
            if (isStaging && result == ImportResult.Duplicate)
            {
                leftInStaging.Add(file.FullPath);
            }
        }

        progress?.Report(new ImportProgress(source.Name, ImportStage.Importing, files.Count, files.Count, null));

        if (isStaging)
        {
            progress?.Report(new ImportProgress(source.Name, ImportStage.CleaningUp, files.Count, files.Count, null));
            CleanStaging(source.Path, leftInStaging);
        }
    }

    private (ImportResult Result, string? LibraryPath) ImportFile(
        ImportSource source,
        MediaFile file,
        LibraryIndex index,
        ImportLog log,
        ImportSummary summary,
        CancellationToken cancellationToken)
    {
        var isStaging = source.Kind == SourceKind.Staging;
        var date = DateTaken.Unknown;
        try
        {
            var fingerprint = Fingerprint.Compute(file.FullPath, cancellationToken);

            if (FindInLibrary(source, file, index, ref fingerprint, cancellationToken) is { } existing)
            {
                if (existing.SourceName == LibraryIndex.FoundInLibrary)
                {
                    index.SetSourceName(existing.Fingerprint, source.Name);
                }

                summary.Duplicates++;
                Log(log, source, file, _library.ToFull(existing.LibraryPath), existing.DateTaken, existing.DateSource, ImportResult.Duplicate);
                return (ImportResult.Duplicate, _library.ToFull(existing.LibraryPath));
            }

            date = _dates.Detect(file.FullPath);
            var folder = Path.Combine(_library.Root, LibraryLayout.RelativeFolder(date.Value, _options.Layout));
            var name = LibraryLayout.FileName(file.FullPath, date.Value, _options.Layout);
            var placed = SafeFilePlacer.Place(file.FullPath, folder, name, move: isStaging, cancellationToken);

            index.SaveFile(new IndexedFile(
                fingerprint,
                _library.ToRelative(placed.Path),
                file.Size,
                date.Value,
                date.Source,
                source.Name,
                _clock.GetUtcNow().UtcDateTime));

            if (placed.Outcome == PlaceOutcome.AlreadyThere)
            {
                summary.Duplicates++;
                Log(log, source, file, placed.Path, date.Value, date.Source, ImportResult.Duplicate, "Identical file already in the library");
                return (ImportResult.Duplicate, placed.Path);
            }

            summary.CountAdded(date.Value);
            var result = isStaging ? ImportResult.Moved : ImportResult.Copied;
            Log(log, source, file, placed.Path, date.Value, date.Source, result);
            return (result, placed.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && !DiskSpace.IsFull(ex))
        {
            summary.AddFailure(new ImportFailure(source.Name, file.FullPath, ex.Message));
            Log(log, source, file, null, date.Value, date.Source, ImportResult.Failed, ex.Message);
            return (ImportResult.Failed, null);
        }
    }

    /// <summary>
    /// The library's copy of this file, or null when it has none: also when the index knows the file but it is gone from
    /// the library. <paramref name="fingerprint"/> changes to the full form when it belongs to a different file.
    /// </summary>
    private IndexedFile? FindInLibrary(
        ImportSource source,
        MediaFile file,
        LibraryIndex index,
        ref string fingerprint,
        CancellationToken cancellationToken)
    {
        if (index.FindByFingerprint(fingerprint) is not { } existing || !File.Exists(_library.ToFull(existing.LibraryPath)))
        {
            return null;
        }

        // Reading whole files is slow, so it is done only where a mistake would lose a photo: staging copies are
        // deleted as duplicates, and a file with another name may be another photo. The same name is the usual re-import.
        if (source.Kind != SourceKind.Staging && HasSameName(file, existing))
        {
            return existing;
        }

        if (FileContent.IsSame(file.FullPath, _library.ToFull(existing.LibraryPath), cancellationToken))
        {
            return existing;
        }

        fingerprint = Fingerprint.ComputeFull(file.FullPath, cancellationToken);
        return index.FindByFingerprint(fingerprint) is { } other && File.Exists(_library.ToFull(other.LibraryPath)) ? other : null;
    }

    private bool HasSameName(MediaFile file, IndexedFile existing)
    {
        var name = NumberedName().Replace(Path.GetFileNameWithoutExtension(existing.LibraryPath), "") + Path.GetExtension(existing.LibraryPath);
        return string.Equals(name, Path.GetFileName(file.FullPath), StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, LibraryLayout.FileName(file.FullPath, existing.DateTaken, _options.Layout), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The " (1)" that <see cref="SafeFilePlacer"/> adds.</summary>
    [GeneratedRegex(@" \(\d+\)$")]
    private static partial Regex NumberedName();

    /// <summary>
    /// Empties a staging folder after an import: moved files are gone already; duplicates (whose content
    /// is in the library) are deleted. Files that failed stay, so nothing is lost.
    /// </summary>
    private static void CleanStaging(string stagingSource, List<string> duplicates)
    {
        foreach (var path in duplicates)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again after the next import.
            }
        }

        DeleteEmptyFolders(stagingSource);
    }

    private static void DeleteEmptyFolders(string folder)
    {
        try
        {
            foreach (var sub in Directory.GetDirectories(folder))
            {
                DeleteEmptyFolders(sub);
            }

            if (!Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not empty or in use: leave it.
        }
    }

    private void Log(
        ImportLog log,
        ImportSource source,
        MediaFile file,
        string? to,
        DateTime? date,
        DateSource dateSource,
        ImportResult result,
        string? message = null) =>
        log.Write(new ImportLogEntry(NowLocal(), source.Name, file.FullPath, to, date, dateSource.ToString(), result.ToString(), message));

    private DateTime NowLocal() =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _zone).DateTime, DateTimeKind.Unspecified);

    /// <summary>Reports straight away on the calling thread (unlike <see cref="Progress{T}"/>).</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
