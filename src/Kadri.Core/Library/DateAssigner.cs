using Kadri.Core.Dates;
using Kadri.Core.Import;
using Kadri.Core.Logging;
using Kadri.Core.Sorting;

namespace Kadri.Core.Library;

/// <param name="Missing">No longer at their place in the library.</param>
public sealed record DateAssignment(int Moved, int Missing, int Failed);

/// <summary>
/// "Needs a date" (PLAN.md 5.3): somebody says in which month a photo was taken. The photo moves to that month's folder
/// inside the library; the file itself is never changed and nothing is overwritten.
/// </summary>
public static class DateAssigner
{
    public static Task<DateAssignment> MoveToMonthAsync(
        LibraryPaths library,
        IReadOnlyList<IndexedFile> files,
        DateTime month,
        LayoutOptions layout,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default,
        TimeProvider? clock = null) =>
        Task.Run(() => MoveToMonth(library, files, month, layout, progress, cancellationToken, clock), cancellationToken);

    /// <param name="month">Any day in the month.</param>
    /// <param name="progress">Receives how many files are done.</param>
    public static DateAssignment MoveToMonth(
        LibraryPaths library,
        IReadOnlyList<IndexedFile> files,
        DateTime month,
        LayoutOptions layout,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default,
        TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        var date = new DateTime(month.Year, month.Month, 1);
        var folder = Path.Combine(library.Root, LibraryLayout.RelativeFolder(date, layout));
        int moved = 0, missing = 0, failed = 0;
        using var index = LibraryIndex.Open(library);
        using var log = ImportLog.Create(library.LogsFolder, clock.GetLocalNow().DateTime);
        for (var i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(i);
            var file = files[i];
            var from = library.ToFull(file.LibraryPath);
            if (file.LibraryPath.Length == 0 || !library.Contains(from) || !File.Exists(from))
            {
                missing++;
                continue;
            }

            try
            {
                // The name stays: a name made from the date would claim a day and time nobody gave.
                var placed = SafeFilePlacer.Place(from, folder, Path.GetFileName(from), move: true, cancellationToken);
                index.SaveFile(file with { LibraryPath = library.ToRelative(placed.Path), DateTaken = date, DateSource = DateSource.Manual });
                log.Write(new ImportLogEntry(
                    clock.GetLocalNow().DateTime, file.SourceName, from, placed.Path, date, nameof(DateSource.Manual), nameof(ImportResult.Moved)));
                moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write(new ImportLogEntry(
                    clock.GetLocalNow().DateTime, file.SourceName, from, null, date, nameof(DateSource.Manual), nameof(ImportResult.Failed), ex.Message));
                failed++;
            }
        }

        progress?.Report(files.Count);
        return new DateAssignment(moved, missing, failed);
    }

    /// <summary>"I don't know": the photos stay in <c>_No date</c> and are not asked about again.</summary>
    public static void Skip(LibraryPaths library, IReadOnlyList<IndexedFile> files)
    {
        using var index = LibraryIndex.Open(library);
        index.InTransaction(() =>
        {
            foreach (var file in files)
            {
                index.SetDateSource(file.Fingerprint, DateSource.Skipped);
            }
        });
    }
}
