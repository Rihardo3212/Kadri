using System.Diagnostics;
using Kadri.Core.Settings;
using Kadri.Core.Updates;

namespace Kadri.App.Services;

/// <summary>
/// Runs as <c>Kadri.exe.new</c> after the updater closed the old Kadri: waits for it, puts the new exe in place and
/// starts it. Nothing that is running is ever renamed, because a single-file exe still reads from its own file.
/// </summary>
internal static class UpdateHelper
{
    public static int Run(string oldProcessId)
    {
        using var http = new HttpClient();
        var installer = UpdateInstaller.ForHelper(http, Environment.ProcessPath);
        if (installer is null)
        {
            return 1;
        }

        WaitForExit(oldProcessId);

        // The old exe can stay locked for a moment after its process ends (antivirus, Explorer), so try a few times.
        Exception? failure = null;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                installer.Finish();
                failure = null;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failure = ex;
                Thread.Sleep(500);
            }
        }

        if (failure is not null)
        {
            UpdateLog.Write(SettingsStore.DefaultFolder, "Could not put the new Kadri.exe in place", failure);
        }

        // Start whichever Kadri.exe is there now: the new one, or the old one put back.
        if (File.Exists(installer.ExePath))
        {
            Process.Start(new ProcessStartInfo(installer.ExePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(installer.ExePath)!,
            })?.Dispose();
        }

        return failure is null ? 0 : 1;
    }

    private static void WaitForExit(string processId)
    {
        if (!int.TryParse(processId, out var id))
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(id);
            process.WaitForExit(TimeSpan.FromMinutes(1));
        }
        catch (ArgumentException)
        {
            // Already closed.
        }
    }
}

/// <summary>Keeps the details of a failed update in <c>update.log</c> next to the settings, for a bug report.</summary>
internal static class UpdateLog
{
    public static void Write(string folder, string what, Exception error)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(
                Path.Combine(folder, "update.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {AppServices.VersionText}: {what}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never get in the way of the update itself.
        }
    }
}
