namespace Kadri.Core.Duplicates;

/// <summary>Compares two files byte by byte, for when a <see cref="Fingerprint"/> alone is not sure enough.</summary>
public static class FileContent
{
    private const int BufferSize = 1024 * 1024;

    public static bool IsSame(string pathA, string pathB, CancellationToken cancellationToken = default)
    {
        using var a = Open(pathA);
        using var b = Open(pathB);
        if (a.Length != b.Length)
        {
            return false;
        }

        var bufferA = new byte[BufferSize];
        var bufferB = new byte[BufferSize];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var readA = a.ReadAtLeast(bufferA, BufferSize, throwOnEndOfStream: false);
            var readB = b.ReadAtLeast(bufferB, BufferSize, throwOnEndOfStream: false);
            if (!bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB)))
            {
                return false;
            }

            if (readA < BufferSize)
            {
                return true;
            }
        }
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
}
