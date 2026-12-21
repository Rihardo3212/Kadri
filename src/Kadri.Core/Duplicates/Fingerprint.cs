using System.Security.Cryptography;

namespace Kadri.Core.Duplicates;

/// <summary>
/// A quick file identity (PLAN.md 5.4): the size plus a SHA-256 of the first and last 64 KB.
/// Two files with the same fingerprint are treated as the same photo.
/// </summary>
public static class Fingerprint
{
    public const int ChunkSize = 64 * 1024;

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
}
