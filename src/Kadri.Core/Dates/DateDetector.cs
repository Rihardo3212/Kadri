using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.QuickTime;
using MetadataExtractor.Util;

namespace Kadri.Core.Dates;

/// <summary>
/// Finds when a photo or video was taken (PLAN.md 5.3): the EXIF date taken, then the video creation time,
/// then the file name, then the EXIF change date, then (only if turned on) the file's modified date.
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

        if (FromExif(directories, TakenTags, now) is { } exif)
        {
            return new DateTaken(exif, DateSource.Exif);
        }

        if (FromVideo(directories, now) is { } video)
        {
            return new DateTaken(video, DateSource.Video);
        }

        // Photo editors overwrite the EXIF change date, so the file name knows better. On the same day it adds the time.
        var changed = FromExif(directories, ChangedTag, now);
        if (FileNameDateParser.Parse(Path.GetFileName(path), now) is { } fromName && changed?.Date != fromName.Date)
        {
            return new DateTaken(fromName, DateSource.FileName);
        }

        if (changed is { } exifChanged)
        {
            return new DateTaken(exifChanged, DateSource.Exif);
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
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return ReadMetadata(stream);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Unknown format or a damaged file: fall back to the file name.
            return [];
        }
    }

    /// <summary>
    /// MKV, WebM and AVI are left out: they have no date that Kadri uses, and MetadataExtractor visits every part of a film
    /// to find that out, which takes 10 seconds for 2 GB on a hard disk.
    /// </summary>
    internal static IReadOnlyList<MetadataExtractor.Directory> ReadMetadata(Stream stream)
    {
        if (FileTypeDetector.DetectFileType(stream) is FileType.Ebml or FileType.Mkv or FileType.WebM or FileType.Avi)
        {
            return [];
        }

        stream.Position = 0;
        return ImageMetadataReader.ReadMetadata(stream);
    }

    private static readonly (Type Directory, int Tag)[] TakenTags =
    [
        (typeof(ExifSubIfdDirectory), ExifDirectoryBase.TagDateTimeOriginal),
        (typeof(ExifSubIfdDirectory), ExifDirectoryBase.TagDateTimeDigitized),
    ];

    private static readonly (Type Directory, int Tag)[] ChangedTag = [(typeof(ExifIfd0Directory), ExifDirectoryBase.TagDateTime)];

    private static DateTime? FromExif(
        IReadOnlyList<MetadataExtractor.Directory> directories,
        (Type Directory, int Tag)[] order,
        DateTime now)
    {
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
