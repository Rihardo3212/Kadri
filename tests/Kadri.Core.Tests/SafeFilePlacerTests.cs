using Kadri.Core.Duplicates;
using Kadri.Core.Sorting;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class SafeFilePlacerTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Source => _temp.Folder("source");

    private string Target => _temp.Combine("library", "2019", "2019-07");

    [Fact]
    public void Copies_through_a_part_file_and_keeps_the_source()
    {
        var content = TestFiles.Random(300_000, seed: 1);
        var source = TestFiles.Write(Source, "IMG_1.jpg", content);
        var modified = new DateTime(2019, 7, 12, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, modified);

        var result = SafeFilePlacer.Place(source, Fingerprint.Compute(source), Target, "IMG_1.jpg", move: false);

        Assert.Equal(new PlaceResult(PlaceOutcome.Placed, Path.Combine(Target, "IMG_1.jpg")), result);
        Assert.Equal(content, File.ReadAllBytes(result.Path));
        Assert.Equal(content, File.ReadAllBytes(source));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(result.Path));
        Assert.Empty(Directory.GetFiles(Target, "*.part"));
    }

    [Fact]
    public void Identical_file_with_the_same_name_is_skipped()
    {
        var content = TestFiles.Random(1000, seed: 1);
        var source = TestFiles.Write(Source, "IMG_1.jpg", content);
        var existing = TestFiles.Write(Target, "IMG_1.jpg", content);

        var result = SafeFilePlacer.Place(source, Fingerprint.Compute(source), Target, "IMG_1.jpg", move: false);

        Assert.Equal(new PlaceResult(PlaceOutcome.AlreadyThere, existing), result);
        Assert.Single(Directory.GetFiles(Target));
    }

    [Fact]
    public void Different_file_with_the_same_name_gets_a_number_and_nothing_is_overwritten()
    {
        var first = TestFiles.Write(Target, "IMG_1.jpg", TestFiles.Random(1000, seed: 1));
        var second = TestFiles.Write(Target, "IMG_1 (1).jpg", TestFiles.Random(1000, seed: 2));
        var firstBefore = File.ReadAllBytes(first);
        var secondBefore = File.ReadAllBytes(second);
        var source = TestFiles.Write(Source, "IMG_1.jpg", TestFiles.Random(1000, seed: 3));

        var result = SafeFilePlacer.Place(source, Fingerprint.Compute(source), Target, "IMG_1.jpg", move: false);

        Assert.Equal(new PlaceResult(PlaceOutcome.Placed, Path.Combine(Target, "IMG_1 (2).jpg")), result);
        Assert.Equal(firstBefore, File.ReadAllBytes(first));
        Assert.Equal(secondBefore, File.ReadAllBytes(second));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(result.Path));
    }

    [Fact]
    public void Identical_file_under_a_numbered_name_is_skipped()
    {
        var content = TestFiles.Random(1000, seed: 3);
        TestFiles.Write(Target, "IMG_1.jpg", TestFiles.Random(1000, seed: 1));
        var numbered = TestFiles.Write(Target, "IMG_1 (1).jpg", content);
        var source = TestFiles.Write(Source, "IMG_1.jpg", content);

        var result = SafeFilePlacer.Place(source, Fingerprint.Compute(source), Target, "IMG_1.jpg", move: false);

        Assert.Equal(new PlaceResult(PlaceOutcome.AlreadyThere, numbered), result);
        Assert.Equal(2, Directory.GetFiles(Target).Length);
    }

    [Fact]
    public void Leftover_part_file_from_a_stopped_copy_is_replaced()
    {
        var content = TestFiles.Random(1000, seed: 1);
        var source = TestFiles.Write(Source, "IMG_1.jpg", content);
        TestFiles.Write(Target, "IMG_1.jpg.part", TestFiles.Random(10, seed: 9));

        var result = SafeFilePlacer.Place(source, Fingerprint.Compute(source), Target, "IMG_1.jpg", move: false);

        Assert.Equal(Path.Combine(Target, "IMG_1.jpg"), result.Path);
        Assert.Equal(content, File.ReadAllBytes(result.Path));
        Assert.False(File.Exists(result.Path + ".part"));
    }

    [Fact]
    public void Stopped_copy_leaves_nothing_behind()
    {
        var source = TestFiles.Write(Source, "IMG_1.jpg", TestFiles.Random(1000, seed: 1));
        var fingerprint = Fingerprint.Compute(source);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => SafeFilePlacer.Place(source, fingerprint, Target, "IMG_1.jpg", move: false, cts.Token));

        Assert.Empty(Directory.Exists(Target) ? Directory.GetFiles(Target) : []);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void Move_removes_the_source()
    {
        var content = TestFiles.Random(1000, seed: 1);
        var source = TestFiles.Write(Source, "IMG_1.jpg", content);

        var result = SafeFilePlacer.Place(source, Fingerprint.Compute(source), Target, "IMG_1.jpg", move: true);

        Assert.Equal(PlaceOutcome.Placed, result.Outcome);
        Assert.False(File.Exists(source));
        Assert.Equal(content, File.ReadAllBytes(result.Path));
    }

    [Fact]
    public void Move_never_overwrites_either()
    {
        var existing = TestFiles.Write(Target, "IMG_1.jpg", TestFiles.Random(1000, seed: 1));
        var before = File.ReadAllBytes(existing);
        var source = TestFiles.Write(Source, "IMG_1.jpg", TestFiles.Random(1000, seed: 2));

        var result = SafeFilePlacer.Place(source, Fingerprint.Compute(source), Target, "IMG_1.jpg", move: true);

        Assert.Equal(Path.Combine(Target, "IMG_1 (1).jpg"), result.Path);
        Assert.Equal(before, File.ReadAllBytes(existing));
    }
}
