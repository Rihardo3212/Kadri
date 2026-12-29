using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kadri.Core.Import;
using Kadri.Core.Library;

namespace Kadri.Core.Phones;

/// <summary>What is on a phone and what is new since the last import.</summary>
public sealed record PhoneScan(IPhone Phone, IReadOnlyList<PhoneFile> AllFiles, IReadOnlyList<PhoneFile> NewFiles)
{
    private const long TinyPhotoBytes = 100 * 1024;

    /// <summary>
    /// True when many photos are tiny: the phone probably keeps only previews and the originals are in
    /// iCloud ("Optimise iPhone Storage"), PLAN.md 5.2.
    /// </summary>
    public bool LooksLikeCloudPreviews
    {
        get
        {
            var photos = AllFiles.Where(f => MediaTypes.IsPhoto(f.Path)).ToList();
            return photos.Count >= 20 && photos.Count(f => f.Size < TinyPhotoBytes) * 10 >= photos.Count * 3;
        }
    }
}

/// <summary>A phone whose new files are in staging, ready for the <see cref="Importer"/>.</summary>
public sealed class StagedPhone
{
    internal StagedPhone(IPhone phone, ImportSource source, Dictionary<string, PhoneFile> byStagingPath, IReadOnlyList<ImportFailure> failures, ImportProblem? problem)
    {
        Problem = problem;
        Phone = phone;
        Source = source;
        ByStagingPath = byStagingPath;
        Failures = failures;
    }

    public IPhone Phone { get; }

    public ImportSource Source { get; }

    /// <summary>Files that could not be copied from the phone, and why.</summary>
    public IReadOnlyList<ImportFailure> Failures { get; }

    /// <summary>Why copying ended early, or null. The files copied before that are in staging and can be imported.</summary>
    public ImportProblem? Problem { get; }

    /// <summary>Phone file for each staging path (full path), including files left from a stopped import.</summary>
    internal Dictionary<string, PhoneFile> ByStagingPath { get; }
}

/// <summary>
/// Phone import (PLAN.md 5.2): list media, keep only files not imported before, copy them into
/// <c>_kadri\staging\&lt;phone&gt;</c>. The <see cref="Importer"/> then moves them into the library.
/// </summary>
public sealed class PhoneImporter
{
    private const int GiveUpAfterFailuresInARow = 5;

    /// <summary>Kept free for the index, the log and Windows.</summary>
    private const long SpareBytes = 100L * 1024 * 1024;
    private readonly LibraryPaths _library;
    private readonly TimeProvider _clock;

    public PhoneImporter(LibraryPaths library, TimeProvider? clock = null)
    {
        _library = library;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Free bytes on a folder's drive, or null when unknown. Tests set it.</summary>
    internal Func<string, long?> FreeSpace { get; init; } = DiskSpace.Free;

    public PhoneScan Scan(IPhone phone, CancellationToken cancellationToken = default)
    {
        var all = phone.ListMedia(cancellationToken).Where(f => MediaTypes.IsMedia(f.Path)).ToList();
        using var index = LibraryIndex.Open(_library);
        return new PhoneScan(phone, all, NotImported(all, index.ImportedPhoneFiles(phone.Id)));
    }

    /// <summary>
    /// Leaves out the files that were imported before. An iOS update can move every photo to another folder, so a file
    /// with the name and size of an imported one counts as that one, but only when that one is no longer in its old place:
    /// two photos on the phone may share a name, and then both are wanted.
    /// </summary>
    internal static IReadOnlyList<PhoneFile> NotImported(IReadOnlyList<PhoneFile> all, IReadOnlyList<PhoneFile> imported)
    {
        var known = imported.ToHashSet();
        var here = all.ToHashSet();
        var moved = imported.Where(f => !here.Contains(f)).GroupBy(NameAndSize).ToDictionary(g => g.Key, g => g.Count());
        var fresh = new List<PhoneFile>();
        foreach (var file in all.Where(f => !known.Contains(f)))
        {
            var key = NameAndSize(file);
            if (moved.GetValueOrDefault(key) is > 0 and var left)
            {
                moved[key] = left - 1;
            }
            else
            {
                fresh.Add(file);
            }
        }

        return fresh;
    }

    private static (string Name, long Size) NameAndSize(PhoneFile file) => (file.Name.ToUpperInvariant(), file.Size);

    /// <summary><c>_kadri\staging\Anna's iPhone (1a2b3c)</c>: the name plus a short hash of the id, so two phones with the same name stay apart.</summary>
    public string StagingFolderFor(IPhone phone)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(phone.Id)))[..6];
        return Path.Combine(_library.StagingFolder, $"{SafeName(phone.Name)} ({hash})");
    }

    /// <summary>
    /// Copies the new files into staging. A phone that stops answering or a full drive ends the copying early; see
    /// <see cref="StagedPhone.Problem"/>.
    /// </summary>
    public StagedPhone Download(PhoneScan scan, IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var phone = scan.Phone;
        var staging = StagingFolderFor(phone);
        var map = new Dictionary<string, PhoneFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in scan.AllFiles)
        {
            map[StagingPathFor(staging, file)] = file;
        }

        var source = new ImportSource(staging, phone.Name, SourceKind.Staging);
        var needed = scan.NewFiles.Where(f => !IsStaged(StagingPathFor(staging, f), f)).Sum(f => f.Size);
        if (needed > 0 && FreeSpace(_library.Root) is { } free && needed + SpareBytes > free)
        {
            var problem = new ImportProblem(phone.Name, ImportProblemKind.NotEnoughSpace, "Not enough free space for the new photos.", needed, free);
            return new StagedPhone(phone, source, map, [], problem);
        }

        var failures = new List<ImportFailure>();
        var failedInARow = 0;
        for (var i = 0; i < scan.NewFiles.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = scan.NewFiles[i];
            progress?.Report(new ImportProgress(phone.Name, ImportStage.Downloading, i, scan.NewFiles.Count, file.Path));
            try
            {
                DownloadOne(phone, file, StagingPathFor(staging, file), cancellationToken);
                failedInARow = 0;
            }
            catch (IOException ex) when (DiskSpace.IsFull(ex))
            {
                return new StagedPhone(phone, source, map, failures, new ImportProblem(_library.Root, ImportProblemKind.DiskFull, ex.Message));
            }
            catch (IOException ex) when (!cancellationToken.IsCancellationRequested)
            {
                failures.Add(new ImportFailure(phone.Name, file.Path, ex.Message, IsOnPhone: true));
                if (++failedInARow >= GiveUpAfterFailuresInARow)
                {
                    // Unplugged or asleep, so these files are not to blame: they are tried again next time.
                    failures.RemoveRange(failures.Count - failedInARow, failedInARow);
                    return new StagedPhone(phone, source, map, failures, new ImportProblem(phone.Name, ImportProblemKind.PhoneNotResponding, ex.Message));
                }
            }
        }

        progress?.Report(new ImportProgress(phone.Name, ImportStage.Downloading, scan.NewFiles.Count, scan.NewFiles.Count, null));
        return new StagedPhone(phone, source, map, failures, null);
    }

    /// <summary>Remembers files that are now in the library, so they are not copied again.</summary>
    public void RecordImported(IPhone phone, IEnumerable<PhoneFile> files)
    {
        using var index = LibraryIndex.Open(_library);
        var now = _clock.GetUtcNow().UtcDateTime;
        foreach (var file in files)
        {
            index.AddPhoneImport(phone.Id, file.Path, file.Size, now);
        }
    }

    private static bool IsStaged(string target, PhoneFile file) => File.Exists(target) && new FileInfo(target).Length == file.Size;

    private static void DownloadOne(IPhone phone, PhoneFile file, string target, CancellationToken cancellationToken)
    {
        if (IsStaged(target, file))
        {
            return; // Already in staging from a stopped import.
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        try
        {
            using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (var stoppable = new StoppableStream(output, cancellationToken))
                {
                    phone.Download(file, stoppable, cancellationToken);
                }

                output.Flush(flushToDisk: true);
                if (output.Length != file.Size)
                {
                    throw new IOException($"{file.Path} was not copied completely.");
                }
            }

            // Staging is Kadri's own folder, so replacing a file here is safe.
            File.Move(part, target, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(part);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    internal static string StagingPathFor(string staging, PhoneFile file)
    {
        var parts = file.Path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(SafeName);
        return Path.GetFullPath(Path.Combine([staging, .. parts]));
    }

    internal static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '|', '?', '*', '\\', '/']).ToHashSet();
        var safe = new string([.. name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c)]).Trim().TrimEnd('.');
        return safe is "" or "." or ".." ? "_" : safe;
    }
}
