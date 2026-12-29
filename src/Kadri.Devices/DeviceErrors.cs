using System.Runtime.InteropServices;
using MediaDevices;

namespace Kadri.Devices;

/// <summary>
/// Turns what the MediaDevices library throws into what <see cref="Core.Phones.IPhone"/> promises. The library works on
/// its own thread and hands most errors back inside an <see cref="AggregateException"/>, also a pressed Stop.
/// </summary>
internal static class DeviceErrors
{
    /// <summary>Runs <paramref name="action"/>; device errors become an <see cref="IOException"/> that starts with the phone's name.</summary>
    public static T Wrap<T>(string phoneName, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (Unwrap(ex) is OperationCanceledException and var stopped)
        {
            throw new OperationCanceledException(stopped.Message, stopped, ((OperationCanceledException)stopped).CancellationToken);
        }
        catch (Exception ex) when (ex is AggregateException && Unwrap(ex) is IOException)
        {
            throw Unwrap(ex); // As it is, so a full drive is still recognised.
        }
        catch (Exception ex) when (IsDeviceError(ex) && Unwrap(ex) is not IOException)
        {
            throw new IOException($"{phoneName}: {Unwrap(ex).Message}", ex);
        }
    }

    /// <summary>True when the phone (or Windows, on its behalf) failed, rather than Kadri.</summary>
    public static bool IsDeviceError(Exception ex) =>
        Unwrap(ex) is MediaDeviceException or NotConnectedException or COMException or IOException
            or InvalidOperationException or UnauthorizedAccessException or NotSupportedException;

    private static Exception Unwrap(Exception ex) =>
        ex is AggregateException aggregate && aggregate.Flatten().InnerExceptions is [var inner, ..] ? inner : ex;
}
