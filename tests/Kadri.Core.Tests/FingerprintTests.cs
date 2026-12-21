using Kadri.Core.Duplicates;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class FingerprintTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(200_000)]
    public void Same_content_gives_the_same_fingerprint(int size)
    {
        var content = TestFiles.Random(size, seed: 7);
        var a = TestFiles.Write(_temp.Path, "a.jpg", content);
        var b = TestFiles.Write(_temp.Folder("other"), "b.jpg", content);

        Assert.Equal(Fingerprint.Compute(a), Fingerprint.Compute(b));
    }

    [Theory]
    [InlineData(100, 50)]
    [InlineData(100_000, 70_000)] // small file: the whole file counts
    [InlineData(200_000, 10)] // head
    [InlineData(200_000, 199_990)] // tail
    public void One_changed_byte_gives_a_different_fingerprint(int size, int changedByte)
    {
        var content = TestFiles.Random(size, seed: 7);
        var a = TestFiles.Write(_temp.Path, "a.jpg", content);
        content[changedByte] ^= 0xFF;
        var b = TestFiles.Write(_temp.Path, "b.jpg", content);

        Assert.NotEqual(Fingerprint.Compute(a), Fingerprint.Compute(b));
    }

    [Fact]
    public void Different_size_gives_a_different_fingerprint()
    {
        var content = TestFiles.Random(1000, seed: 7);
        var a = TestFiles.Write(_temp.Path, "a.jpg", content);
        var b = TestFiles.Write(_temp.Path, "b.jpg", [.. content, 0]);

        Assert.NotEqual(Fingerprint.Compute(a), Fingerprint.Compute(b));
    }

    [Fact]
    public void Large_files_are_identified_by_size_head_and_tail_only()
    {
        // Documents the trade-off in PLAN.md 5.4: only the first and last 64 KB are read.
        var content = TestFiles.Random(500_000, seed: 7);
        var a = TestFiles.Write(_temp.Path, "a.mp4", content);
        content[250_000] ^= 0xFF;
        var b = TestFiles.Write(_temp.Path, "b.mp4", content);

        Assert.Equal(Fingerprint.Compute(a), Fingerprint.Compute(b));
    }
}
