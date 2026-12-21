using Kadri.Core.Dates;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public class FileNameDateParserTests
{
    private static readonly DateTime Now = new TestClock().LocalNow;

    [Theory]
    [InlineData("IMG_20190712_143005.jpg", 2019, 7, 12, 14, 30, 5)]
    [InlineData("IMG-20190712-WA0001.jpg", 2019, 7, 12, 0, 0, 0)]
    [InlineData("Screenshot_2021-05-03-10-11-12.png", 2021, 5, 3, 10, 11, 12)]
    [InlineData("PXL_20230101_120000123.jpg", 2023, 1, 1, 12, 0, 0)]
    [InlineData("VID_20200229_235959.mp4", 2020, 2, 29, 23, 59, 59)]
    [InlineData("VID-20180101-WA0003.mp4", 2018, 1, 1, 0, 0, 0)]
    [InlineData("Screenshot_20210503-101112.png", 2021, 5, 3, 10, 11, 12)]
    [InlineData("2019-07-12 14.30.05.jpg", 2019, 7, 12, 14, 30, 5)]
    [InlineData("IMG_20190712_256000.jpg", 2019, 7, 12, 0, 0, 0)] // invalid time: date only
    public void Reads_dates_phones_and_apps_write(string name, int y, int mo, int d, int h, int mi, int s)
    {
        Assert.Equal(new DateTime(y, mo, d, h, mi, s), FileNameDateParser.Parse(name, Now));
    }

    [Theory]
    [InlineData("DSC01234.JPG")]
    [InlineData("IMG_1234.HEIC")]
    [InlineData("photo_20191345.jpg")] // month 13
    [InlineData("IMG_20190230_120000.jpg")] // 30 February
    [InlineData("IMG_19790712_143005.jpg")] // before 1980
    [InlineData("IMG_20270101_120000.jpg")] // in the future
    [InlineData("1562934605123.jpg")] // a long number, not a date
    [InlineData("holiday.jpg")]
    public void Ignores_names_without_a_valid_date(string name)
    {
        Assert.Null(FileNameDateParser.Parse(name, Now));
    }
}
