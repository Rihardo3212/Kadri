using Kadri.App.Localization;
using Kadri.App.ViewModels;
using Kadri.Core.Dates;
using Kadri.Core.Library;

namespace Kadri.App.Tests;

[Collection(nameof(LocTests))]
public class TimelineTests : IDisposable
{
    public void Dispose()
    {
        Loc.Instance.SetLanguage("en");
        GC.SuppressFinalize(this);
    }

    private static IEnumerable<PhotoTile> Photos(DateTime? date, int count) => Enumerable.Range(0, count).Select(i =>
    {
        var path = $"photo {i}.jpg";
        return new PhotoTile(new LibraryPhoto(new IndexedFile($"{date}-{i}", path, 1, date, DateSource.Exif, "", default), false, false), path, false);
    });

    [Fact]
    public void Every_photo_has_a_place_of_its_own_inside_the_six_columns()
    {
        for (var count = 1; count <= 40; count++)
        {
            var photos = Photos(new DateTime(2024, 7, 1), count).ToList();
            var bands = Timeline.Build(photos).Rows.OfType<PhotoBand>().ToList();

            Assert.Equal(photos, bands.SelectMany(b => b.Photos));
            foreach (var band in bands)
            {
                Assert.Equal(band.Photos.Count, band.Cells.Count);
                var taken = band.Cells
                    .SelectMany(c => Enumerable.Range(c.Column, c.Columns).SelectMany(x => Enumerable.Range(c.Row, c.Rows).Select(y => (x, y))))
                    .ToList();
                Assert.Equal(taken.Count, taken.Distinct().Count());
                Assert.All(taken, t => Assert.InRange(t.x, 0, 5));
            }
        }
    }

    [Fact]
    public void Years_point_at_their_first_month()
    {
        var (rows, years) = Timeline.Build(
        [
            .. Photos(new DateTime(2024, 7, 1), 9),
            .. Photos(new DateTime(2024, 2, 1), 1),
            .. Photos(new DateTime(2019, 5, 1), 3),
            .. Photos(null, 2),
        ]);

        Assert.Equal([2024, 2019], years.Select(y => y.Year));
        Assert.Equal([10, 3], years.Select(y => y.Count));
        Assert.All(years, y => Assert.Equal(y.Year, Assert.IsType<MonthRow>(rows[y.Row]).Month?.Year));
        Assert.Null(rows.OfType<MonthRow>().Last().Month);
    }

    [Theory]
    [InlineData("en", "July 2024")]
    [InlineData("lv", "2024. gada jūlijs")]
    public void Months_are_named_in_the_language_of_the_app(string language, string expected)
    {
        Loc.Instance.SetLanguage(language);
        Assert.Equal(expected, new MonthRow(new DateTime(2024, 7, 1), 1).Title);
    }

    [Theory]
    [InlineData(1, "1\u00A0MB")]
    [InlineData(214L * 1024 * 1024, "214\u00A0MB")]
    [InlineData(1434L * 1024 * 1024, "1.4\u00A0GB")]
    [InlineData(212L * 1024 * 1024 * 1024, "212\u00A0GB")]
    public void Sizes_are_short(long bytes, string expected)
    {
        Loc.Instance.SetLanguage("en");
        Assert.Equal(expected, Text.Size(bytes));
    }
}
