using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.QuickTime;

namespace Kadri.Core.Dates;

/// <summary>
/// Finds when a photo or video was taken (PLAN.md 5.3): EXIF, then the video creation time,
/// then the file name, then (only if turned on) the file's modified date.
/// </summary>
public sealed class DateDetector
{
    private readonly bool _useModifiedDate;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _zone;

    public DateDetector(bool useModifiedDateFallback = false, TimeProvider? clock = null, TimeZoneInfo? zone = null)
    {
        _useModifiedDate = useModifiedDateFallback;
        _clock = clock ?? TimeProvider.System;
        _zone = zone ?? TimeZoneInfo.Local;
    }

    public DateTaken Detect(string path)
    {
        var now = NowLocal();
        var directories = ReadMetadata(path);

        if (FromExif(directories, now) is { } exif)
        {
            return new DateTaken(exif, DateSource.Exif);
        }

        if (FromVideo(directories, now) is { } video)
        {
            return new DateTaken(video, DateSource.Video);
        }

        if (FileNameDateParser.Parse(Path.GetFileName(path), now) is { } fromName)
        {
            return new DateTaken(fromName, DateSource.FileName);
        }

        if (_useModifiedDate && FromModified(path, now) is { } modified)
        {
            return new DateTaken(modified, DateSource.FileModified);
        }

        return DateTaken.Unknown;
    }

    private DateTime NowLocal() =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _zone).DateTime, DateTimeKind.Unspecified);

    private static IReadOnlyList<MetadataExtractor.Directory> ReadMetadata(string path)
    {
        try
        {
            return ImageMetadataReader.ReadMetadata(path);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Unknown format or a damaged file: fall back to the file name.
            return [];
        }
    }

    private static DateTime? FromExif(IReadOnlyList<MetadataExtractor.Directory> directories, DateTime now)
    {
        (Type Directory, int Tag)[] order =
        [
            (typeof(ExifSubIfdDirectory), ExifDirectoryBase.TagDateTimeOriginal),
            (typeof(ExifSubIfdDirectory), ExifDirectoryBase.TagDateTimeDigitized),
            (typeof(ExifIfd0Directory), ExifDirectoryBase.TagDateTime),
        ];

        foreach (var (type, tag) in order)
        {
            foreach (var dir in directories.Where(d => d.GetType() == type))
            {
                if (dir.TryGetDateTime(tag, out var value) && DateRules.Plausible(value, now) is { } ok)
                {
                    return ok;
                }
            }
        }

        return null;
    }

    private DateTime? FromVideo(IReadOnlyList<MetadataExtractor.Directory> directories, DateTime now)
    {
        foreach (var dir in directories.OfType<QuickTimeMovieHeaderDirectory>())
        {
            if (dir.TryGetDateTime(QuickTimeMovieHeaderDirectory.TagCreated, out var created)
                && QuickTimeDate.FromUtc(created, _zone, now) is { } local)
            {
                return local;
            }
        }

        return null;
    }

    private DateTime? FromModified(string path, DateTime now)
    {
        try
        {
            var utc = File.GetLastWriteTimeUtc(path);
            return DateRules.Plausible(TimeZoneInfo.ConvertTimeFromUtc(utc, _zone), now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
