using Kadri.Core.Backup;
using Kadri.Core.Sorting;

namespace Kadri.Core.Settings;

/// <summary>Everything the user can change, stored in <c>%APPDATA%\Kadri\settings.json</c> (PLAN.md section 4).</summary>
public sealed class AppSettings
{
    /// <summary>"lv", "en", or empty to follow Windows.</summary>
    public string Language { get; set; } = "";

    /// <summary>The library folder, for example <c>D:\Photos</c>. Null until chosen on first run.</summary>
    public string? LibraryPath { get; set; }

    public FolderStyle FolderStyle { get; set; } = FolderStyle.YearMonth;

    public FileNaming FileNaming { get; set; } = FileNaming.Original;

    public bool UseModifiedDateFallback { get; set; }

    /// <summary>Phones that were imported from on this PC, so Home can show when that was.</summary>
    public List<KnownPhone> Phones { get; set; } = [];

    /// <summary>Folders added with "Add folder", shown on the Import screen.</summary>
    public List<string> Folders { get; set; } = [];

    /// <summary>
    /// Also back up files that were in the library folder without being imported. Off by default: a library at the root
    /// of a drive may hold pictures that are no photos, and Kadri can't take them out of Google Photos again.
    /// </summary>
    public bool BackUpFoundPhotos { get; set; }

    public bool DriveMirrorEnabled { get; set; }

    /// <summary>Target for the Drive mirror, for example <c>G:\My Drive\Photos</c>.</summary>
    public string? DriveFolder { get; set; }

    public string? GoogleClientId { get; set; }

    /// <summary>The OAuth client secret, encrypted for the current Windows user (never plain text).</summary>
    public string? GoogleClientSecretProtected { get; set; }

    /// <summary>Album title; <c>{year}</c> is replaced with the year.</summary>
    public string AlbumNameFormat { get; set; } = DefaultAlbumNameFormat;

    /// <summary>Look for a newer Kadri on GitHub Releases at start-up (PLAN.md 5.10).</summary>
    public bool CheckForUpdatesOnStart { get; set; } = true;

    /// <summary>Back up by itself. Off by default: nothing goes to Google unless the user says so.</summary>
    public AutoBackup AutoBackup { get; set; } = AutoBackup.Off;

    /// <summary>When the last automatic backup ended, in UTC.</summary>
    public DateTime? LastAutoBackupUtc { get; set; }

    /// <summary>Stay next to the clock when the window is closed, to notice phones. Off by default.</summary>
    public bool RunInBackground { get; set; }

    /// <summary>With <see cref="RunInBackground"/>: start, without a window, when the user signs in to Windows.</summary>
    public bool StartWithWindows { get; set; }

    public const string DefaultAlbumNameFormat = "Kadri {year}";

    public string AlbumName(int year) =>
        (string.IsNullOrWhiteSpace(AlbumNameFormat) ? DefaultAlbumNameFormat : AlbumNameFormat)
            .Replace("{year}", year.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

    public LayoutOptions Layout(System.Globalization.CultureInfo? monthNames) =>
        new() { Folders = FolderStyle, Naming = FileNaming, MonthNameCulture = monthNames };
}

/// <summary>A phone Kadri has seen before.</summary>
public sealed class KnownPhone
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>"Always import from this phone": start by itself when the phone is plugged in while Kadri is open.</summary>
    public bool AutoImport { get; set; }
}
