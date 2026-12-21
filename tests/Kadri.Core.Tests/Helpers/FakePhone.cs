using Kadri.Core.Phones;

namespace Kadri.Core.Tests.Helpers;

/// <summary>A phone in memory. Counts downloads and can be told to fail.</summary>
public sealed class FakePhone(string id, string name) : IPhone
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public string Id { get; } = id;

    public string Name { get; } = name;

    public List<string> Downloaded { get; } = [];

    /// <summary>Paths whose download throws an <see cref="IOException"/>.</summary>
    public HashSet<string> Broken { get; } = [];

    /// <summary>Called before each download, for example to press Stop.</summary>
    public Action<PhoneFile>? BeforeDownload { get; set; }

    /// <summary>Writes files in pieces of this size, the way Windows does.</summary>
    public int PieceSize { get; init; } = int.MaxValue;

    /// <summary>Called after each piece with the bytes written so far.</summary>
    public Action<int>? AfterPiece { get; set; }

    public int LastWritten { get; private set; }

    public FakePhone Add(string path, byte[] content)
    {
        _files[path] = content;
        return this;
    }

    public IReadOnlyList<PhoneFile> ListMedia(CancellationToken cancellationToken) =>
        [.. _files.Select(f => new PhoneFile(f.Key, f.Value.Length))];

    public void Download(PhoneFile file, Stream destination, CancellationToken cancellationToken)
    {
        BeforeDownload?.Invoke(file);
        cancellationToken.ThrowIfCancellationRequested();
        if (Broken.Contains(file.Path))
        {
            throw new IOException("The device stopped responding.");
        }

        Downloaded.Add(file.Path);
        LastWritten = 0;
        foreach (var piece in _files[file.Path].Chunk(PieceSize))
        {
            destination.Write(piece);
            LastWritten += piece.Length;
            AfterPiece?.Invoke(LastWritten);
        }
    }
}
