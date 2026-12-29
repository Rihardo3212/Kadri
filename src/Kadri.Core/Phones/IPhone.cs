namespace Kadri.Core.Phones;

/// <summary>A photo or video on a phone.</summary>
/// <param name="Path">The phone's own path, for example <c>\Internal Storage\DCIM\100APPLE\IMG_0001.HEIC</c>.</param>
public sealed record PhoneFile(string Path, long Size)
{
    /// <summary>For example <c>IMG_0001.HEIC</c>. Phone paths have a backslash on every system.</summary>
    public string Name => Path[(Path.LastIndexOfAny(['\\', '/']) + 1)..];
}

/// <summary>
/// A connected phone. Implementations only ever read from the phone (PLAN.md 5.9) and wrap device errors
/// in <see cref="IOException"/>.
/// </summary>
public interface IPhone
{
    /// <summary>Stays the same each time the phone is plugged in (serial number where possible).</summary>
    string Id { get; }

    /// <summary>Shown to the user, for example "Anna's iPhone".</summary>
    string Name { get; }

    /// <summary>Lists the photos and videos on the phone.</summary>
    IReadOnlyList<PhoneFile> ListMedia(CancellationToken cancellationToken);

    /// <summary>Copies one file from the phone into <paramref name="destination"/>.</summary>
    void Download(PhoneFile file, Stream destination, CancellationToken cancellationToken);

    /// <summary>Copies the phone's own small preview of a file (a JPEG as a rule). False when it has none.</summary>
    bool TryDownloadThumbnail(PhoneFile file, Stream destination, CancellationToken cancellationToken) => false;

    /// <summary>
    /// Stays connected until the result is disposed, which makes copying many files after <see cref="ListMedia"/> much
    /// quicker. Everything also works without it.
    /// </summary>
    IDisposable KeepOpen() => new NothingToClose();

    private sealed class NothingToClose : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
