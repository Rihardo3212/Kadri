using System.Diagnostics;

namespace Kadri.App.Services;

/// <summary>Opens folders, files and web pages with Windows.</summary>
public static class Shell
{
    public static void Open(string pathOrUrl)
    {
        try
        {
            Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            // Nothing sensible to do if Windows can't open it.
        }
    }

    /// <summary>Opens Explorer with the file selected.</summary>
    public static void ShowInFolder(string path)
    {
        try
        {
            Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
        }
    }

    public static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Open(folder);
    }
}

/// <summary>Dialogs the view models need; the main window provides them.</summary>
public interface IDialogs
{
    Task<string?> PickFolderAsync(string title, string? startFolder);
}
