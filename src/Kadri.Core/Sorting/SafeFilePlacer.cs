using Kadri.Core.Duplicates;

namespace Kadri.Core.Sorting;

public enum PlaceOutcome
{
    /// <summary>The file was copied or moved into the library.</summary>
    Placed,

    /// <summary>An identical file already had that name (or a numbered name), so nothing was written.</summary>
    AlreadyThere,
}

public sealed record PlaceResult(PlaceOutcome Outcome, string Path);

/// <summary>
/// Puts a file into a library folder without ever overwriting (PLAN.md 5.5 and 5.9):
/// copies to a temporary <c>.part</c> file and renames it, picks <c>name (1).ext</c> when a different
/// file has the name already, and skips when an identical file is already there.
/// </summary>
public static class SafeFilePlacer
{
    public const string PartExtension = ".part";
    private const int MaxNumberedNames = 10_000;
    private const int CopyBufferSize = 1024 * 1024;

    /// <param name="move">
    /// Move instead of copy. Only for Kadri's own staging files: the source is gone afterwards.
    /// </param>
    public static PlaceResult Place(
        string sourcePath,
        string sourceFingerprint,
        string destinationFolder,
        string fileName,
        bool move,
        CancellationToken cancellationToken = default) =>
        Place(sourcePath, existing => Fingerprint.Compute(existing, cancellationToken) == sourceFingerprint, destinationFolder, fileName, move, cancellationToken);

    /// <param name="isSameFile">Decides whether an existing file with the wanted name is the same file as the source.</param>
    public static PlaceResult Place(
        string sourcePath,
        Func<string, bool> isSameFile,
        string destinationFolder,
        string fileName,
        bool move,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destinationFolder);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        var number = 0;
        while (number <= MaxNumberedNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = Path.Combine(destinationFolder, number == 0 ? fileName : $"{stem} ({number}){extension}");

            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                if (File.Exists(candidate) && isSameFile(candidate))
                {
                    return new PlaceResult(PlaceOutcome.AlreadyThere, candidate);
                }

                number++;
                continue;
            }

            if (TryPlace(sourcePath, candidate, move, cancellationToken))
            {
                return new PlaceResult(PlaceOutcome.Placed, candidate);
            }

            // Something created the name meanwhile: look at the same name again.
        }

        throw new IOException($"No free file name for {fileName} in {destinationFolder}.");
    }

    /// <summary>Returns false (and writes nothing) when <paramref name="destination"/> appeared before the rename.</summary>
    private static bool TryPlace(string source, string destination, bool move, CancellationToken cancellationToken)
    {
        if (move && PathUtil.SameVolume(source, destination))
        {
            // Same drive: a rename, which is instant and never leaves half a file.
            try
            {
                File.Move(source, destination, overwrite: false);
                return true;
            }
            catch (IOException) when (File.Exists(destination))
            {
                return false;
            }
        }

        var part = destination + PartExtension;
        try
        {
            CopyContents(source, part, cancellationToken);
            File.Move(part, destination, overwrite: false);
        }
        catch (IOException) when (File.Exists(destination))
        {
            TryDelete(part);
            return false;
        }
        catch
        {
            TryDelete(part);
            throw;
        }

        if (move)
        {
            File.Delete(source);
        }

        return true;
    }

    private static void CopyContents(string source, string part, CancellationToken cancellationToken)
    {
        var info = new FileInfo(source);
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.SequentialScan))
        // FileMode.Create: a .part file left by a stopped import is Kadri's own and is replaced.
        using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferSize))
        {
            var buffer = new byte[CopyBufferSize];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                output.Write(buffer, 0, read);
            }

            output.Flush(flushToDisk: true);
            if (output.Length != info.Length)
            {
                throw new IOException($"Copy of {source} is incomplete.");
            }
        }

        File.SetCreationTimeUtc(part, info.CreationTimeUtc);
        File.SetLastWriteTimeUtc(part, info.LastWriteTimeUtc);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next run, which replaces it.
        }
    }
}
