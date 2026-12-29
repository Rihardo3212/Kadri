using Kadri.Core.Backup;

namespace Kadri.Core.Tests;

public class BackupScheduleTests
{
    private static readonly DateTime Evening = new(2026, 12, 21, 20, 0, 0);

    [Fact]
    public void Off_is_never_due()
    {
        Assert.False(BackupSchedule.IsDue(AutoBackup.Off, null, Evening));
        Assert.False(BackupSchedule.IsDue(AutoBackup.Off, Evening.AddYears(-1), Evening));
    }

    [Theory]
    [InlineData(AutoBackup.Daily, 0, false)]
    [InlineData(AutoBackup.Daily, -1, false)] // An hour ago.
    [InlineData(AutoBackup.Daily, -21, true)] // Last night, later than now.
    [InlineData(AutoBackup.Daily, -240, true)]
    [InlineData(AutoBackup.Weekly, -24 * 6, false)]
    [InlineData(AutoBackup.Weekly, (-24 * 7) + 2, true)]
    [InlineData(AutoBackup.Daily, 24 * 40, true)] // The clock was wrong.
    public void Goes_by_days(AutoBackup every, int hours, bool expected) =>
        Assert.Equal(expected, BackupSchedule.IsDue(every, Evening.AddHours(hours), Evening));

    [Fact]
    public void The_first_time_is_now() => Assert.True(BackupSchedule.IsDue(AutoBackup.Weekly, null, Evening));
}
