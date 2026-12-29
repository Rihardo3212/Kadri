using Avalonia.Media.Imaging;

namespace Kadri.App.Services;

/// <summary>
/// Loads previews in the background, the last one asked for first, so that what is on screen now comes before what was
/// scrolled past. Keeps the latest in memory.
/// </summary>
public static class Thumbnails
{
    private const int Workers = 3;
    private const long MaxCachedPixels = 40_000_000; // 160 MB
    private static readonly Lock Gate = new();
    private static readonly LinkedList<Request> Waiting = [];
    private static readonly Dictionary<(string Path, int Size), LinkedListNode<Cached>> Cache = [];
    private static readonly LinkedList<Cached> Latest = [];
    private static readonly SemaphoreSlim Available = new(0);
    private static long _cachedPixels;
    private static bool _started;

    /// <summary>Makes a preview. The screenshot tool has one of its own for where there is no Windows.</summary>
    internal static Func<string, int, Bitmap?> LoadPreview { get; set; } = ShellThumbnail.Load;

    /// <summary>Requests not finished yet, for the screenshot tool.</summary>
    internal static int Pending => Volatile.Read(ref _pending);

    private static int _pending;

    /// <summary>The preview, or null when there is none or <paramref name="cancellationToken"/> was cancelled first.</summary>
    /// <param name="size">Longest side in pixels, about.</param>
    public static Task<Bitmap?> LoadAsync(string path, int size, CancellationToken cancellationToken)
    {
        // A few sizes, so that a window made a little wider does not load everything again.
        size = size <= 256 ? 256 : size <= 512 ? 512 : 1024;
        var request = new Request(path, size, cancellationToken);
        lock (Gate)
        {
            if (Cache.TryGetValue((path, size), out var node))
            {
                Latest.Remove(node);
                Latest.AddFirst(node);
                return Task.FromResult<Bitmap?>(node.Value.Bitmap);
            }

            Waiting.AddFirst(request);
            if (!_started)
            {
                _started = true;
                for (var i = 0; i < Workers; i++)
                {
                    // Windows' preview makers expect a single-threaded apartment.
                    var thread = new Thread(Work) { IsBackground = true, Name = "Previews", Priority = ThreadPriority.BelowNormal };
                    thread.TrySetApartmentState(ApartmentState.STA); // False only where there are no apartments: the screenshot tool on Linux.
                    thread.Start();
                }
            }
        }

        Interlocked.Increment(ref _pending);
        Available.Release();
        return request.Result.Task;
    }

    private static void Work()
    {
        while (true)
        {
            Available.Wait();
            Request request;
            lock (Gate)
            {
                request = Waiting.First!.Value;
                Waiting.RemoveFirst();
            }

            Bitmap? bitmap = null;
            if (!request.CancellationToken.IsCancellationRequested)
            {
                try
                {
                    bitmap = LoadPreview(request.Path, request.Size);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A damaged file or a faulty codec: shown without a preview.
                }

                if (bitmap is not null)
                {
                    Keep(request, bitmap);
                }
            }

            Interlocked.Decrement(ref _pending);
            request.Result.SetResult(bitmap);
        }
    }

    private static void Keep(Request request, Bitmap bitmap)
    {
        lock (Gate)
        {
            if (Cache.ContainsKey((request.Path, request.Size)))
            {
                return;
            }

            Cache[(request.Path, request.Size)] = Latest.AddFirst(new Cached((request.Path, request.Size), bitmap));
            _cachedPixels += Pixels(bitmap);
            while (_cachedPixels > MaxCachedPixels && Latest.Last is { } oldest && oldest != Latest.First)
            {
                // Not disposed: it may still be on screen.
                Latest.RemoveLast();
                Cache.Remove(oldest.Value.Key);
                _cachedPixels -= Pixels(oldest.Value.Bitmap);
            }
        }
    }

    private static long Pixels(Bitmap bitmap) => (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height;

    private sealed record Request(string Path, int Size, CancellationToken CancellationToken)
    {
        public TaskCompletionSource<Bitmap?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record Cached((string Path, int Size) Key, Bitmap Bitmap);
}
