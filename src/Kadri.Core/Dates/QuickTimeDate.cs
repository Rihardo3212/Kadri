namespace Kadri.Core.Dates;

/// <summary>
/// MP4/MOV store their creation time as seconds since 1904-01-01 UTC. Kadri sorts by local time.
/// </summary>
public static class QuickTimeDate
{
    public static readonly DateTime Epoch = new(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly ulong MaxSeconds = (ulong)(DateTime.MaxValue - Epoch).TotalSeconds;

    /// <summary>
    /// Converts raw seconds since 1904 to local time in <paramref name="zone"/>. Returns null for 0
    /// (not set), dates before 1980 and dates after <paramref name="nowLocal"/>.
    /// </summary>
    public static DateTime? FromSeconds(ulong secondsSince1904, TimeZoneInfo zone, DateTime nowLocal)
    {
        if (secondsSince1904 == 0 || secondsSince1904 > MaxSeconds)
        {
            return null;
        }

        return FromUtc(Epoch.AddSeconds(secondsSince1904), zone, nowLocal);
    }

    /// <summary>Converts a creation time that is already a <see cref="DateTime"/> in UTC.</summary>
    public static DateTime? FromUtc(DateTime utc, TimeZoneInfo zone, DateTime nowLocal)
    {
        utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        if (utc <= Epoch)
        {
            return null;
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        return DateRules.Plausible(local, nowLocal);
    }
}
