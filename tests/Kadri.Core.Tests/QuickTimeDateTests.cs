using Kadri.Core.Dates;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public class QuickTimeDateTests
{
    private static readonly DateTime Now = new TestClock().LocalNow;

    [Fact]
    public void Converts_seconds_since_1904_utc_to_local_time()
    {
        var seconds = TestFiles.SecondsSince1904(new DateTime(2019, 7, 12, 12, 30, 5, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2019, 7, 12, 14, 30, 5), QuickTimeDate.FromSeconds(seconds, TestClock.PlusTwo, Now));
    }

    [Fact]
    public void Utc_midnight_can_be_the_previous_day_locally()
    {
        var minusFive = TimeZoneInfo.CreateCustomTimeZone("Test -5", TimeSpan.FromHours(-5), "Test -5", "Test -5");
        var seconds = TestFiles.SecondsSince1904(new DateTime(2020, 1, 1, 2, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2019, 12, 31, 21, 0, 0), QuickTimeDate.FromSeconds(seconds, minusFive, Now));
    }

    [Fact]
    public void Follows_daylight_saving_in_riga()
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Riga", out var riga))
        {
            Assert.Skip("Time zone Europe/Riga is not available on this machine.");
        }

        var winter = TestFiles.SecondsSince1904(new DateTime(2020, 1, 15, 10, 0, 0, DateTimeKind.Utc));
        var summer = TestFiles.SecondsSince1904(new DateTime(2020, 7, 15, 10, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2020, 1, 15, 12, 0, 0), QuickTimeDate.FromSeconds(winter, riga, Now));
        Assert.Equal(new DateTime(2020, 7, 15, 13, 0, 0), QuickTimeDate.FromSeconds(summer, riga, Now));
    }

    [Fact]
    public void Zero_means_not_set()
    {
        Assert.Null(QuickTimeDate.FromSeconds(0, TestClock.PlusTwo, Now));
    }

    [Fact]
    public void Ignores_dates_before_1980()
    {
        var seconds = TestFiles.SecondsSince1904(new DateTime(1979, 12, 31, 12, 0, 0, DateTimeKind.Utc));

        Assert.Null(QuickTimeDate.FromSeconds(seconds, TestClock.PlusTwo, Now));
    }

    [Fact]
    public void Ignores_dates_in_the_future()
    {
        var seconds = TestFiles.SecondsSince1904(new DateTime(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc));

        Assert.Null(QuickTimeDate.FromSeconds(seconds, TestClock.PlusTwo, Now));
    }

    [Fact]
    public void Ignores_values_too_large_for_a_date()
    {
        Assert.Null(QuickTimeDate.FromSeconds(ulong.MaxValue, TestClock.PlusTwo, Now));
    }
}
