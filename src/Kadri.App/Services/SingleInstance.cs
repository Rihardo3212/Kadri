using System.Runtime.InteropServices;

namespace Kadri.App.Services;

/// <summary>
/// One Kadri at a time: starting it again brings the running one to the front. Needed since it can run without a window,
/// and two of them must not import into the same library.
/// </summary>
internal static class SingleInstance
{
    private const int AnyProcess = -1;
    private static EventWaitHandle? _show;

    /// <summary>False when Kadri runs already.</summary>
    /// <param name="showOther">Ask the running one to open its window.</param>
    public static bool TryStart(bool showOther)
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Kadri.Show", out var isFirst);
        if (isFirst)
        {
            return true;
        }

        if (showOther)
        {
            // Windows only lets the program that the user just started pass the front on.
            _ = AllowSetForegroundWindow(AnyProcess);
            _show.Set();
        }

        _show.Dispose();
        _show = null;
        return false;
    }

    /// <summary>Calls <paramref name="show"/>, on a thread of its own, each time Kadri is started again.</summary>
    public static void WhenStartedAgain(Action show)
    {
        if (_show is not { } signal)
        {
            return;
        }

        new Thread(() =>
        {
            while (signal.WaitOne())
            {
                show();
            }
        })
        { IsBackground = true, Name = "Started again" }.Start();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
