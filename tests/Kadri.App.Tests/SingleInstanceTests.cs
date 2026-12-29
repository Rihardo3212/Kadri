using Kadri.App.Services;

namespace Kadri.App.Tests;

public class SingleInstanceTests
{
    [Fact]
    public void Starting_again_shows_the_first_one()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Named events are a Windows feature.");
        var shown = new SemaphoreSlim(0); // Not disposed: the thread that waits for the next start keeps it.
        Assert.SkipUnless(SingleInstance.TryStart(showOther: false), "Kadri is open on this PC.");
        SingleInstance.WhenStartedAgain(() => shown.Release());

        Assert.False(SingleInstance.TryStart(showOther: false)); // Started with Windows: stays quiet.
        Assert.False(shown.Wait(TimeSpan.FromMilliseconds(200)));

        Assert.False(SingleInstance.TryStart(showOther: true));
        Assert.True(shown.Wait(TimeSpan.FromSeconds(10)));
    }
}
