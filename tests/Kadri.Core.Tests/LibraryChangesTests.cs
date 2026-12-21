using Kadri.Core.Backup;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

/// <summary>What happens when people move, delete or add files in the library themselves.</summary>
public sealed class LibraryChangesTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly TestClock _clock = new();

    public void Dispose() => _temp.Dispose();

    private string Root => _temp.Combine("Photos");

    private LibraryPaths Library => new(Root);

    private ImportSummary Import(string folder) =>
        new Importer(Root, null, _clock, TestClock.PlusTwo).Import([new ImportSource(folder, "Camera")]);

    private ImportSummary Import(FakePhone phone) =>
        new ImportJob(new Importer(Root, null, _clock, TestClock.PlusTwo), _clock).Run([], [phone]);

    private string[] Files() =>
        [.. Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(Root, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("_kadri/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

    private IReadOnlyList<IndexedFile> Indexed()
    {
        using var index = LibraryIndex.Open(Library);
        return index.AllFiles();
    }

    private void MoveInLibrary(string from, string to)
    {
        var target = Path.Combine(Root, to);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(Path.Combine(Root, from), target);
    }

    [Fact]
    public void A_photo_lost_from_the_library_can_be_imported_again()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);
        File.Delete(Path.Combine(Root, "2019", "2019-07", "IMG_20190712_143005.jpg"));

        var summary = Import(camera);

        Assert.Equal(1, summary.Added);
        Assert.Equal(["2019/2019-07/IMG_20190712_143005.jpg"], Files());
        Assert.Single(Indexed());
    }

    [Fact]
    public void A_photo_lost_from_the_library_is_kept_when_another_phone_brings_it()
    {
        var photo = TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1);
        Import(new FakePhone("old", "Old phone").Add(@"\DCIM\IMG_1.JPG", photo));
        File.Delete(Path.Combine(Root, "2019", "2019-07", "IMG_1.JPG"));

        Import(new FakePhone("new", "New phone").Add(@"\DCIM\IMG_1.JPG", photo));

        Assert.Equal(["2019/2019-07/IMG_1.JPG"], Files());
    }

    [Fact]
    public void A_different_photo_that_took_the_place_of_a_lost_one_does_not_hide_that()
    {
        var first = _temp.Folder("first");
        var second = _temp.Folder("second");
        TestFiles.Write(first, "IMG_1.JPG", TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1));
        TestFiles.Write(second, "IMG_1.JPG", TestFiles.Jpeg(original: "2019:07:13 14:30:05", seed: 2));
        Import(first);
        File.Delete(Path.Combine(Root, "2019", "2019-07", "IMG_1.JPG"));
        Import(second);

        Assert.Equal(1, Import(first).Added);

        Assert.Equal(["2019/2019-07/IMG_1 (1).JPG", "2019/2019-07/IMG_1.JPG"], Files());
    }

    [Fact]
    public void A_photo_sorted_by_hand_is_copied_to_drive()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "holiday.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);
        MoveInLibrary("_No date/holiday.jpg", "2005/2005-06/holiday.jpg");
        var drive = _temp.Folder("Drive");

        var summary = new DriveMirror(Library, drive, _clock).Run();

        Assert.Equal(new MirrorSummary(1, 0, 0, 0), summary);
        Assert.True(File.Exists(Path.Combine(drive, "2005", "2005-06", "holiday.jpg")));
        Assert.Equal("2005/2005-06/holiday.jpg", Assert.Single(Indexed()).LibraryPath);
    }

    [Fact]
    public void A_moved_and_renamed_photo_stays_a_duplicate()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);
        MoveInLibrary("2019/2019-07/IMG_20190712_143005.jpg", "Favourites/Beach.jpg");

        var summary = Import(camera);

        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(["Favourites/Beach.jpg"], Files());
    }

    [Fact]
    public void A_photo_that_was_in_the_library_folder_already_is_not_imported_again()
    {
        var photo = TestFiles.Jpeg(seed: 1);
        TestFiles.Write(Path.Combine(Root, "Old albums"), "IMG_20190712_143005.jpg", photo);
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", photo);

        var summary = Import(camera);

        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(["Old albums/IMG_20190712_143005.jpg"], Files());
    }

    [Fact]
    public void Files_found_in_the_library_folder_are_backed_up_only_when_asked()
    {
        TestFiles.Write(Path.Combine(Root, "Game"), "texture.png", TestFiles.Random(500, 1));
        TestFiles.Write(Path.Combine(Root, "Old albums"), "IMG_20180101_100000.jpg", TestFiles.Jpeg(seed: 2));
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        TestFiles.Write(camera, "IMG_20180101_100000.jpg", TestFiles.Jpeg(seed: 2));
        Import(camera);
        var drive = _temp.Folder("Drive");

        // The old photo counts as imported, because the camera had it too.
        Assert.Equal(2, new DriveMirror(Library, drive, _clock).CountPending());
        Assert.Equal(3, new DriveMirror(Library, drive, _clock, includeFound: true).CountPending());
        Assert.Equal(2, new DriveMirror(Library, drive, _clock).Run().Copied);
        Assert.False(Directory.Exists(Path.Combine(drive, "Game")));
    }

    [Fact]
    public void Different_files_with_the_same_size_start_and_end_are_both_kept()
    {
        var a = TestFiles.Random(400_000, 7);
        var b = (byte[])a.Clone();
        b[200_000] ^= 0xFF;
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "A_20190712_143005.jpg", a);
        TestFiles.Write(camera, "B_20190712_143006.jpg", b);

        Assert.Equal(2, Import(camera).Added);
        Assert.Equal(0, Import(camera).Added);

        // Also found again after a move.
        MoveInLibrary("2019/2019-07/B_20190712_143006.jpg", "Favourites/B.jpg");
        Assert.Equal(0, Import(camera).Added);
        Assert.Equal(2, Files().Length);
    }

    [Fact]
    public void A_phone_copy_is_deleted_as_a_duplicate_only_when_every_byte_is_the_same()
    {
        var a = TestFiles.Random(400_000, 7);
        var b = (byte[])a.Clone();
        b[200_000] ^= 0xFF;
        Import(new FakePhone("a", "A").Add(@"\DCIM\IMG_20190712_143005.jpg", a));

        Import(new FakePhone("b", "B").Add(@"\DCIM\IMG_20190712_143005.jpg", b));

        Assert.Equal(b, File.ReadAllBytes(Path.Combine(Root, "2019", "2019-07", "IMG_20190712_143005 (1).jpg")));
    }

    [Fact]
    public void Stopping_the_library_check_keeps_what_was_found()
    {
        for (var i = 0; i < 5; i++)
        {
            TestFiles.Write(Path.Combine(Root, "Old"), $"IMG_{i}.jpg", TestFiles.Jpeg(seed: i));
        }

        using var cts = new CancellationTokenSource();
        var progress = new CallbackProgress(p =>
        {
            if (p is { Stage: ImportStage.CheckingLibrary, Done: 3 })
            {
                cts.Cancel();
            }
        });

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new Importer(Root, null, _clock, TestClock.PlusTwo).Import([new ImportSource(_temp.Folder("camera"), "Camera")], progress, cts.Token));

        Assert.InRange(Indexed().Count, 3, 4);
    }

    [Fact]
    public void A_full_drive_stops_the_import_and_is_reported_once()
    {
        var camera = _temp.Folder("camera");
        for (var i = 0; i < 4; i++)
        {
            TestFiles.Write(camera, $"IMG_{i}.jpg", TestFiles.Jpeg(seed: i));
        }

        // The clock is asked for the date of each file, which makes it a place to fail from.
        var clock = new FullDiskClock();
        var progress = new CallbackProgress(p => clock.DiskIsFull = p is { Stage: ImportStage.Importing, Done: 2 });

        var summary = new Importer(Root, null, clock, TestClock.PlusTwo).Import([new ImportSource(camera, "Camera")], progress);

        Assert.Equal(2, summary.Added);
        Assert.Equal(0, summary.Failed);
        Assert.Equal(ImportProblemKind.DiskFull, Assert.Single(summary.Problems).Kind);
    }

    private sealed class FullDiskClock : TimeProvider
    {
        public bool DiskIsFull { get; set; }

        public override DateTimeOffset GetUtcNow() =>
            DiskIsFull ? throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)) : TestClock.DefaultNow;
    }

    private sealed class CallbackProgress(Action<ImportProgress> report) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => report(value);
    }
}
