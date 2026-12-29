using Kadri.App.Localization;
using Kadri.Core.Library;

namespace Kadri.App.ViewModels;

/// <summary>A place in the six columns of the photo wall.</summary>
public readonly record struct PhotoCell(int Column, int Row, int Columns = 1, int Rows = 1);

/// <summary>A photo on the wall.</summary>
/// <param name="LiveVideoPath">The short video of a Live Photo.</param>
public sealed record PhotoTile(LibraryPhoto Photo, string FullPath, bool ShowNotBackedUp, string? LiveVideoPath = null)
{
    public string Name => Path.GetFileName(FullPath);
}

/// <summary>A month's title or a band of photos: what the list on the Library screen is made of.</summary>
public abstract record TimelineRow;

public sealed record MonthRow(DateTime? Month, int Count) : TimelineRow
{
    public string Title
    {
        get
        {
            var loc = Loc.Instance;
            var title = Month?.ToString(loc["FormatMonthYear"], loc.Culture) ?? loc["WithoutDate"];
            return char.ToUpper(title[0], loc.Culture) + title[1..];
        }
    }

    public string CountText => Loc.Instance.Plural("Photos", Count);
}

public sealed record PhotoBand(IReadOnlyList<PhotoTile> Photos, IReadOnlyList<PhotoCell> Cells) : TimelineRow;

/// <param name="Row">The first row of that year in the list.</param>
public sealed record YearMark(int Year, int Count, int Row);

/// <summary>
/// Lays photos out by month in bands of up to seven, with a large one in every band (PLAN.md section 2). Only the bands
/// on screen are drawn, so a library of any size opens at once.
/// </summary>
public static class Timeline
{
    private static readonly PhotoCell[] LargeLeft = [new(0, 0, 2, 2), new(2, 0), new(3, 0), new(4, 0, 2), new(2, 1), new(3, 1), new(4, 1, 2)];
    private static readonly PhotoCell[] LargeRight = [new(0, 0, 2), new(2, 0), new(3, 0), new(4, 0, 2, 2), new(0, 1), new(1, 1), new(2, 1, 2)];

    /// <summary>For the end of a month: one row, by the number of photos left.</summary>
    private static readonly PhotoCell[][] Last =
    [
        [],
        [new(0, 0, 2)],
        [new(0, 0, 2), new(2, 0, 2)],
        [new(0, 0, 2), new(2, 0, 2), new(4, 0, 2)],
        [new(0, 0, 2), new(2, 0), new(3, 0), new(4, 0, 2)],
        [new(0, 0, 2), new(2, 0), new(3, 0), new(4, 0), new(5, 0)],
        [new(0, 0), new(1, 0), new(2, 0), new(3, 0), new(4, 0), new(5, 0)],
    ];

    /// <param name="photos">Newest first, those without a date last, as <see cref="LibrarySnapshot"/> gives them.</param>
    public static (IReadOnlyList<TimelineRow> Rows, IReadOnlyList<YearMark> Years) Build(IEnumerable<PhotoTile> photos)
    {
        var rows = new List<TimelineRow>();
        var years = new List<YearMark>();
        var bands = 0;
        foreach (var month in photos.GroupBy(p => p.Photo.Date is { } d ? new DateTime(d.Year, d.Month, 1) : (DateTime?)null))
        {
            var tiles = month.ToList();
            if (month.Key is { } date)
            {
                if (years.Count > 0 && years[^1].Year == date.Year)
                {
                    years[^1] = years[^1] with { Count = years[^1].Count + tiles.Count };
                }
                else
                {
                    years.Add(new YearMark(date.Year, tiles.Count, rows.Count));
                }
            }

            rows.Add(new MonthRow(month.Key, tiles.Count));
            foreach (var band in tiles.Chunk(LargeLeft.Length))
            {
                rows.Add(new PhotoBand(band, band.Length < LargeLeft.Length ? Last[band.Length] : bands++ % 2 == 0 ? LargeLeft : LargeRight));
            }
        }

        return (rows, years);
    }
}
