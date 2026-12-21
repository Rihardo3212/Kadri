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
}
