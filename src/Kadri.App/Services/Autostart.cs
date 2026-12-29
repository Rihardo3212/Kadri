using Microsoft.Win32;

namespace Kadri.App.Services;

/// <summary>Starts Kadri with Windows, for this Windows user only. No window opens: it waits next to the clock.</summary>
internal static class Autostart
{
    public const string BackgroundArgument = "--background";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Kadri";

    /// <summary>Also called at every start, because the exe may have been moved since.</summary>
    public static void Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on && Environment.ProcessPath is { } exe)
            {
                key.SetValue(Name, $"\"{exe}\" {BackgroundArgument}");
            }
            else
            {
                key.DeleteValue(Name, throwOnMissingValue: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Not allowed on this PC: Kadri then only starts by hand.
        }
    }
}
