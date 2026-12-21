using System.Globalization;
using Kadri.Core.Sorting;

namespace Kadri.Core.Tests;

public class LibraryLayoutTests
{
    private static readonly DateTime Date = new(2019, 7, 12, 14, 30, 5);

    [Fact]
    public void Default_folder_is_year_and_year_month()
    {
        Assert.Equal(Path.Combine("2019", "2019-07"), LibraryLayout.RelativeFolder(Date, new LayoutOptions()));
    }

    [Fact]
    public void Year_only()
    {
        Assert.Equal("2019", LibraryLayout.RelativeFolder(Date, new LayoutOptions { Folders = FolderStyle.Year }));
    }

    [Theory]
    [InlineData("en", "07 July")]
    [InlineData("lv", "07 Jūlijs")]
    public void Month_names_follow_the_language(string culture, string expected)
    {
        var options = new LayoutOptions { Folders = FolderStyle.YearMonthName, MonthNameCulture = CultureInfo.GetCultureInfo(culture) };

        Assert.Equal(Path.Combine("2019", expected), LibraryLayout.RelativeFolder(Date, options));
    }

    [Fact]
    public void No_date_goes_to_the_no_date_folder()
    {
        Assert.Equal("_No date", LibraryLayout.RelativeFolder(null, new LayoutOptions()));
    }

    [Fact]
    public void Keeps_original_names_by_default()
    {
        Assert.Equal("IMG_1234.HEIC", LibraryLayout.FileName(Path.Combine("phone", "IMG_1234.HEIC"), Date, new LayoutOptions()));
    }

    [Fact]
    public void Renames_to_date_and_time_when_asked()
    {
        var options = new LayoutOptions { Naming = FileNaming.DateTime };

        Assert.Equal("2019-07-12 14.30.05.HEIC", LibraryLayout.FileName("IMG_1234.HEIC", Date, options));
        Assert.Equal("IMG_1234.HEIC", LibraryLayout.FileName("IMG_1234.HEIC", null, options));
    }
}
