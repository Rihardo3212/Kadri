using Kadri.Core.Scanning;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class FolderScannerTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private string[] ScanNames(string root, IEnumerable<string>? excluded = null) =>
        [.. FolderScanner.Scan(root, excluded).Select(f => Path.GetRelativePath(root, f.FullPath).Replace('\\', '/'))];

    [Fact]
    public void Finds_photos_and_videos_in_all_subfolders()
    {
        var root = _temp.Folder("src");
        TestFiles.Write(root, "a.JPG", [1]);
        TestFiles.Write(Path.Combine(root, "DCIM", "Camera"), "b.heic", [2]);
        TestFiles.Write(Path.Combine(root, "Movies"), "c.mp4", [3]);
        TestFiles.Write(root, "notes.txt", [4]);
        TestFiles.Write(root, "IMG_1.jpg.part", [5]);

        Assert.Equal(["a.JPG", "DCIM/Camera/b.heic", "Movies/c.mp4"], ScanNames(root));
    }

    [Fact]
    public void Returns_size_and_modified_time()
    {
        var root = _temp.Folder("src");
        var path = TestFiles.Write(root, "a.jpg", new byte[42]);
        var modified = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, modified);

        var file = Assert.Single(FolderScanner.Scan(root));

        Assert.Equal(new MediaFile(path, 42, modified), file);
    }

    [Theory]
    [InlineData(".thumbnails")]
    [InlineData("$RECYCLE.BIN")]
    [InlineData("System Volume Information")]
    [InlineData(".trashed")]
    public void Skips_system_and_dot_folders(string folder)
    {
        var root = _temp.Folder("src");
        TestFiles.Write(root, "keep.jpg", [1]);
        TestFiles.Write(Path.Combine(root, folder), "skip.jpg", [2]);

        Assert.Equal(["keep.jpg"], ScanNames(root));
    }

    [Fact]
    public void Skips_hidden_folders_and_files()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Hidden attribute is a Windows feature.");
        var root = _temp.Folder("src");
        TestFiles.Write(root, "keep.jpg", [1]);
        var hiddenDir = _temp.Folder("src", "hidden");
        TestFiles.Write(hiddenDir, "skip.jpg", [2]);
        File.SetAttributes(hiddenDir, FileAttributes.Directory | FileAttributes.Hidden);
        var hiddenFile = TestFiles.Write(root, "hidden.jpg", [3]);
        File.SetAttributes(hiddenFile, FileAttributes.Hidden);
        TestFiles.Write(root, "._keep.jpg", [4]);

        Assert.Equal(["keep.jpg"], ScanNames(root));
    }

    [Fact]
    public void Skips_excluded_folders_such_as_the_library()
    {
        var root = _temp.Folder("drive");
        TestFiles.Write(root, "keep.jpg", [1]);
        var library = _temp.Folder("drive", "Photos");
        TestFiles.Write(Path.Combine(library, "2019", "2019-07"), "in-library.jpg", [2]);

        Assert.Equal(["keep.jpg"], ScanNames(root, [library]));
    }

    [Fact]
    public void Missing_folder_throws()
    {
        Assert.Throws<DirectoryNotFoundException>(() => FolderScanner.Scan(_temp.Combine("nope")));
    }

    [Fact]
    public void Can_be_stopped()
    {
        var root = _temp.Folder("src");
        TestFiles.Write(root, "a.jpg", [1]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => FolderScanner.Scan(root, cancellationToken: cts.Token));
    }
}
