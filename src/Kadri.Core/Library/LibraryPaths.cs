namespace Kadri.Core.Library;

/// <summary>Well-known places inside a library folder (PLAN.md section 4).</summary>
public sealed class LibraryPaths
{
    public const string KadriFolderName = "_kadri";
    public const string NoDateFolderName = "_No date";

    public LibraryPaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }

    public string KadriFolder => Path.Combine(Root, KadriFolderName);

    public string IndexFile => Path.Combine(KadriFolder, "index.db");

    public string StagingFolder => Path.Combine(KadriFolder, "staging");

    public string LogsFolder => Path.Combine(KadriFolder, "logs");

    public string NoDateFolder => Path.Combine(Root, NoDateFolderName);

    /// <summary>The path of a library file relative to the root, always with '/' so the index is portable.</summary>
    public string ToRelative(string fullPath) => Path.GetRelativePath(Root, fullPath).Replace('\\', '/');

    public string ToFull(string relativePath) =>
        Path.GetFullPath(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    public bool Contains(string path) => PathUtil.IsSameOrInside(path, Root);

    public bool IsInStaging(string path) => PathUtil.IsSameOrInside(path, StagingFolder);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or below it.</summary>
    public static bool IsInside(string path, string folder) => PathUtil.IsSameOrInside(path, folder);
}
