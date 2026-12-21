using System.Globalization;
using Kadri.Core.Library;

namespace Kadri.Core.Sorting;

/// <summary>Decides where in the library a photo goes.</summary>
public static class LibraryLayout
{
    /// <summary>The folder relative to the library root, for example <c>2019\2019-07</c> or <c>_No date</c>.</summary>
    public static string RelativeFolder(DateTime? date, LayoutOptions options)
    {
        if (date is not { } d)
        {
            return LibraryPaths.NoDateFolderName;
        }

        var year = d.Year.ToString("D4", CultureInfo.InvariantCulture);
        return options.Folders switch
        {
            FolderStyle.Year => year,
            FolderStyle.YearMonthName => Path.Combine(year, MonthFolderName(d.Month, options.MonthNameCulture)),
            _ => Path.Combine(year, d.ToString("yyyy-MM", CultureInfo.InvariantCulture)),
        };
    }

    /// <summary>The file name in the library. Files without a date always keep their name.</summary>
    public static string FileName(string originalName, DateTime? date, LayoutOptions options)
    {
        var name = Path.GetFileName(originalName);
        if (options.Naming == FileNaming.DateTime && date is { } d)
        {
            return d.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + Path.GetExtension(name);
        }

        return name;
    }

    /// <summary><c>07 July</c> / <c>07 Jūlijs</c>.</summary>
    public static string MonthFolderName(int month, CultureInfo? culture)
    {
        culture ??= CultureInfo.GetCultureInfo("en");
        var monthName = culture.DateTimeFormat.GetMonthName(month);
        if (monthName.Length > 0)
        {
            monthName = char.ToUpper(monthName[0], culture) + monthName[1..];
        }

        return $"{month:D2} {monthName}";
    }
}
