using System.Net;

namespace Kadri.Google;

/// <summary>A file as a request body that tells when bytes were sent, so a slow upload can be told from a stuck one.</summary>
internal sealed class FileUploadContent : HttpContent
{
    private const int BufferSize = 128 * 1024;
    private readonly FileStream _file;
    private readonly Action _bytesSent;

    /// <exception cref="IOException">Straight away when the file can't be opened, not as a network error later.</exception>
    public FileUploadContent(string path, Action bytesSent)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        _bytesSent = bytesSent;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        _file.Position = 0;
        var buffer = new byte[BufferSize];
        int read;
        while ((read = await _file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            _bytesSent();
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _file.Length;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _file.Dispose();
        }

        base.Dispose(disposing);
    }
}
