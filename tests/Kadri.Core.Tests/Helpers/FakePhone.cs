using Kadri.Core.Phones;

namespace Kadri.Core.Tests.Helpers;

/// <summary>A phone in memory. Counts downloads and can be told to fail.</summary>
public sealed class FakePhone(string id, string name) : IPhone
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public string Id { get; } = id;

    public string Name { get; } = name;

    public List<string> Downloaded { get; } = [];

    /// <summary>How often the phone was kept open, and whether it still is.</summary>
    public int Sessions { get; private set; }

    public bool IsOpen { get; private set; }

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

    /// <summary>What an iOS update does: the same photos in other folders.</summary>
    public void MoveFolder(string from, string to)
    {
        foreach (var path in _files.Keys.Where(k => k.StartsWith(from, StringComparison.Ordinal)).ToList())
        {
            _files.Remove(path, out var content);
            _files[to + path[from.Length..]] = content!;
        }
    }

    public IDisposable KeepOpen()
    {
        Sessions++;
        IsOpen = true;
        return new Session(this);
    }

    private sealed class Session(FakePhone phone) : IDisposable
    {
        public void Dispose() => phone.IsOpen = false;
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
