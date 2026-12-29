using Kadri.Core;
using Kadri.Devices;
using MediaDevices;

namespace Kadri.App.Tests;

/// <summary>The MediaDevices library hands errors back inside an AggregateException; the import only knows IOException.</summary>
public class DeviceErrorsTests
{
    [Fact]
    public void DeviceErrorBecomesAnIOExceptionWithThePhonesName()
    {
        var error = Assert.Throws<IOException>(() => Run(new AggregateException("Exception inside ThreadSafeWorker", new MediaDeviceException("COM Error 0x8007001f"))));

        Assert.Equal("Anna's iPhone: COM Error 0x8007001f", error.Message);
    }

    [Fact]
    public void UnsupportedPreviewBecomesAnIOException() =>
        Assert.Throws<IOException>(() => Run(new NotSupportedException("no thumbnails")));

    [Fact]
    public void StopStaysAStop()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var stopped = Assert.Throws<OperationCanceledException>(() => Run(new AggregateException(new OperationCanceledException(cts.Token))));

        Assert.Equal(cts.Token, stopped.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullDriveIsStillRecognised(bool insideAggregate)
    {
        var full = new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));

        var error = Assert.Throws<IOException>(() => Run(insideAggregate ? new AggregateException(full) : full));

        Assert.True(DiskSpace.IsFull(error));
    }

    [Fact]
    public void MistakesInKadriAreNotHidden() =>
        Assert.Throws<ArgumentNullException>(() => Run(new ArgumentNullException("path")));

    private static void Run(Exception error) => DeviceErrors.Wrap<int>("Anna's iPhone", () => throw error);
}
