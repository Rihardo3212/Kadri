using System.Text.RegularExpressions;

namespace Kadri.Core.Library;

/// <summary>
/// An iPhone saves a Live Photo as two files, <c>IMG_0001.HEIC</c> and <c>IMG_0001.MOV</c>. Both are kept and backed up;
/// this finds which belong together, so that the library can show them as one.
/// </summary>
public static partial class LivePhotos
{
    private static readonly string[] PhotoTypes = [".heic", ".heif", ".jpg", ".jpeg"];
    private static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan QuarterHour = TimeSpan.FromMinutes(15);

    /// <summary>The widest gap between two time zones.</summary>
    private static readonly TimeSpan MostZones = TimeSpan.FromHours(26);

    /// <returns>The video of each Live Photo, by the photo's fingerprint.</returns>
    public static IReadOnlyDictionary<string, LibraryPhoto> Pair(IEnumerable<LibraryPhoto> photos)
    {
        var pairs = new Dictionary<string, LibraryPhoto>(StringComparer.Ordinal);
        foreach (var sameName in photos
            .Where(p => p.HasDay && (IsMov(p) || IsPhoto(p)))
            .GroupBy(p => (BaseName(p).ToUpperInvariant(), p.File.SourceName)))
        {
            var stills = sameName.Where(IsPhoto).ToList();
            foreach (var video in stills.Count == 0 ? [] : sameName.Where(IsMov))
            {
                // Names start again after IMG_9999, so the time decides. The nearest first, for a photo without a zone.
                var still = stills
                    .Where(s => !pairs.ContainsKey(s.File.Fingerprint) && IsSameMoment(s.Date!.Value, video.Date!.Value))
                    .MinBy(s => (s.Date!.Value - video.Date!.Value).Duration());
                if (still is not null)
                {
                    pairs[still.File.Fingerprint] = video;
                }
            }
        }

        return pairs;
    }

    /// <summary>
    /// A photo has the local time of where it was taken and a video only UTC, which Kadri turns into this PC's time. On a
    /// journey the two differ by the time zone: whole quarters of an hour.
    /// </summary>
    internal static bool IsSameMoment(DateTime photo, DateTime video)
    {
        var apart = video - photo;
        var rest = apart - (Math.Round(apart / QuarterHour) * QuarterHour);
        return apart.Duration() <= MostZones + SameMoment && rest.Duration() <= SameMoment;
    }

    private static bool IsMov(LibraryPhoto p) => p.File.LibraryPath.EndsWith(".mov", StringComparison.OrdinalIgnoreCase);

    private static bool IsPhoto(LibraryPhoto p) => PhotoTypes.Contains(Path.GetExtension(p.File.LibraryPath), StringComparer.OrdinalIgnoreCase);

    /// <summary>Without the " (1)" a second file of that name gets.</summary>
    private static string BaseName(LibraryPhoto p) => NumberedName().Replace(Path.GetFileNameWithoutExtension(p.File.LibraryPath), "");

    [GeneratedRegex(@" \(\d+\)$")]
    private static partial Regex NumberedName();
}
