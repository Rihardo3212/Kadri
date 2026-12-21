using Kadri.Core.Dates;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Logging;
using Kadri.Core.Sorting;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

/// <summary>What the Home, Library and "Needs a date" screens are made from.</summary>
public sealed class LibrarySnapshotTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly TestClock _clock = new();

    public void Dispose() => _temp.Dispose();

    private LibraryPaths Library => new(_temp.Combine("Photos"));

    private void Import(string folder) =>
        new Importer(Library.Root, null, _clock, TestClock.PlusTwo).Import([new ImportSource(folder, "Old laptop")]);

    private LibrarySnapshot Load(bool includeFound = false) => LibrarySnapshot.Load(Library, includeFound);

    [Fact]
    public void A_library_without_an_index_is_empty_and_stays_untouched()
    {
        Assert.Empty(Load().Photos);
        Assert.False(Directory.Exists(Library.Root));
    }

    [Fact]
    public void Photos_come_newest_first_and_without_a_date_last()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "scan.jpg", TestFiles.Jpeg(seed: 1));
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 2));
        TestFiles.Write(camera, "VID_20240101_100000.mp4", TestFiles.Random(500, 3));
        Import(camera);

        var photos = Load().Photos;

        Assert.Equal(["VID_20240101_100000.mp4", "IMG_20190712_143005.jpg", "scan.jpg"], photos.Select(p => Path.GetFileName(p.File.LibraryPath)));
        Assert.Equal([true, false, false], photos.Select(p => p.IsVideo));
    }

    [Fact]
    public void Backups_and_last_dates_are_known()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        TestFiles.Write(camera, "IMG_20190713_143005.jpg", TestFiles.Jpeg(seed: 2));
        Import(camera);
        var first = Load().Photos[0].File;
        var when = new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc);
        using (var index = LibraryIndex.Open(Library))
        {
            index.AddUpload(first.Fingerprint, UploadTargets.GooglePhotos, "id", "Kadri 2019", when);
            index.AddPhoneImport("phone", @"\DCIM\1.jpg", 1, when.AddDays(-3));
            index.AddPhoneImport("phone", @"\DCIM\2.jpg", 1, when);
        }

        var snapshot = Load();

        Assert.True(snapshot.Photos[0].InPhotos);
        Assert.False(snapshot.Photos[0].InDrive);
        Assert.Single(snapshot.NotInPhotos);
        Assert.Equal(2, snapshot.NotInDrive.Count());
        Assert.Equal(when, snapshot.LastPhotosUploadUtc);
        Assert.Null(snapshot.LastDriveCopyUtc);
        Assert.Equal(when, snapshot.LastPhoneImportsUtc["phone"]);
    }

    [Fact]
    public void Files_that_were_in_the_folder_already_are_kept_apart()
    {
        TestFiles.Write(Path.Combine(Library.Root, "Game"), "texture.png", TestFiles.Random(500, 1));
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);

        Assert.Single(Load().Photos);
        Assert.Single(Load().Found);
        Assert.Equal(2, Load(includeFound: true).Photos.Count);
        Assert.Empty(Load(includeFound: true).Found);
    }

    [Fact]
    public void On_this_day_shows_one_photo_for_each_earlier_year()
    {
        var camera = _temp.Folder("camera");
        foreach (var name in new[] { "20241221_100000", "20241221_110000", "20211221_100000", "20211222_100000", "20181221_100000", "20151221_100000", "20261221_100000" })
        {
            TestFiles.Write(camera, $"IMG_{name}.jpg", TestFiles.Jpeg(seed: name.GetHashCode(StringComparison.Ordinal)));
        }

        Import(camera);

        Assert.Equal([2024, 2021, 2018], Load().OnThisDay(new DateTime(2026, 12, 21), 3).Select(p => p.Date!.Value.Year));
    }

    [Fact]
    public void A_photo_can_be_given_a_month()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "holiday 014.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);
        var file = Assert.Single(Load().NeedsDate).File;

        var result = DateAssigner.MoveToMonth(Library, [file], new DateTime(2005, 6, 24), new LayoutOptions(), clock: _clock);

        Assert.Equal(new DateAssignment(1, 0, 0), result);
        Assert.True(File.Exists(Path.Combine(Library.Root, "2005", "2005-06", "holiday 014.jpg")));
        Assert.False(File.Exists(Path.Combine(Library.NoDateFolder, "holiday 014.jpg")));
        var photo = Assert.Single(Load().Photos);
        Assert.Equal(new DateTime(2005, 6, 1), photo.Date);
        Assert.False(photo.NeedsDate);
        Assert.False(photo.HasDay);

        // Importing the same folder again neither copies it again nor takes the date away.
        Import(camera);
        Assert.Equal(new DateTime(2005, 6, 1), Assert.Single(Load().Photos).Date);
    }

    [Fact]
    public void Giving_a_month_never_overwrites_a_photo_with_the_same_name()
    {
        var camera = _temp.Folder("camera");
        var mine = TestFiles.Jpeg(seed: 1);
        TestFiles.Write(camera, "scan.jpg", mine);
        Import(camera);
        var other = TestFiles.Jpeg(seed: 2);
        var there = TestFiles.Write(Path.Combine(Library.Root, "2005", "2005-06"), "scan.jpg", other);

        DateAssigner.MoveToMonth(Library, [.. Load().NeedsDate.Select(p => p.File)], new DateTime(2005, 6, 1), new LayoutOptions { Naming = FileNaming.DateTime }, clock: _clock);

        Assert.Equal(other, File.ReadAllBytes(there));
        Assert.Equal(mine, File.ReadAllBytes(Path.Combine(Library.Root, "2005", "2005-06", "scan (1).jpg")));
    }

    [Fact]
    public void A_photo_that_is_gone_is_counted_and_the_rest_is_moved()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "a.jpg", TestFiles.Jpeg(seed: 1));
        TestFiles.Write(camera, "b.jpg", TestFiles.Jpeg(seed: 2));
        Import(camera);
        var files = Load().NeedsDate.Select(p => p.File).ToList();
        File.Delete(Path.Combine(Library.NoDateFolder, "a.jpg"));

        Assert.Equal(new DateAssignment(1, 1, 0), DateAssigner.MoveToMonth(Library, files, new DateTime(2005, 6, 1), new LayoutOptions(), clock: _clock));
    }

    [Fact]
    public void Photos_nobody_knows_the_date_of_are_not_asked_about_again()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "scan.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);

        DateAssigner.Skip(Library, [Load().NeedsDate.Single().File]);

        Assert.Empty(Load().NeedsDate);
        Assert.Single(Load().Photos);
        Assert.True(File.Exists(Path.Combine(Library.NoDateFolder, "scan.jpg")));
    }

    [Fact]
    public void A_photo_sorted_by_hand_gets_its_month_from_the_folder()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "scan.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);
        var folder = Directory.CreateDirectory(Path.Combine(Library.Root, "2005", "2005-06")).FullName;
        File.Move(Path.Combine(Library.NoDateFolder, "scan.jpg"), Path.Combine(folder, "scan.jpg"));
        Import(camera);

        var photo = Assert.Single(Load().Photos);

        Assert.Equal(new DateTime(2005, 6, 1), photo.Date);
        Assert.False(photo.NeedsDate);
        Assert.False(photo.HasDay);
    }

    [Fact]
    public void The_log_tells_where_a_photo_came_from()
    {
        var camera = _temp.Folder("camera, old");
        var from = TestFiles.Write(camera, "scan, 1.jpg", TestFiles.Jpeg(seed: 1));
        Import(camera);
        var path = Path.Combine(Library.NoDateFolder, "scan, 1.jpg");

        var origins = ImportLog.FindOrigins(Library.LogsFolder, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { path });

        Assert.Equal(from, origins[path]);
    }

    [Fact]
    public void Log_rows_with_quotes_commas_and_line_breaks_are_read_back()
    {
        string[] fields = ["plain", "a, b", "say \"hi\"", "two\nlines", ""];
        using var reader = new StringReader(string.Join(',', fields.Select(ImportLog.Escape)) + "\r\nnext\r\n");

        Assert.Equal(fields, ImportLog.ReadRow(reader));
        Assert.Equal(["next"], ImportLog.ReadRow(reader));
        Assert.Null(ImportLog.ReadRow(reader));
    }
}
