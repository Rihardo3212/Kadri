using Kadri.Core.Library;

namespace Kadri.App.Services;

/// <summary>What the library holds now, shared by the screens. Read in the background; use it on the UI thread.</summary>
public sealed class LibraryStore(AppServices app)
{
    private Task? _running;
    private bool _again;
    private long? _freeBytes;

    public LibrarySnapshot Current { get; private set; } = LibrarySnapshot.Empty;

    /// <summary>False until the library was read once, so screens don't claim that it is empty.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Free bytes on the library's drive, or null when unknown.</summary>
    public long? FreeBytes => DemoFreeBytes ?? _freeBytes;

    /// <summary>The screenshot tool sets a fixed number.</summary>
    internal long? DemoFreeBytes { get; set; }

    public event EventHandler? Changed;

    /// <summary>Reads the library again. Calls while it is being read lead to one more read.</summary>
    public Task RefreshAsync()
    {
        _again = true;
        return _running is { IsCompleted: false } ? _running : _running = RunAsync();
    }

    private async Task RunAsync()
    {
        while (_again)
        {
            _again = false;
            var library = app.Library;
            var includeFound = app.Settings.BackUpFoundPhotos;
            try
            {
                (Current, _freeBytes) = library is null
                    ? (LibrarySnapshot.Empty, null)
                    : await Task.Run(() => (LibrarySnapshot.Load(library, includeFound), Kadri.Core.DiskSpace.Free(library.Root)));
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Busy or unreadable: keep what was read last.
            }

            IsLoaded = true;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
