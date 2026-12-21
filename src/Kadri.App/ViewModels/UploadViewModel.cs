using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Backup;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Google;

namespace Kadri.App.ViewModels;

public enum PhotosState
{
    NotSetUp,
    SignedOut,
    SignedIn,
    Expired,
}

/// <summary>Screen 3 (PLAN.md section 2): Google Photos (main) and the optional Google Drive copy.</summary>
public sealed partial class UploadViewModel : ViewModelBase
{
    private readonly AppServices _app;
    private CancellationTokenSource? _cts;
    private int _pendingPhotos;
    private int _pendingDrive;
    private int _found;
    private (string Key, object?[] Args)? _photosMessage;
    private (string Key, object?[] Args)? _driveMessage;

    public UploadViewModel(AppServices app)
    {
        _app = app;
        app.SettingsChanged += (_, _) => Refresh();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSetUp), nameof(NeedsSignIn), nameof(CanUploadPhotos), nameof(SignInButtonText), nameof(StatusText), nameof(IsSignedIn))]
    public partial PhotosState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(CanUploadPhotos), nameof(CanCopyToDrive))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string? ProgressText { get; private set; }

    [ObservableProperty]
    public partial bool IsSigningIn { get; private set; }

    public bool IsIdle => !IsBusy;

    public bool IsNotSetUp => State == PhotosState.NotSetUp;

    public bool IsSignedIn => State == PhotosState.SignedIn;

    public bool NeedsSignIn => State is PhotosState.SignedOut or PhotosState.Expired;

    public bool CanUploadPhotos => State == PhotosState.SignedIn && IsIdle && _pendingPhotos > 0;

    public string SignInButtonText => State == PhotosState.Expired ? Loc["SignInAgain"] : Loc["SignIn"];

    public string StatusText => State switch
    {
        PhotosState.SignedIn => Loc["SignedIn"],
        PhotosState.Expired => Loc["SignInExpired"],
        PhotosState.SignedOut => Loc["SignedOut"],
        _ => Loc["PhotosNotSetUp"],
    };

    public string PendingPhotosText =>
        !_app.LibraryHasIndex ? Loc["ImportFirst"] : _pendingPhotos == 0 ? Loc["AllUploaded"] : Loc.Plural("PendingPhotos", _pendingPhotos);

    /// <summary>Photos that were in the library folder already are left out unless Settings says otherwise.</summary>
    public string? FoundText => _found > 0 ? Loc.Plural("FoundNotIncluded", _found) : null;

    public string? PhotosMessage => _photosMessage is { } m ? Loc.Format(m.Key, m.Args) : null;

    public bool DriveEnabled => _app.Settings.DriveMirrorEnabled;

    public bool DriveHasFolder => !string.IsNullOrWhiteSpace(_app.Settings.DriveFolder);

    public string DriveCardText => Loc.Format("DriveCardText", AppServices.DisplayPath(_app.Settings.DriveFolder ?? ""));

    public string PendingDriveText =>
        !_app.LibraryHasIndex ? Loc["ImportFirst"] : _pendingDrive == 0 ? Loc["AllCopied"] : Loc.Plural("PendingDrive", _pendingDrive);

    public bool CanCopyToDrive => DriveHasFolder && IsIdle && _pendingDrive > 0;

    public string? DriveMessage => _driveMessage is { } m ? Loc.Format(m.Key, m.Args) : null;

    public Action? GoToSettings { get; set; }

    /// <summary>Restores a saved Google sign-in without opening the browser.</summary>
    public async Task InitializeAsync()
    {
        if (_app.Google is { } google)
        {
            try
            {
                await google.TryRestoreAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or System.Security.Cryptography.CryptographicException or Newtonsoft.Json.JsonException)
            {
            }
        }

        Refresh();
    }

    /// <summary>Reads the counts and sign-in state again.</summary>
    public void Refresh()
    {
        if (State != PhotosState.Expired || _app.Google is null)
        {
            State = _app.Google switch
            {
                null => PhotosState.NotSetUp,
                { IsSignedIn: true } => PhotosState.SignedIn,
                _ => PhotosState.SignedOut,
            };
        }

        _pendingPhotos = 0;
        _pendingDrive = 0;
        _found = 0;
        if (_app.LibraryHasIndex && _app.Library is { } library)
        {
            try
            {
                using var index = LibraryIndex.Open(library);
                _pendingPhotos = index.CountNotUploaded(UploadTargets.GooglePhotos, _app.Settings.BackUpFoundPhotos);
                _pendingDrive = index.CountNotUploaded(UploadTargets.GoogleDrive, _app.Settings.BackUpFoundPhotos);
                if (!_app.Settings.BackUpFoundPhotos)
                {
                    _found = index.CountNotUploaded(UploadTargets.GooglePhotos, includeFound: true) - _pendingPhotos;
                }
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
            {
            }
        }

        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (_app.Google is not { } google)
        {
            return;
        }

        IsSigningIn = true;
        _photosMessage = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await google.SignInAsync(cts.Token);
            State = PhotosState.SignedIn;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _photosMessage = ("SignInFailed", [ex.Message]);
        }
        finally
        {
            IsSigningIn = false;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task UploadPhotosAsync()
    {
        if (_app.Google is not { } google || _app.Library is not { } library)
        {
            return;
        }

        _photosMessage = null;
        await RunAsync(async (progress, token) =>
        {
            try
            {
                var client = new GooglePhotosClient(_app.PhotosHttp, google);
                var uploader = new PhotosUploader(library, client, _app.Settings.AlbumName, includeFound: _app.Settings.BackUpFoundPhotos);
                var summary = await uploader.UploadAsync(progress, token);
                _photosMessage = summary.Problem is { } problem
                    ? ("UploadDoneProblem", [summary.Uploaded, summary.Failed, summary.Missing, problem])
                    : ("UploadDone", [summary.Uploaded, summary.Failed, summary.Missing]);
            }
            catch (SignInRequiredException)
            {
                State = PhotosState.Expired;
                _photosMessage = ("SignInExpired", []);
            }
            catch (OperationCanceledException)
            {
                _photosMessage = ("UploadStopped", []);
            }
            catch (Exception ex) when (ex is GooglePhotosException or HttpRequestException or IOException)
            {
                _photosMessage = ("UploadFailed", [ex.Message]);
            }
        }, "Uploading");
    }

    [RelayCommand]
    private async Task CopyToDriveAsync()
    {
        if (_app.Library is not { } library || _app.Settings.DriveFolder is not { } folder)
        {
            return;
        }

        _driveMessage = null;
        await RunAsync(async (progress, token) =>
        {
            try
            {
                var summary = await new DriveMirror(library, folder, includeFound: _app.Settings.BackUpFoundPhotos).RunAsync(progress, token);
                _driveMessage = ("DriveDone", [summary.Copied, summary.AlreadyThere, summary.Failed]);
            }
            catch (OperationCanceledException)
            {
                _driveMessage = ("UploadStopped", []);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _driveMessage = ("DriveFailed", [ex.Message]);
            }
        }, "Copying");
    }

    /// <summary>For screenshots: show a state without a real Google account.</summary>
    internal void ShowDemoState(PhotosState state)
    {
        State = state;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void OpenSettings() => GoToSettings?.Invoke();

    private async Task RunAsync(Func<IProgress<ImportProgress>, CancellationToken, Task> work, string progressKey)
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Percent = 0;
        ProgressText = null;
        var progress = new Progress<ImportProgress>(p =>
        {
            Percent = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
            ProgressText = Loc.Format(progressKey, Math.Min(p.Done + 1, p.Total).ToString("N0", Loc.Culture), p.Total.ToString("N0", Loc.Culture));
        });
        try
        {
            await work(progress, _cts.Token);
        }
        finally
        {
            IsBusy = false;
            ProgressText = null;
            _cts.Dispose();
            _cts = null;
            Refresh();
        }
    }
}
