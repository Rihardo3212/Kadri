using System.Globalization;
using System.Text.RegularExpressions;
using Kadri.Core.Dates;

namespace Kadri.Core.Library;

/// <summary>A photo or video in the library and where it is backed up.</summary>
public sealed partial record LibraryPhoto(IndexedFile File, bool InPhotos, bool InDrive)
{
    /// <summary>When it was taken, or the first of the month when only the folder tells (<c>2005/2005-06</c>, sorted by hand).</summary>
    public DateTime? Date { get; } = File.DateTaken ?? MonthFromFolder(File.LibraryPath);

    /// <summary>True when the day is known and not only the month.</summary>
    public bool HasDay => File.DateTaken is not null && File.DateSource != DateSource.Manual;

    public bool IsVideo => MediaTypes.IsVideo(File.LibraryPath);

    /// <summary>Waiting in <c>_No date</c> for somebody to say when it was taken.</summary>
    public bool NeedsDate =>
        File.DateTaken is null
        && File.DateSource != DateSource.Skipped
        && File.LibraryPath.StartsWith(LibraryPaths.NoDateFolderName + "/", StringComparison.OrdinalIgnoreCase);

    private static DateTime? MonthFromFolder(string path) =>
        MonthFolder().Match(path) is { Success: true } match
        && int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) is >= 1800 and var year
        && int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) is >= 1 and <= 12 and var month
            ? new DateTime(year, month, 1)
            : null;

    [GeneratedRegex("(?:^|/)([0-9]{4})-([0-9]{2})/[^/]+$")]
    private static partial Regex MonthFolder();
}

/// <summary>
/// Everything the Home, Library and "Needs a date" screens show, read from the index in one go. Files that are lost from
/// the library are left out.
/// </summary>
public sealed class LibrarySnapshot
{
    private readonly Dictionary<string, LibraryPhoto> _liveVideos;
    private readonly HashSet<string> _partOfLivePhoto;

    private LibrarySnapshot(IReadOnlyList<LibraryPhoto> photos, IReadOnlyList<LibraryPhoto> found)
    {
        Photos = photos;
        Found = found;
        _liveVideos = LivePhotos.Pair(photos).Concat(LivePhotos.Pair(found)).ToDictionary(StringComparer.Ordinal);
        _partOfLivePhoto = _liveVideos.Values.Select(v => v.File.Fingerprint).ToHashSet(StringComparer.Ordinal);
    }

    public static LibrarySnapshot Empty { get; } = new([], []);

    /// <summary>The photos Kadri looks after, newest first, those without a date last.</summary>
    public IReadOnlyList<LibraryPhoto> Photos { get; }

    /// <summary>Files that were in the folder already and are not backed up, unless the user asked for them to be included.</summary>
    public IReadOnlyList<LibraryPhoto> Found { get; }

    /// <summary><see cref="Photos"/> as people count them: a Live Photo is one, not a photo and a video.</summary>
    public IEnumerable<LibraryPhoto> Items => Photos.Where(p => !IsPartOfLivePhoto(p));

    public DateTime? LastPhotosUploadUtc { get; private init; }

    public DateTime? LastDriveCopyUtc { get; private init; }

    /// <summary>When something was last imported from each phone, by <see cref="Phones.IPhone.Id"/>.</summary>
    public IReadOnlyDictionary<string, DateTime> LastPhoneImportsUtc { get; private init; } = new Dictionary<string, DateTime>();

    public IEnumerable<LibraryPhoto> NotInPhotos => Photos.Where(p => !p.InPhotos);

    public IEnumerable<LibraryPhoto> NotInDrive => Photos.Where(p => !p.InDrive);

    public IEnumerable<LibraryPhoto> NeedsDate => Photos.Where(p => p.NeedsDate);

    /// <summary>The short video of a Live Photo, or null when <paramref name="photo"/> is none.</summary>
    public LibraryPhoto? LiveVideoOf(LibraryPhoto photo) => _liveVideos.GetValueOrDefault(photo.File.Fingerprint);

    /// <summary>True when <paramref name="test"/> holds for the photo and, for a Live Photo, for its video too.</summary>
    public bool Whole(LibraryPhoto photo, Func<LibraryPhoto, bool> test) => test(photo) && (LiveVideoOf(photo) is not { } video || test(video));

    /// <summary>True for the video of a Live Photo: it is shown with its photo and not by itself.</summary>
    public bool IsPartOfLivePhoto(LibraryPhoto video) => _partOfLivePhoto.Contains(video.File.Fingerprint);

    /// <param name="includeFound">Treat files that are <see cref="LibraryIndex.FoundInLibrary"/> like all others.</param>
    public static LibrarySnapshot Load(LibraryPaths library, bool includeFound)
    {
        if (!File.Exists(library.IndexFile))
        {
            return Empty;
        }

        using var index = LibraryIndex.Open(library);
        var all = index.Photos()
            .OrderByDescending(p => p.Date.HasValue)
            .ThenByDescending(p => p.Date)
            .ThenBy(p => p.File.LibraryPath, StringComparer.OrdinalIgnoreCase)
            .ToLookup(p => includeFound || p.File.SourceName != LibraryIndex.FoundInLibrary);
        return new LibrarySnapshot([.. all[true]], [.. all[false]])
        {
            LastPhotosUploadUtc = index.LastUpload(UploadTargets.GooglePhotos),
            LastDriveCopyUtc = index.LastUpload(UploadTargets.GoogleDrive),
            LastPhoneImportsUtc = index.LastPhoneImports(),
        };
    }

    /// <summary>One photo from this day in each of the latest earlier years.</summary>
    public IReadOnlyList<LibraryPhoto> OnThisDay(DateTime today, int years) =>
        [.. Photos
            .Where(p => p.HasDay && p.Date is { } d && d.Month == today.Month && d.Day == today.Day && d.Year < today.Year)
            .GroupBy(p => p.Date!.Value.Year)
            .OrderByDescending(g => g.Key)
            .Take(years)
            .Select(g => g.OrderBy(p => p.IsVideo).First())];
}
