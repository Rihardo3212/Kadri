namespace Kadri.Core.Scanning;

/// <summary>Finds photos and videos in a folder and its subfolders. Only reads, never changes anything.</summary>
public static class FolderScanner
{
    private static readonly HashSet<string> SkippedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN", "System Volume Information", "RECYCLER", "Recycled",
    };

    private static readonly EnumerationOptions OneLevel = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    /// <summary>
    /// Scans <paramref name="root"/> recursively. Hidden and system folders, links, dot-folders such as
    /// <c>.thumbnails</c> and every folder in <paramref name="excludedFolders"/> are skipped.
    /// </summary>
    /// <param name="progress">Receives the number of media files found so far.</param>
    public static IReadOnlyList<MediaFile> Scan(
        string root,
        IEnumerable<string>? excludedFolders = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var rootDir = new DirectoryInfo(Path.GetFullPath(root));
        if (!rootDir.Exists)
        {
            throw new DirectoryNotFoundException($"Folder not found: {rootDir.FullName}");
        }

        var excluded = (excludedFolders ?? []).Select(Path.GetFullPath).ToList();
        var found = new List<MediaFile>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(rootDir);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            foreach (var entry in SafeEnumerate(dir))
            {
                if (entry is DirectoryInfo sub)
                {
                    if (!ShouldSkipFolder(sub, excluded))
                    {
                        pending.Push(sub);
                    }
                }
                else if (entry is FileInfo file && !ShouldSkipFile(file))
                {
                    found.Add(new MediaFile(file.FullName, file.Length, file.LastWriteTimeUtc));
                    progress?.Report(found.Count);
                }
            }
        }

        found.Sort((a, b) => string.Compare(a.FullPath, b.FullPath, StringComparison.OrdinalIgnoreCase));
        return found;
    }

    private static IEnumerable<FileSystemInfo> SafeEnumerate(DirectoryInfo dir)
    {
        try
        {
            return dir.EnumerateFileSystemInfos("*", OneLevel).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that vanished or can't be read is skipped, not fatal.
            return [];
        }
    }

    private static bool ShouldSkipFolder(DirectoryInfo dir, List<string> excluded)
    {
        const FileAttributes skip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;
        if ((dir.Attributes & skip) != 0 || dir.Name.StartsWith('.') || SkippedFolderNames.Contains(dir.Name))
        {
            return true;
        }

        return excluded.Any(e => PathUtil.IsSameOrInside(dir.FullName, e));
    }

    private static bool ShouldSkipFile(FileInfo file)
    {
        const FileAttributes skip = FileAttributes.Hidden | FileAttributes.System;
        return (file.Attributes & skip) != 0
            || file.Name.StartsWith("._", StringComparison.Ordinal)
            || !MediaTypes.IsMedia(file.Name);
    }
}
