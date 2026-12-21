using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class ImporterTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly TestClock _clock = new();

    public ImporterTests()
    {
        LibraryRoot = _temp.Combine("Photos");
    }

    public void Dispose() => _temp.Dispose();

    private string LibraryRoot { get; }

    private Importer NewImporter(ImportOptions? options = null) => new(LibraryRoot, options, _clock, TestClock.PlusTwo);

    private string Lib(params string[] parts) => Path.Combine([LibraryRoot, .. parts]);

    /// <summary>All files in the library outside _kadri, relative, with '/'.</summary>
    private string[] LibraryFiles() =>
        [.. Directory.EnumerateFiles(LibraryRoot, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(LibraryRoot, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("_kadri/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

    /// <summary>Path, size, modified time and content of every file, to prove a source was not touched.</summary>
    private static string[] Snapshot(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(p => $"{p}|{new FileInfo(p).Length}|{File.GetLastWriteTimeUtc(p):O}|{Convert.ToHexString(File.ReadAllBytes(p))}")];

    /// <summary>A folder like a phone's DCIM: dated photos, a video, an undated photo and a non-media file.</summary>
    private string MakeCameraFolder(string name = "camera")
    {
        var folder = _temp.Folder(name);
        TestFiles.Write(folder, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        TestFiles.Write(folder, "DSC01234.JPG", TestFiles.Jpeg(original: "2018:03:04 05:06:07", seed: 2));
        var seconds = TestFiles.SecondsSince1904(new DateTime(2020, 8, 1, 10, 0, 0, DateTimeKind.Utc));
        TestFiles.Write(Path.Combine(folder, "Movies"), "clip.mp4", TestFiles.QuickTime(seconds, seed: 3));
        TestFiles.Write(folder, "holiday.jpg", TestFiles.Jpeg(seed: 4));
        TestFiles.Write(folder, "readme.txt", [1, 2, 3]);
        return folder;
    }

    [Fact]
    public void Sorts_photos_into_date_folders()
    {
        var camera = MakeCameraFolder();

        var summary = NewImporter().Import([new ImportSource(camera, "Camera")]);

        Assert.Equal(
            ["2018/2018-03/DSC01234.JPG", "2019/2019-07/IMG_20190712_143005.jpg", "2020/2020-08/clip.mp4", "_No date/holiday.jpg"],
            LibraryFiles());
        Assert.Equal(4, summary.Added);
        Assert.Equal(1, summary.NoDate);
        Assert.Equal(0, summary.Duplicates);
        Assert.Equal(0, summary.Failed);
        Assert.Equal(new Dictionary<int, int> { [2018] = 1, [2019] = 1, [2020] = 1 }, summary.AddedPerYear);
    }

    [Fact]
    public void Never_changes_the_source()
    {
        var camera = MakeCameraFolder();
        var before = Snapshot(camera);

        NewImporter().Import([new ImportSource(camera, "Camera")]);

        Assert.Equal(before, Snapshot(camera));
    }

    [Fact]
    public void Running_the_same_import_twice_copies_nothing_new()
    {
        var camera = MakeCameraFolder();
        NewImporter().Import([new ImportSource(camera, "Camera")]);
        var after1 = Snapshot(LibraryRoot).Where(s => !s.Contains("_kadri", StringComparison.Ordinal)).ToArray();

        var summary = NewImporter().Import([new ImportSource(camera, "Camera")]);

        Assert.Equal(0, summary.Added);
        Assert.Equal(4, summary.Duplicates);
        Assert.Equal(after1, Snapshot(LibraryRoot).Where(s => !s.Contains("_kadri", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public void Running_again_without_the_index_still_copies_nothing_new()
    {
        var camera = MakeCameraFolder();
        NewImporter().Import([new ImportSource(camera, "Camera")]);
        File.Delete(new LibraryPaths(LibraryRoot).IndexFile);

        var summary = NewImporter().Import([new ImportSource(camera, "Camera")]);

        Assert.Equal(0, summary.Added);
        Assert.Equal(4, summary.Duplicates);
        Assert.Equal(4, LibraryFiles().Length);
    }

    [Fact]
    public void The_same_photo_from_several_sources_is_imported_once()
    {
        var photo = TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1);
        var phone = _temp.Folder("phone");
        var usb = _temp.Folder("usb");
        TestFiles.Write(phone, "IMG_0001.JPG", photo);
        TestFiles.Write(usb, "copy of IMG_0001.JPG", photo);
        TestFiles.Write(Path.Combine(usb, "backup"), "IMG_0001.JPG", photo);

        var summary = NewImporter().Import([new ImportSource(phone, "Phone"), new ImportSource(usb, "USB")]);

        Assert.Equal(["2019/2019-07/IMG_0001.JPG"], LibraryFiles());
        Assert.Equal(1, summary.Added);
        Assert.Equal(2, summary.Duplicates);
    }

    [Fact]
    public void Different_photos_with_the_same_name_are_both_kept()
    {
        var phoneA = _temp.Folder("phoneA");
        var phoneB = _temp.Folder("phoneB");
        TestFiles.Write(phoneA, "IMG_0001.JPG", TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1));
        TestFiles.Write(phoneB, "IMG_0001.JPG", TestFiles.Jpeg(original: "2019:07:20 09:00:00", seed: 2));

        var summary = NewImporter().Import([new ImportSource(phoneA, "A"), new ImportSource(phoneB, "B")]);

        Assert.Equal(["2019/2019-07/IMG_0001 (1).JPG", "2019/2019-07/IMG_0001.JPG"], LibraryFiles());
        Assert.Equal(2, summary.Added);
    }

    [Fact]
    public void Existing_library_files_are_never_overwritten()
    {
        var existing = TestFiles.Write(Lib("2019", "2019-07"), "IMG_0001.JPG", TestFiles.Random(100, seed: 9));
        var before = File.ReadAllBytes(existing);
        var phone = _temp.Folder("phone");
        TestFiles.Write(phone, "IMG_0001.JPG", TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1));

        NewImporter().Import([new ImportSource(phone, "Phone")]);

        Assert.Equal(before, File.ReadAllBytes(existing));
        Assert.Contains("2019/2019-07/IMG_0001 (1).JPG", LibraryFiles());
    }

    [Fact]
    public void Renames_to_date_and_time_when_asked()
    {
        var camera = MakeCameraFolder();
        var options = new ImportOptions { Layout = new() { Naming = Sorting.FileNaming.DateTime } };

        NewImporter(options).Import([new ImportSource(camera, "Camera")]);

        Assert.Equal(
            ["2018/2018-03/2018-03-04 05.06.07.JPG", "2019/2019-07/2019-07-12 14.30.05.jpg", "2020/2020-08/2020-08-01 12.00.00.mp4", "_No date/holiday.jpg"],
            LibraryFiles());
    }

    [Fact]
    public void Staging_files_are_moved_and_the_staging_folder_is_emptied()
    {
        var library = new LibraryPaths(LibraryRoot);
        var alreadyInLibrary = TestFiles.Jpeg(original: "2017:01:01 10:00:00", seed: 5);
        var older = _temp.Folder("older");
        TestFiles.Write(older, "IMG_0005.JPG", alreadyInLibrary);
        NewImporter().Import([new ImportSource(older, "Old phone")]);

        var staging = Path.Combine(library.StagingFolder, "Anna's iPhone");
        TestFiles.Write(Path.Combine(staging, "DCIM", "100APPLE"), "IMG_0001.JPG", TestFiles.Jpeg(original: "2019:07:12 14:30:05", seed: 1));
        TestFiles.Write(Path.Combine(staging, "DCIM", "100APPLE"), "IMG_0002.MOV", TestFiles.QuickTime(TestFiles.SecondsSince1904(new DateTime(2019, 7, 13, 8, 0, 0, DateTimeKind.Utc)), "qt  ", seed: 2));
        TestFiles.Write(Path.Combine(staging, "DCIM", "100APPLE"), "IMG_0005.JPG", alreadyInLibrary);

        var summary = NewImporter().Import([new ImportSource(staging, "Anna's iPhone", SourceKind.Staging)]);

        Assert.Equal(2, summary.Added);
        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(["2017/2017-01/IMG_0005.JPG", "2019/2019-07/IMG_0001.JPG", "2019/2019-07/IMG_0002.MOV"], LibraryFiles());
        Assert.False(Directory.Exists(staging) && Directory.EnumerateFileSystemEntries(staging, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public void Staging_source_must_be_inside_the_staging_folder()
    {
        var camera = MakeCameraFolder();
        var before = Snapshot(camera);

        Assert.Throws<ArgumentException>(() => NewImporter().Import([new ImportSource(camera, "Camera", SourceKind.Staging)]));
        Assert.Throws<ArgumentException>(() => NewImporter().Import([new ImportSource(new LibraryPaths(LibraryRoot).StagingFolder, "All", SourceKind.Staging)]));
        Assert.Equal(before, Snapshot(camera));
    }

    [Fact]
    public void A_folder_inside_the_library_cannot_be_imported()
    {
        var inside = _temp.Folder("Photos", "2019");

        Assert.Throws<ArgumentException>(() => NewImporter().Import([new ImportSource(inside, "Library")]));
    }

    [Fact]
    public void A_drive_that_contains_the_library_skips_the_library()
    {
        var drive = _temp.Path;
        TestFiles.Write(_temp.Folder("DCIM"), "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        NewImporter().Import([new ImportSource(_temp.Combine("DCIM"), "DCIM")]);

        var summary = NewImporter().Import([new ImportSource(drive, "Drive")]);

        Assert.Equal(0, summary.Added);
        Assert.Equal(1, summary.Duplicates); // the DCIM photo only, not the library's own copy
        Assert.Equal(["2019/2019-07/IMG_20190712_143005.jpg"], LibraryFiles());
    }

    [Fact]
    public void A_missing_source_is_reported_and_the_others_still_import()
    {
        var camera = MakeCameraFolder();

        var summary = NewImporter().Import([new ImportSource(_temp.Combine("unplugged"), "USB"), new ImportSource(camera, "Camera")]);

        Assert.Single(summary.Problems);
        Assert.Equal(new ImportProblem("USB", ImportProblemKind.SourceNotFound, summary.Problems[0].Detail), summary.Problems[0]);
        Assert.Equal(4, summary.Added);
    }

    [Fact]
    public void Writes_a_csv_log_with_every_file()
    {
        var camera = MakeCameraFolder();
        NewImporter().Import([new ImportSource(camera, "Camera")]);

        var summary = NewImporter().Import([new ImportSource(camera, "Camera")]);

        Assert.StartsWith(new LibraryPaths(LibraryRoot).LogsFolder, summary.LogPath, StringComparison.Ordinal);
        var lines = File.ReadAllLines(summary.LogPath);
        Assert.Equal(5, lines.Length); // header + 4 files
        Assert.All(lines.Skip(1), line => Assert.Contains(",Duplicate,", line, StringComparison.Ordinal));
        Assert.Equal(2, Directory.GetFiles(new LibraryPaths(LibraryRoot).LogsFolder, "*.csv").Length);
    }

    [Fact]
    public void Log_records_where_each_date_came_from()
    {
        var camera = MakeCameraFolder();

        var summary = NewImporter().Import([new ImportSource(camera, "Camera")]);

        var log = File.ReadAllText(summary.LogPath);
        Assert.Contains("DSC01234.JPG,2018-03-04 05:06:07,Exif,Copied", log.Replace(LibraryRoot, "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("2019-07-12 14:30:05,FileName,Copied", log, StringComparison.Ordinal);
        Assert.Contains("2020-08-01 12:00:00,Video,Copied", log, StringComparison.Ordinal);
        Assert.Contains(",,None,Copied", log, StringComparison.Ordinal);
    }

    [Fact]
    public void Stopping_keeps_what_was_done_and_the_next_run_finishes_the_rest()
    {
        var camera = MakeCameraFolder();
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p.Stage == ImportStage.Importing && p.Done == 2)
            {
                cts.Cancel();
            }
        });

        Assert.ThrowsAny<OperationCanceledException>(() => NewImporter().Import([new ImportSource(camera, "Camera")], progress, cts.Token));
        Assert.Equal(2, LibraryFiles().Length);
        Assert.Empty(Directory.GetFiles(LibraryRoot, "*.part", SearchOption.AllDirectories));

        var summary = NewImporter().Import([new ImportSource(camera, "Camera")]);

        Assert.Equal(2, summary.Added);
        Assert.Equal(2, summary.Duplicates);
        Assert.Equal(4, LibraryFiles().Length);
    }

    [Fact]
    public async Task Runs_in_the_background_and_reports_progress()
    {
        var camera = MakeCameraFolder();
        var reports = new List<ImportProgress>();
        var progress = new SyncProgress(p =>
        {
            lock (reports)
            {
                reports.Add(p);
            }
        });

        var summary = await NewImporter().ImportAsync([new ImportSource(camera, "Camera")], progress, TestContext.Current.CancellationToken);

        Assert.Equal(4, summary.Added);
        Assert.Contains(reports, r => r.Stage == ImportStage.Scanning);
        Assert.Contains(reports, r => r is { Stage: ImportStage.Importing, Done: 4, Total: 4 });
    }

    private sealed class SyncProgress(Action<ImportProgress> report) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => report(value);
    }
}
