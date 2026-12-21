using System.Security.Cryptography;

namespace Kadri.Core.Duplicates;

/// <summary>
/// A quick file identity (PLAN.md 5.4): the size plus a SHA-256 of the first and last 64 KB.
/// Enough to find a duplicate; <see cref="FileContent"/> makes sure where a mistake would cost a photo.
/// </summary>
public static class Fingerprint
{
    public const int ChunkSize = 64 * 1024;
    private const string FullSeparator = "-full-";

    public static string Compute(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
        var size = stream.Length;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[ChunkSize];

        if (size <= 2L * ChunkSize)
        {
            // Small file: hash all of it.
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                hash.AppendData(buffer, 0, read);
            }
        }
        else
        {
            stream.ReadExactly(buffer);
            hash.AppendData(buffer);
            stream.Seek(-ChunkSize, SeekOrigin.End);
            stream.ReadExactly(buffer);
            hash.AppendData(buffer);
        }

        return $"{size}-{Convert.ToHexStringLower(hash.GetHashAndReset())}";
    }

    /// <summary>
    /// The longer form, with a SHA-256 of the whole file added. Only used for a file whose quick fingerprint belongs
    /// to a different file in the library already.
    /// </summary>
    public static string ComputeFull(string path, CancellationToken cancellationToken = default)
    {
        var quick = Compute(path, cancellationToken);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1024 * 1024];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
        }

        return $"{quick}{FullSeparator}{Convert.ToHexStringLower(hash.GetHashAndReset())}";
    }

    internal static bool IsFullFormOf(string fingerprint, string quick) =>
        fingerprint.StartsWith(quick + FullSeparator, StringComparison.Ordinal);
}
