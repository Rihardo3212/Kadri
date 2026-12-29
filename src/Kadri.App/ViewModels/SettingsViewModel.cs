using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Backup;
using Kadri.Core.Sorting;
using Kadri.Google;

namespace Kadri.App.ViewModels;

public sealed record LanguageOption(string Code, string NameKey)
{
    public string Name => Kadri.App.Localization.Loc.Instance[NameKey];
}

/// <summary>Screen 4 (PLAN.md section 2): language, library, layout, Google, About.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _app;
    private readonly ConnectViewModel _connect;
    private readonly UploadViewModel _upload;
    private (string Key, object?[] Args)? _googleMessage;
    private (string Key, object?[] Args)? _driveMessage;

    public SettingsViewModel(AppServices app, ConnectViewModel connect, UploadViewModel upload, UpdaterViewModel updater)
    {
        Updater = updater;
        _app = app;
        _connect = connect;
        _upload = upload;
        Languages = [new("", "LanguageWindows"), new("lv", "LanguageLv"), new("en", "LanguageEn")];
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code == app.Settings.Language) ?? Languages[0];
        ClientId = app.Settings.GoogleClientId ?? "";
        ClientSecret = SecretProtector.Unprotect(app.Settings.GoogleClientSecretProtected) ?? "";
        AlbumNameFormat = app.Settings.AlbumNameFormat;
    }

    public IReadOnlyList<LanguageOption> Languages { get; }

    [ObservableProperty]
    public partial LanguageOption SelectedLanguage { get; set; }

    public string LibraryPath => _app.Settings.LibraryPath is { } path ? AppServices.DisplayPath(path) : Loc["NotChosen"];

    public bool IsYearMonth
    {
        get => _app.Settings.FolderStyle == FolderStyle.YearMonth;
        set => SetFolderStyle(value, FolderStyle.YearMonth);
    }

    public bool IsYearMonthName
    {
        get => _app.Settings.FolderStyle == FolderStyle.YearMonthName;
        set => SetFolderStyle(value, FolderStyle.YearMonthName);
    }

    public bool IsYear
    {
        get => _app.Settings.FolderStyle == FolderStyle.Year;
        set => SetFolderStyle(value, FolderStyle.Year);
    }

    public string YearMonthExample => Path.Combine("2019", "2019-07");

    public string YearMonthNameExample => Path.Combine("2019", LibraryLayout.MonthFolderName(7, Loc.Culture));

    public string YearExample => "2019";

    public bool IsOriginalNames
    {
        get => _app.Settings.FileNaming == FileNaming.Original;
        set => SetNaming(value, FileNaming.Original);
    }

    public bool IsDateTimeNames
    {
        get => _app.Settings.FileNaming == FileNaming.DateTime;
        set => SetNaming(value, FileNaming.DateTime);
    }

    public bool UseModifiedDate
    {
        get => _app.Settings.UseModifiedDateFallback;
        set
        {
            _app.Settings.UseModifiedDateFallback = value;
            _app.Save();
            OnPropertyChanged();
        }
    }

    public bool BackUpFound
    {
        get => _app.Settings.BackUpFoundPhotos;
        set
        {
            _app.Settings.BackUpFoundPhotos = value;
            _app.Save();
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial string ClientId { get; set; }

    [ObservableProperty]
    public partial string ClientSecret { get; set; }

    [ObservableProperty]
    public partial string AlbumNameFormat { get; set; }

    public bool IsSignedIn => _app.Google?.IsSignedIn == true;

    public string? GoogleMessage => _googleMessage is { } m ? Loc.Format(m.Key, m.Args) : null;

    public bool DriveEnabled
    {
        get => _app.Settings.DriveMirrorEnabled;
        set
        {
            _app.Settings.DriveMirrorEnabled = value;
            if (value && string.IsNullOrWhiteSpace(_app.Settings.DriveFolder))
            {
                FindDrive();
            }

            _app.Save();
            OnPropertyChanged();
        }
    }

    public string DriveFolder => _app.Settings.DriveFolder is { } path ? AppServices.DisplayPath(path) : Loc["NotChosen"];

    public string? DriveMessage => _driveMessage is { } m ? Loc.Format(m.Key, m.Args) : null;

    public bool IsBackupOff
    {
        get => _app.Settings.AutoBackup == AutoBackup.Off;
        set => SetAutoBackup(value, AutoBackup.Off);
    }

    public bool IsBackupDaily
    {
        get => _app.Settings.AutoBackup == AutoBackup.Daily;
        set => SetAutoBackup(value, AutoBackup.Daily);
    }

    public bool IsBackupWeekly
    {
        get => _app.Settings.AutoBackup == AutoBackup.Weekly;
        set => SetAutoBackup(value, AutoBackup.Weekly);
    }

    public bool RunInBackground
    {
        get => _app.Settings.RunInBackground;
        set
        {
            _app.Settings.RunInBackground = value;
            _app.Save();
            _app.ApplyAutostart();
            OnPropertyChanged();
        }
    }

    public bool StartWithWindows
    {
        get => _app.Settings.StartWithWindows;
        set
        {
            _app.Settings.StartWithWindows = value;
            _app.Save();
            _app.ApplyAutostart();
            OnPropertyChanged();
        }
    }

    public string VersionText => Loc.Format("Version", AppServices.VersionText);

    public UpdaterViewModel Updater { get; }

    public bool CheckOnStart
    {
        get => _app.Settings.CheckForUpdatesOnStart;
        set
        {
            _app.Settings.CheckForUpdatesOnStart = value;
            _app.Save();
            OnPropertyChanged();
        }
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (value is null || value.Code == _app.Settings.Language)
        {
            return;
        }

        _app.Settings.Language = value.Code;
        _app.Save();
        Loc.SetLanguage(value.Code);
    }

    [RelayCommand]
    private async Task ChangeLibraryAsync()
    {
        if (_app.Dialogs is null)
        {
            return;
        }

        var folder = await _app.Dialogs.PickFolderAsync(Loc["LibraryPickerTitle"], _app.Settings.LibraryPath);
        if (folder is not null)
        {
            _connect.SetLibrary(folder);
            OnPropertyChanged(nameof(LibraryPath));
        }
    }

    [RelayCommand]
    private void SaveGoogle()
    {
        _app.Settings.GoogleClientId = string.IsNullOrWhiteSpace(ClientId) ? null : ClientId.Trim();
        _app.Settings.GoogleClientSecretProtected = string.IsNullOrWhiteSpace(ClientSecret) ? null : SecretProtector.Protect(ClientSecret.Trim());
        _app.Settings.AlbumNameFormat = string.IsNullOrWhiteSpace(AlbumNameFormat) ? Kadri.Core.Settings.AppSettings.DefaultAlbumNameFormat : AlbumNameFormat.Trim();
        _app.ResetGoogle();
        _app.Save();
        _googleMessage = ("Saved", []);
        _ = _upload.InitializeAsync();
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (_app.Google is { } google)
        {
            await google.SignOutAsync(CancellationToken.None);
        }

        _upload.Refresh();
        OnPropertyChanged(nameof(IsSignedIn));
    }

    [RelayCommand]
    private void FindDrive()
    {
        if (DriveMirror.FindMyDrive() is { } myDrive)
        {
            SetDriveFolder(Path.Combine(myDrive, "Photos"));
        }
        else
        {
            _driveMessage = ("DriveNotFound", []);
            OnPropertyChanged(nameof(DriveMessage));
        }
    }

    [RelayCommand]
    private async Task ChooseDriveAsync()
    {
        if (_app.Dialogs is null)
        {
            return;
        }

        var folder = await _app.Dialogs.PickFolderAsync(Loc["DrivePickerTitle"], _app.Settings.DriveFolder);
        if (folder is not null)
        {
            SetDriveFolder(folder);
        }
    }

    [RelayCommand]
    private static void OpenGitHub() => Shell.Open("https://github.com/Rihardo3212/Kadri");

    /// <summary>Called when the page is shown.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);

    private void SetDriveFolder(string folder)
    {
        if (_app.Library is { } library && (library.Contains(folder) || Kadri.Core.Library.LibraryPaths.IsInside(library.Root, folder)))
        {
            _driveMessage = ("DriveInsideLibrary", []);
        }
        else
        {
            _app.Settings.DriveFolder = folder;
            _app.Save();
            _driveMessage = null;
        }

        OnPropertyChanged(nameof(DriveFolder));
        OnPropertyChanged(nameof(DriveMessage));
    }

    private void SetFolderStyle(bool on, FolderStyle style)
    {
        if (on && _app.Settings.FolderStyle != style)
        {
            _app.Settings.FolderStyle = style;
            _app.Save();
            OnPropertyChanged(nameof(IsYearMonth));
            OnPropertyChanged(nameof(IsYearMonthName));
            OnPropertyChanged(nameof(IsYear));
        }
    }

    private void SetAutoBackup(bool on, AutoBackup every)
    {
        if (on && _app.Settings.AutoBackup != every)
        {
            _app.Settings.AutoBackup = every;
            _app.Save();
            OnPropertyChanged(nameof(IsBackupOff));
            OnPropertyChanged(nameof(IsBackupDaily));
            OnPropertyChanged(nameof(IsBackupWeekly));
        }
    }

    private void SetNaming(bool on, FileNaming naming)
    {
        if (on && _app.Settings.FileNaming != naming)
        {
            _app.Settings.FileNaming = naming;
            _app.Save();
            OnPropertyChanged(nameof(IsOriginalNames));
            OnPropertyChanged(nameof(IsDateTimeNames));
        }
    }
}
