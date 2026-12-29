using Kadri.Core.Dates;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class LivePhotosTests : IDisposable
{
    private static readonly DateTime Noon = new(2024, 7, 12, 12, 0, 0);
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private static LibraryPhoto File(string path, DateTime? date, string source = "Anna's iPhone", DateSource dateSource = DateSource.Exif) =>
        new(new IndexedFile(path, path, 1, date, dateSource, source, default), false, false);

    private static string[] Pairs(params LibraryPhoto[] photos) =>
        [.. LivePhotos.Pair(photos).Select(p => $"{p.Key} + {p.Value.File.LibraryPath}").Order(StringComparer.Ordinal)];

    [Fact]
    public void A_photo_and_a_video_with_one_name_and_moment_belong_together()
    {
        Assert.Equal(["2024/IMG_0001.HEIC + 2024/IMG_0001.MOV"], Pairs(File("2024/IMG_0001.HEIC", Noon), File("2024/IMG_0001.MOV", Noon.AddSeconds(-2))));
        Assert.Equal(["a/IMG_0001.JPG + a/img_0001.mov"], Pairs(File("a/IMG_0001.JPG", Noon), File("a/img_0001.mov", Noon)));
    }

    [Fact]
    public void Anything_else_stays_apart()
    {
        Assert.Empty(Pairs(File("a/IMG_0001.HEIC", Noon), File("a/IMG_0002.MOV", Noon)));
        Assert.Empty(Pairs(File("a/IMG_0001.HEIC", Noon), File("a/IMG_0001.MOV", Noon.AddMinutes(7))));
        Assert.Empty(Pairs(File("a/IMG_0001.HEIC", Noon), File("a/IMG_0001.MOV", Noon.AddDays(3))));
        Assert.Empty(Pairs(File("a/IMG_0001.HEIC", Noon), File("a/IMG_0001.MOV", Noon, "Peter's iPhone")));
        Assert.Empty(Pairs(File("a/IMG_0001.HEIC", Noon), File("a/IMG_0001.MP4", Noon)));
        Assert.Empty(Pairs(File("a/IMG_0001.PNG", Noon), File("a/IMG_0001.MOV", Noon)));
        Assert.Empty(Pairs(File("a/IMG_0001.HEIC", null), File("a/IMG_0001.MOV", null)));
        Assert.Empty(Pairs(File("a/IMG_0001.HEIC", Noon, dateSource: DateSource.Manual), File("a/IMG_0001.MOV", Noon, dateSource: DateSource.Manual)));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(60 * 7, true)] // Taken in New York, sorted in Riga.
    [InlineData((60 * 3) + 45, true)] // Nepal.
    [InlineData(-60 * 11, true)]
    [InlineData((60 * 3) + 40, false)]
    [InlineData(60 * 27, false)]
    public void A_photo_from_another_time_zone_finds_its_video(int minutes, bool expected)
    {
        Assert.Equal(expected, LivePhotos.IsSameMoment(Noon, Noon.AddMinutes(minutes).AddSeconds(3)));
        Assert.Equal(expected, LivePhotos.IsSameMoment(Noon, Noon.AddMinutes(minutes).AddSeconds(-3)));
    }

    [Fact]
    public void Numbered_names_go_by_the_time()
    {
        // Two photos named IMG_0001 in one month: the numbers of the photo and of its video need not match.
        Assert.Equal(
            ["a/IMG_0001 (1).HEIC + a/IMG_0001.MOV"],
            Pairs(File("a/IMG_0001.HEIC", Noon.AddDays(-9)), File("a/IMG_0001 (1).HEIC", Noon), File("a/IMG_0001.MOV", Noon)));
    }

    [Fact]
    public void A_video_belongs_to_one_photo_only()
    {
        Assert.Single(Pairs(File("a/IMG_0001.HEIC", Noon), File("a/IMG_0001.JPG", Noon), File("a/IMG_0001.MOV", Noon)));
        Assert.Single(Pairs(File("a/IMG_0001.HEIC", Noon), File("a/IMG_0001.MOV", Noon), File("a/IMG_0001 (1).MOV", Noon)));
    }

    [Fact]
    public void The_library_counts_a_live_photo_once_and_calls_it_backed_up_when_both_files_are()
    {
        var phone = _temp.Folder("phone");
        TestFiles.Write(phone, "IMG_0001.JPG", TestFiles.Jpeg(original: "2024:07:12 12:00:00", seed: 1));
        TestFiles.Write(phone, "IMG_0001.MOV", TestFiles.QuickTime(TestFiles.SecondsSince1904(new DateTime(2024, 7, 12, 10, 0, 1, DateTimeKind.Utc)), "qt  "));
        TestFiles.Write(phone, "IMG_0002.MOV", TestFiles.QuickTime(TestFiles.SecondsSince1904(new DateTime(2024, 7, 13, 10, 0, 1, DateTimeKind.Utc)), "qt  ", seed: 2));
        var library = new LibraryPaths(_temp.Combine("Photos"));
        new Importer(library.Root, null, new TestClock(), TestClock.PlusTwo).Import([new ImportSource(phone, "iPhone")]);

        var before = LibrarySnapshot.Load(library, includeFound: false);
        var live = before.Photos.Single(p => !p.IsVideo);
        using (var index = LibraryIndex.Open(library))
        {
            index.AddUpload(live.File.Fingerprint, UploadTargets.GooglePhotos, "id", null, DateTime.UtcNow);
        }

        var after = LibrarySnapshot.Load(library, includeFound: false);

        Assert.Equal((3, 2), (before.Photos.Count, before.Items.Count()));
        Assert.EndsWith("IMG_0001.MOV", before.LiveVideoOf(live)!.File.LibraryPath, StringComparison.Ordinal);
        Assert.False(after.Whole(after.Photos.Single(p => !p.IsVideo), p => p.InPhotos));
    }
}
