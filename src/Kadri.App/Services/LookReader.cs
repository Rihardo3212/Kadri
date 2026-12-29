using Avalonia.Media.Imaging;
using Kadri.Core.Similar;

namespace Kadri.App.Services;

/// <summary>Looks at pictures through the previews Windows makes, so HEIC and RAW work and big files are not read whole.</summary>
internal static class LookReader
{
    private const int Workers = 2;
    private const int PreviewSize = 256; // One that Windows keeps, so it is quick for photos seen before.

    /// <param name="onLook">Called for each file, one at a time, on a background thread; null when there is no preview.</param>
    public static Task ReadAsync(IReadOnlyList<string> paths, Action<int, PictureLook?> onLook, CancellationToken cancellationToken)
    {
        var next = -1;
        var gate = new Lock();
        var workers = Enumerable.Range(0, Workers).Select(_ =>
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    int i;
                    while (!cancellationToken.IsCancellationRequested && (i = Interlocked.Increment(ref next)) < paths.Count)
                    {
                        var look = Look(paths[i]);
                        lock (gate)
                        {
                            onLook(i, look);
                        }
                    }

                    done.SetResult();
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            })
            { IsBackground = true, Name = "Similar photos", Priority = ThreadPriority.BelowNormal };
            thread.TrySetApartmentState(ApartmentState.STA); // As in Thumbnails.
            thread.Start();
            return done.Task;
        });
        return Task.WhenAll([.. workers]);
    }

    private static PictureLook? Look(string path)
    {
        try
        {
            using var bitmap = Thumbnails.LoadPreview(path, PreviewSize);
            if (bitmap is not WriteableBitmap picture)
            {
                return null;
            }

            using var pixels = picture.Lock();
            unsafe
            {
                var bytes = new ReadOnlySpan<byte>((void*)pixels.Address, pixels.RowBytes * pixels.Size.Height);
                return PictureLook.From(bytes, pixels.Size.Width, pixels.Size.Height, pixels.RowBytes);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null; // A damaged file or a faulty codec.
        }
    }
}
