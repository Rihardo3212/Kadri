using Kadri.Core.Backup;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class DriveMirrorTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly TestClock _clock = new();

    public void Dispose() => _temp.Dispose();

    private string LibraryRoot => _temp.Combine("Photos");

    private string DriveFolder => _temp.Combine("My Drive", "Photos");

    private void ImportTwoPhotos()
    {
        var camera = _temp.Folder("camera");
        TestFiles.Write(camera, "IMG_20190712_143005.jpg", TestFiles.Jpeg(seed: 1));
        TestFiles.Write(camera, "holiday.jpg", TestFiles.Jpeg(seed: 2));
        new Importer(LibraryRoot, null, _clock, TestClock.PlusTwo).Import([new ImportSource(camera, "Camera")]);
    }

    private string[] DriveFiles() =>
        [.. Directory.EnumerateFiles(DriveFolder, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(DriveFolder, p).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void Copies_the_library_with_the_same_folders()
    {
        ImportTwoPhotos();
        var mirror = new DriveMirror(new LibraryPaths(LibraryRoot), DriveFolder, _clock);

        Assert.Equal(2, mirror.CountPending());
        var summary = mirror.Run();

        Assert.Equal(new MirrorSummary(2, 0, 0, 0), summary);
        Assert.Equal(["2019/2019-07/IMG_20190712_143005.jpg", "_No date/holiday.jpg"], DriveFiles());
        Assert.Equal(0, mirror.CountPending());
    }

    [Fact]
    public void Second_run_copies_nothing()
    {
        ImportTwoPhotos();
        var mirror = new DriveMirror(new LibraryPaths(LibraryRoot), DriveFolder, _clock);
        mirror.Run();

        Assert.Equal(new MirrorSummary(0, 0, 0, 0), mirror.Run());
    }

    [Fact]
    public void Never_overwrites_a_different_file_in_drive()
    {
        ImportTwoPhotos();
        var existing = TestFiles.Write(Path.Combine(DriveFolder, "_No date"), "holiday.jpg", [1, 2, 3]);

        var summary = new DriveMirror(new LibraryPaths(LibraryRoot), DriveFolder, _clock).Run();

        Assert.Equal(2, summary.Copied);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(existing));
        Assert.Contains("_No date/holiday (1).jpg", DriveFiles());
    }

    [Fact]
    public void A_file_already_in_drive_with_the_same_size_is_not_copied_again()
    {
        ImportTwoPhotos();
        var library = new LibraryPaths(LibraryRoot);
        TestFiles.Write(Path.Combine(DriveFolder, "_No date"), "holiday.jpg", File.ReadAllBytes(Path.Combine(library.NoDateFolder, "holiday.jpg")));

        var summary = new DriveMirror(library, DriveFolder, _clock).Run();

        Assert.Equal(new MirrorSummary(1, 1, 0, 0), summary);
    }

    [Fact]
    public void Drive_folder_inside_the_library_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new DriveMirror(new LibraryPaths(LibraryRoot), Path.Combine(LibraryRoot, "drive")));
        Assert.Throws<ArgumentException>(() => new DriveMirror(new LibraryPaths(LibraryRoot), _temp.Path));
    }

    [Fact]
    public void Finds_my_drive_on_a_drive_letter_or_in_the_profile()
    {
        var g = _temp.Folder("G");
        var profile = _temp.Folder("profile");

        Assert.Null(DriveMirror.FindMyDrive([g], profile));

        var inProfile = _temp.Folder("profile", "My Drive");
        Assert.Equal(inProfile, DriveMirror.FindMyDrive([g], profile));

        var onG = _temp.Folder("G", "My Drive");
        Assert.Equal(onG, DriveMirror.FindMyDrive([g], profile));
    }
}
