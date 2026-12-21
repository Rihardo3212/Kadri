using Microsoft.Data.Sqlite;

namespace Kadri.Core;

internal static class DiskSpace
{
    private const int HandleDiskFull = unchecked((int)0x80070027);
    private const int DiskFull = unchecked((int)0x80070070);
    private const int SqliteFull = 13;

    /// <summary>True when <paramref name="error"/> means that the drive being written to is full.</summary>
    public static bool IsFull(Exception error) => error switch
    {
        SqliteException sqlite => sqlite.SqliteErrorCode == SqliteFull,
        IOException io => io.HResult is DiskFull or HandleDiskFull,
        _ => false,
    };

    /// <summary>Free bytes on the drive of <paramref name="folder"/>, or null if that can't be told (a network share).</summary>
    public static long? Free(string folder)
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
