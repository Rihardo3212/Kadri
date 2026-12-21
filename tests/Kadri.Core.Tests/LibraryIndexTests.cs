using Kadri.Core.Dates;
using Kadri.Core.Library;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class LibraryIndexTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private string DbPath => _temp.Combine("_kadri", "index.db");

    private static IndexedFile Sample(string fingerprint = "123-abc") => new(
        fingerprint,
        "2019/2019-07/IMG_1.jpg",
        123,
        new DateTime(2019, 7, 12, 14, 30, 5),
        DateSource.Exif,
        "Anna's iPhone",
        new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Stores_and_finds_files_by_fingerprint()
    {
        using var index = LibraryIndex.Open(DbPath);

        Assert.True(index.AddFile(Sample()));

        Assert.Equal(Sample(), index.FindByFingerprint("123-abc"));
        Assert.Null(index.FindByFingerprint("999-def"));
    }

    [Fact]
    public void Files_without_a_date_are_stored()
    {
        using var index = LibraryIndex.Open(DbPath);
        var file = Sample() with { DateTaken = null, DateSource = DateSource.None, LibraryPath = "_No date/x.jpg" };

        index.AddFile(file);

        Assert.Equal(file, index.FindByFingerprint(file.Fingerprint));
    }

    [Fact]
    public void Same_fingerprint_is_stored_once()
    {
        using var index = LibraryIndex.Open(DbPath);

        Assert.True(index.AddFile(Sample()));
        Assert.False(index.AddFile(Sample() with { LibraryPath = "other.jpg" }));

        Assert.Equal(1, index.FileCount());
        Assert.Equal("2019/2019-07/IMG_1.jpg", index.FindByFingerprint("123-abc")!.LibraryPath);
    }

    [Fact]
    public void Survives_reopening_and_releases_the_file()
    {
        using (var index = LibraryIndex.Open(DbPath))
        {
            index.AddFile(Sample());
        }

        using (var index = LibraryIndex.Open(DbPath))
        {
            Assert.NotNull(index.FindByFingerprint("123-abc"));
        }

        // The library can be moved or deleted once the index is closed.
        File.Delete(DbPath);
        Assert.False(File.Exists(DbPath));
    }

    [Fact]
    public void Remembers_imported_phone_files()
    {
        using var index = LibraryIndex.Open(DbPath);

        index.AddPhoneImport("iphone-1", @"Internal Storage\DCIM\100APPLE\IMG_0001.HEIC", 2048, DateTime.UtcNow);
        index.AddPhoneImport("iphone-1", @"Internal Storage\DCIM\100APPLE\IMG_0001.HEIC", 2048, DateTime.UtcNow);

        Assert.True(index.IsPhoneFileImported("iphone-1", @"Internal Storage\DCIM\100APPLE\IMG_0001.HEIC", 2048));
        Assert.False(index.IsPhoneFileImported("iphone-1", @"Internal Storage\DCIM\100APPLE\IMG_0001.HEIC", 4096));
        Assert.False(index.IsPhoneFileImported("android-2", @"Internal Storage\DCIM\100APPLE\IMG_0001.HEIC", 2048));
    }

    [Fact]
    public void Lists_files_not_uploaded_per_target_oldest_first()
    {
        using var index = LibraryIndex.Open(DbPath);
        index.AddFile(Sample("1-a") with { DateTaken = new DateTime(2020, 1, 1) });
        index.AddFile(Sample("2-b") with { DateTaken = new DateTime(2018, 1, 1) });
        index.AddFile(Sample("3-c") with { DateTaken = null });

        index.AddUpload("1-a", UploadTargets.GooglePhotos, "media-1", "Kadri 2020", DateTime.UtcNow);

        Assert.Equal(["2-b", "3-c"], index.FilesNotUploaded(UploadTargets.GooglePhotos).Select(f => f.Fingerprint));
        Assert.Equal(["2-b", "1-a", "3-c"], index.FilesNotUploaded(UploadTargets.GoogleDrive).Select(f => f.Fingerprint));
        Assert.Equal(2, index.CountNotUploaded(UploadTargets.GooglePhotos));
        Assert.True(index.IsUploaded("1-a", UploadTargets.GooglePhotos));
        Assert.False(index.IsUploaded("1-a", UploadTargets.GoogleDrive));
    }

    [Fact]
    public void Remembers_albums()
    {
        using var index = LibraryIndex.Open(DbPath);

        Assert.Null(index.FindAlbum("Kadri 2019"));
        index.AddAlbum("Kadri 2019", "album-19");

        Assert.Equal("album-19", index.FindAlbum("Kadri 2019"));
    }

    [Fact]
    public void Upgrades_an_index_made_by_the_first_version()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE files (fingerprint TEXT NOT NULL PRIMARY KEY, library_path TEXT NOT NULL, size INTEGER NOT NULL,
                    date_taken TEXT NULL, date_source TEXT NOT NULL, source_name TEXT NOT NULL, added_at TEXT NOT NULL);
                CREATE TABLE phone_imports (device_id TEXT NOT NULL, object_path TEXT NOT NULL, size INTEGER NOT NULL,
                    imported_at TEXT NOT NULL, PRIMARY KEY (device_id, object_path, size));
                CREATE TABLE uploads (fingerprint TEXT NOT NULL, target TEXT NOT NULL, media_item_id TEXT NULL,
                    album TEXT NULL, uploaded_at TEXT NOT NULL, PRIMARY KEY (fingerprint, target));
                INSERT INTO files VALUES ('1-a', 'x.jpg', 1, NULL, 'None', 'USB', '2026-01-01T00:00:00');
                PRAGMA user_version = 1;
                """;
            cmd.ExecuteNonQuery();
        }

        using var index = LibraryIndex.Open(DbPath);
        index.AddAlbum("Kadri 2019", "album-19");

        Assert.NotNull(index.FindByFingerprint("1-a"));
        Assert.Equal("album-19", index.FindAlbum("Kadri 2019"));
    }
}
