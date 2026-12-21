using System.Globalization;
using System.Text.RegularExpressions;

namespace Kadri.Core.Dates;

/// <summary>
/// Reads the date from file names that phones and apps write, for example
/// <c>IMG_20190712_143005.jpg</c>, <c>IMG-20190712-WA0001.jpg</c>,
/// <c>Screenshot_2021-05-03-10-11-12.png</c> and <c>PXL_20230101_120000123.jpg</c>.
/// </summary>
public static partial class FileNameDateParser
{
    // 20190712_143005, VID_20190712_143005, PXL_20230101_120000123 (milliseconds after the seconds).
    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})(?<mo>\d{2})(?<d>\d{2})[_-](?<h>\d{2})(?<mi>\d{2})(?<s>\d{2})(?:\d{1,3})?(?!\d)")]
    private static partial Regex CompactDateTime();

    // 2021-05-03-10-11-12, 2021-05-03_10.11.12, 2021-05-03 10.11.12
    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})-(?<mo>\d{2})-(?<d>\d{2})[-_ ](?<h>\d{2})[-.](?<mi>\d{2})[-.](?<s>\d{2})(?!\d)")]
    private static partial Regex DashedDateTime();

    // 20190712 (IMG-20190712-WA0001) or 2019-07-12, date only.
    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})(?<sep>-?)(?<mo>\d{2})\k<sep>(?<d>\d{2})(?!\d)")]
    private static partial Regex DateOnly();

    /// <summary>Returns the date in the file name, or null when there is no valid date between 1980 and <paramref name="nowLocal"/>.</summary>
    public static DateTime? Parse(string fileName, DateTime nowLocal)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        return FirstValid(CompactDateTime(), name, nowLocal, withTime: true)
            ?? FirstValid(DashedDateTime(), name, nowLocal, withTime: true)
            ?? FirstValid(DateOnly(), name, nowLocal, withTime: false);
    }

    private static DateTime? FirstValid(Regex regex, string name, DateTime nowLocal, bool withTime)
    {
        foreach (Match m in regex.Matches(name))
        {
            if (TryBuild(m, withTime, out var value) && DateRules.IsPlausible(value, nowLocal))
            {
                return value;
            }
        }

        return null;
    }

    private static bool TryBuild(Match m, bool withTime, out DateTime value)
    {
        value = default;
        int year = Number(m, "y"), month = Number(m, "mo"), day = Number(m, "d");
        if (month is < 1 or > 12 || day < 1 || year < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        int hour = 0, minute = 0, second = 0;
        if (withTime)
        {
            hour = Number(m, "h");
            minute = Number(m, "mi");
            second = Number(m, "s");
            if (hour > 23 || minute > 59 || second > 59)
            {
                return false;
            }
        }

        value = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        return true;
    }

    private static int Number(Match m, string group) => int.Parse(m.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
}
