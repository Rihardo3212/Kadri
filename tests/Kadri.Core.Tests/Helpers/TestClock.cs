namespace Kadri.Core.Tests.Helpers;

/// <summary>A clock stuck at a fixed time and a fixed time zone, so tests don't depend on the PC.</summary>
public sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
{
    /// <summary>"Today" in every test: 21 December 2026, 12:00 UTC.</summary>
    public static readonly DateTimeOffset DefaultNow = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <summary>UTC+2 all year, no daylight saving.</summary>
    public static readonly TimeZoneInfo PlusTwo = TimeZoneInfo.CreateCustomTimeZone("Kadri Test +2", TimeSpan.FromHours(2), "Test +2", "Test +2");

    public TestClock()
        : this(DefaultNow)
    {
    }

    public DateTimeOffset Now { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => Now;

    /// <summary>Now in <see cref="PlusTwo"/>, as the engine sees it.</summary>
    public DateTime LocalNow => Now.UtcDateTime.AddHours(2);
}
