using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Phones;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class PhoneImportTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly TestClock _clock = new();

    public void Dispose() => _temp.Dispose();

    private string LibraryRoot => _temp.Combine("Photos");

    private LibraryPaths Library => new(LibraryRoot);

    private ImportJob NewJob() => new(new Importer(LibraryRoot, null, _clock, TestClock.PlusTwo), _clock);

    private string[] LibraryFiles() =>
        [.. Directory.EnumerateFiles(LibraryRoot, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(LibraryRoot, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("_kadri/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

    private static FakePhone IPhoneWithThreePhotos() => new FakePhone("serial-1", "Anna's iPhone")
        .Add(@"\Internal Storage\DCIM\100APPLE\IMG_0001.JPG", TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1))
        .Add(@"\Internal Storage\DCIM\100APPLE\IMG_0002.JPG", TestFiles.Jpeg(original: "2019:07:13 10:00:00", seed: 2))
        .Add(@"\Internal Storage\DCIM\100APPLE\IMG_0003.MOV", TestFiles.QuickTime(TestFiles.SecondsSince1904(new DateTime(2020, 1, 5, 8, 0, 0, DateTimeKind.Utc)), "qt  ", seed: 3));

    [Fact]
    public void Imports_phone_photos_and_empties_staging()
    {
        var phone = IPhoneWithThreePhotos();

        var summary = NewJob().Run([], [phone]);

        Assert.Equal(3, summary.Added);
        Assert.Equal(["2019/2019-07/IMG_0001.JPG", "2019/2019-07/IMG_0002.JPG", "2020/2020-01/IMG_0003.MOV"], LibraryFiles());
        Assert.False(Directory.Exists(Library.StagingFolder) && Directory.EnumerateFiles(Library.StagingFolder, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public void Next_time_only_new_photos_are_copied_from_the_phone()
    {
        var phone = IPhoneWithThreePhotos();
        NewJob().Run([], [phone]);
        phone.Downloaded.Clear();
        phone.Add(@"\Internal Storage\DCIM\100APPLE\IMG_0004.JPG", TestFiles.Jpeg(original: "2021:02:03 04:05:06", seed: 4));

        var summary = NewJob().Run([], [phone]);

        Assert.Equal([@"\Internal Storage\DCIM\100APPLE\IMG_0004.JPG"], phone.Downloaded);
        Assert.Equal(1, summary.Added);
        Assert.Equal(0, summary.Duplicates);
    }

    [Fact]
    public void Scan_counts_only_new_files()
    {
        var phone = IPhoneWithThreePhotos();
        NewJob().Run([], [phone]);
        phone.Add(@"\Internal Storage\DCIM\100APPLE\IMG_0004.JPG", TestFiles.Jpeg(seed: 4));

        var scan = new PhoneImporter(Library).Scan(phone);

        Assert.Equal(4, scan.AllFiles.Count);
        Assert.Equal(@"\Internal Storage\DCIM\100APPLE\IMG_0004.JPG", Assert.Single(scan.NewFiles).Path);
    }

    [Fact]
    public void Photos_already_in_the_library_are_downloaded_once_then_remembered()
    {
        var photo = TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1);
        var folder = _temp.Folder("usb");
        TestFiles.Write(folder, "IMG_0001.JPG", photo);
        NewJob().Run([new ImportSource(folder, "USB")], []);
        var phone = new FakePhone("p", "Phone").Add(@"\DCIM\Camera\IMG_0001.JPG", photo);

        var first = NewJob().Run([], [phone]);
        phone.Downloaded.Clear();
        NewJob().Run([], [phone]);

        Assert.Equal(1, first.Duplicates);
        Assert.Empty(phone.Downloaded);
        Assert.Equal(["2019/2019-07/IMG_0001.JPG"], LibraryFiles());
    }

    [Fact]
    public void Two_phones_with_the_same_name_use_separate_staging_folders()
    {
        var importer = new PhoneImporter(Library);

        Assert.NotEqual(
            importer.StagingFolderFor(new FakePhone("a", "iPhone")),
            importer.StagingFolderFor(new FakePhone("b", "iPhone")));
        Assert.StartsWith(Library.StagingFolder, importer.StagingFolderFor(new FakePhone("a", "iPhone")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Anna's iPhone", "Anna's iPhone")]
    [InlineData("A:B/C", "A_B_C")]
    [InlineData("..", "_")]
    [InlineData("name.", "name")]
    public void Phone_and_folder_names_are_made_safe_for_windows(string name, string expected)
    {
        Assert.Equal(expected, PhoneImporter.SafeName(name));
    }

    [Fact]
    public void A_stopped_import_resumes_without_copying_again()
    {
        var phone = IPhoneWithThreePhotos();
        using var cts = new CancellationTokenSource();
        phone.BeforeDownload = f =>
        {
            if (f.Path.EndsWith("IMG_0003.MOV", StringComparison.Ordinal))
            {
                cts.Cancel();
            }
        };

        Assert.ThrowsAny<OperationCanceledException>(() => NewJob().Run([], [phone], null, cts.Token));
        Assert.Equal(2, phone.Downloaded.Count);
        Assert.Empty(LibraryFiles());
        phone.BeforeDownload = null;
        phone.Downloaded.Clear();

        var summary = NewJob().Run([], [phone]);

        Assert.Equal([@"\Internal Storage\DCIM\100APPLE\IMG_0003.MOV"], phone.Downloaded);
        Assert.Equal(3, summary.Added);
        Assert.Empty(Directory.GetFiles(LibraryRoot, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public void Stopping_during_sorting_still_remembers_what_reached_the_library()
    {
        var phone = IPhoneWithThreePhotos();
        using var cts = new CancellationTokenSource();
        var progress = new CallbackProgress(p =>
        {
            if (p.Stage == ImportStage.Importing && p.Done == 1)
            {
                cts.Cancel();
            }
        });

        Assert.ThrowsAny<OperationCanceledException>(() => NewJob().Run([], [phone], progress, cts.Token));
        var scan = new PhoneImporter(Library).Scan(phone);

        Assert.Equal(2, scan.NewFiles.Count);
    }

    [Fact]
    public void A_file_that_fails_to_download_is_tried_again_next_time()
    {
        var phone = IPhoneWithThreePhotos();
        phone.Broken.Add(@"\Internal Storage\DCIM\100APPLE\IMG_0002.JPG");

        var first = NewJob().Run([], [phone]);
        phone.Broken.Clear();
        var second = NewJob().Run([], [phone]);

        Assert.Equal(2, first.Added);
        Assert.Equal(1, first.Failed);
        Assert.Equal(1, second.Added);
    }

    [Fact]
    public void A_failed_photo_is_named_with_the_reason_in_the_summary_and_the_log()
    {
        var phone = IPhoneWithThreePhotos();
        phone.Broken.Add(@"\Internal Storage\DCIM\100APPLE\IMG_0002.JPG");

        var summary = NewJob().Run([], [phone]);

        var failure = Assert.Single(summary.Failures);
        Assert.Equal(("Anna's iPhone", "IMG_0002.JPG", "The device stopped responding.", true), (failure.SourceName, failure.FileName, failure.Reason, failure.IsOnPhone));
        Assert.Contains(File.ReadAllLines(summary.LogPath), l => l.Contains("IMG_0002.JPG", StringComparison.Ordinal) && l.EndsWith("Failed,The device stopped responding.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_phone_that_stops_responding_is_in_the_log()
    {
        var phone = new FakePhone("p", "Phone");
        for (var i = 0; i < 6; i++)
        {
            phone.Add($@"\DCIM\IMG_{i}.JPG", TestFiles.Jpeg(seed: i));
            phone.Broken.Add($@"\DCIM\IMG_{i}.JPG");
        }

        var summary = NewJob().Run([], [phone]);

        Assert.Contains(File.ReadAllLines(summary.LogPath), l => l.EndsWith("SourceFailed,The device stopped responding.", StringComparison.Ordinal));
    }

    [Fact]
    public void Photos_that_an_iOS_update_moved_to_other_folders_are_not_new()
    {
        var phone = IPhoneWithThreePhotos();
        NewJob().Run([], [phone]);
        File.Delete(Path.Combine(LibraryRoot, "2019", "2019-07", "IMG_0001.JPG")); // Taken out of the library on purpose.
        phone.Downloaded.Clear();

        phone.MoveFolder(@"\Internal Storage\DCIM\100APPLE", @"\Internal Storage\202401_a");
        phone.Add(@"\Internal Storage\202401_a\IMG_0004.JPG", TestFiles.Jpeg(original: "2024:01:03 04:05:06", seed: 4));
        var summary = NewJob().Run([], [phone]);

        Assert.Equal([@"\Internal Storage\202401_a\IMG_0004.JPG"], phone.Downloaded);
        Assert.Equal(1, summary.Added);
        Assert.DoesNotContain("2019/2019-07/IMG_0001.JPG", LibraryFiles());
    }

    [Fact]
    public void A_second_photo_with_the_same_name_and_size_is_new_while_the_first_is_still_there()
    {
        PhoneFile first = new(@"\DCIM\100APPLE\IMG_0001.JPG", 500), second = new(@"\DCIM\101APPLE\IMG_0001.JPG", 500);

        Assert.Equal([second], PhoneImporter.NotImported([first, second], [first]));
        Assert.Empty(PhoneImporter.NotImported([second], [first]));
        Assert.Empty(PhoneImporter.NotImported([second with { Path = @"\DCIM\101APPLE\img_0001.jpg" }], [first]));
        Assert.Equal([second with { Size = 501 }], PhoneImporter.NotImported([second with { Size = 501 }], [first]));
        // Two photos where one was imported: only one of them can be that one.
        Assert.Equal([second], PhoneImporter.NotImported([first with { Path = @"\a\IMG_0001.JPG" }, second], [first]));
    }

    [Fact]
    public void The_phone_stays_connected_for_the_whole_copy_and_is_let_go_afterwards()
    {
        var phone = IPhoneWithThreePhotos();
        phone.BeforeDownload = _ => Assert.True(phone.IsOpen);
        phone.Broken.Add(@"\Internal Storage\DCIM\100APPLE\IMG_0002.JPG");

        NewJob().Run([], [phone]);

        Assert.Equal(1, phone.Sessions);
        Assert.False(phone.IsOpen);
    }

    [Fact]
    public void A_phone_that_stops_responding_is_reported_and_folders_still_import()
    {
        var phone = new FakePhone("p", "Phone");
        for (var i = 0; i < 6; i++)
        {
            var path = $@"\DCIM\IMG_{i}.JPG";
            phone.Add(path, TestFiles.Jpeg(seed: i));
            phone.Broken.Add(path);
        }

        var folder = _temp.Folder("usb");
        TestFiles.Write(folder, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 100));

        var summary = NewJob().Run([new ImportSource(folder, "USB")], [phone]);

        Assert.Equal(1, summary.Added);
        Assert.Contains(summary.Problems, p => p is { SourceName: "Phone", Kind: ImportProblemKind.PhoneNotResponding });
    }

    [Fact]
    public void A_phone_unplugged_halfway_keeps_what_was_copied()
    {
        var phone = new FakePhone("p", "Phone");
        for (var i = 0; i < 20; i++)
        {
            phone.Add($@"\DCIM\IMG_{i:00}.JPG", TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: i));
        }

        phone.Broken.UnionWith(Enumerable.Range(10, 10).Select(i => $@"\DCIM\IMG_{i:00}.JPG"));

        var summary = NewJob().Run([], [phone]);

        Assert.Equal(10, summary.Added);
        Assert.Equal(10, LibraryFiles().Length);
        Assert.Equal(0, summary.Failed);
        Assert.Equal(ImportProblemKind.PhoneNotResponding, Assert.Single(summary.Problems).Kind);

        phone.Broken.Clear();
        phone.Downloaded.Clear();
        Assert.Equal(10, NewJob().Run([], [phone]).Added);
        Assert.Equal(10, phone.Downloaded.Count);
    }

    [Fact]
    public void A_full_drive_is_not_blamed_on_the_phone()
    {
        var phone = IPhoneWithThreePhotos();
        phone.BeforeDownload = f =>
        {
            if (f.Path.EndsWith("IMG_0002.JPG", StringComparison.Ordinal))
            {
                throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
            }
        };

        var summary = NewJob().Run([], [phone]);

        Assert.Equal(1, summary.Added);
        Assert.Equal(ImportProblemKind.DiskFull, Assert.Single(summary.Problems).Kind);
    }

    [Fact]
    public void Nothing_is_copied_from_a_phone_when_it_would_not_fit()
    {
        var phone = IPhoneWithThreePhotos();
        var phones = new PhoneImporter(Library, _clock) { FreeSpace = _ => 1000 };

        var summary = new ImportJob(new Importer(LibraryRoot, null, _clock, TestClock.PlusTwo), phones).Run([], [phone]);

        var problem = Assert.Single(summary.Problems);
        Assert.Equal(ImportProblemKind.NotEnoughSpace, problem.Kind);
        Assert.Equal(1000, problem.FreeBytes);
        Assert.True(problem.NeededBytes > 0);
        Assert.Empty(phone.Downloaded);
    }

    [Fact]
    public void Stop_works_in_the_middle_of_a_long_video()
    {
        using var cts = new CancellationTokenSource();
        var phone = new FakePhone("p", "Phone") { PieceSize = 1000 }.Add(@"\DCIM\LONG.MP4", TestFiles.Random(100_000, 1));
        phone.AfterPiece = written =>
        {
            if (written >= 3000)
            {
                cts.Cancel();
            }
        };

        Assert.ThrowsAny<OperationCanceledException>(() => NewJob().Run([], [phone], cancellationToken: cts.Token));

        Assert.Equal(3000, phone.LastWritten);
        Assert.Empty(Directory.EnumerateFiles(Library.StagingFolder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Many_tiny_photos_suggest_icloud_previews()
    {
        var tiny = new FakePhone("p", "iPhone");
        var normal = new FakePhone("q", "iPhone");
        for (var i = 0; i < 30; i++)
        {
            tiny.Add($@"\DCIM\IMG_{i}.HEIC", new byte[20_000]);
            normal.Add($@"\DCIM\IMG_{i}.HEIC", new byte[i < 5 ? 20_000 : 2_000_000]);
        }

        var importer = new PhoneImporter(Library);

        Assert.True(importer.Scan(tiny).LooksLikeCloudPreviews);
        Assert.False(importer.Scan(normal).LooksLikeCloudPreviews);
    }

    private sealed class CallbackProgress(Action<ImportProgress> report) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => report(value);
    }
}
