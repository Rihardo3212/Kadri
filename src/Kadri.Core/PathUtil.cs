namespace Kadri.Core;

internal static class PathUtil
{
    private static readonly StringComparison Comparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Compares paths the way the file system does.</summary>
    public static StringComparer Comparer { get; } = StringComparer.FromComparison(Comparison);

    public static string WithTrailingSeparator(string path)
    {
        var full = Path.GetFullPath(path);
        return Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or somewhere below it.</summary>
    public static bool IsSameOrInside(string path, string folder) =>
        WithTrailingSeparator(path).StartsWith(WithTrailingSeparator(folder), Comparison);

    public static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), Comparison);
}
