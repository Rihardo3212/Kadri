namespace Kadri.Core.Dates;

/// <summary>Where a photo's date came from (PLAN.md 5.3), in order of trust.</summary>
public enum DateSource
{
    None,
    Exif,
    Video,
    FileName,
    FileModified,
}

/// <summary>The date a photo or video was taken, in local time, or no date.</summary>
public readonly record struct DateTaken(DateTime? Value, DateSource Source)
{
    public static DateTaken Unknown { get; } = new(null, DateSource.None);

    public bool HasValue => Value.HasValue;
}
