using System.Globalization;

namespace Kadri.Core.Sorting;

/// <summary>Folder style (PLAN.md 5.5).</summary>
public enum FolderStyle
{
    /// <summary><c>2019\2019-07</c> (default).</summary>
    YearMonth,

    /// <summary><c>2019\07 July</c> or <c>2019\07 Jūlijs</c>, in <see cref="LayoutOptions.MonthNameCulture"/>.</summary>
    YearMonthName,

    /// <summary><c>2019</c>.</summary>
    Year,
}

/// <summary>File naming (PLAN.md 5.5).</summary>
public enum FileNaming
{
    /// <summary>Keep the original name (default).</summary>
    Original,

    /// <summary><c>2019-07-12 14.30.05.jpg</c>.</summary>
    DateTime,
}

public sealed record LayoutOptions
{
    public FolderStyle Folders { get; init; } = FolderStyle.YearMonth;

    public FileNaming Naming { get; init; } = FileNaming.Original;

    /// <summary>Language for month names with <see cref="FolderStyle.YearMonthName"/>. Null uses English.</summary>
    public CultureInfo? MonthNameCulture { get; init; }
}
