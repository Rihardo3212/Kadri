using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Backup;
using Kadri.Core.Import;
using Kadri.Google;

namespace Kadri.App.ViewModels;

public enum PhotosState
{
    NotSetUp,
    SignedOut,
    SignedIn,
    Expired,
}

/// <summary>Backing up, as shown on Home: Google Photos (main) and the optional Google Drive copy.</summary>
public sealed partial class UploadViewModel : ViewModelBase
{
    private readonly AppServices _app;
    private CancellationTokenSource? _cts;
    private int _pendingPhotos;
    private int _pendingDrive;
    private int _found;
    private bool _stopped;
    private (string Key, object?[] Args)? _photosMessage;
    private (string Key, object?[] Args)? _driveMessage;

    public UploadViewModel(AppServices app)
    {
        _app = app;
        app.SettingsChanged += (_, _) => Refresh();
        app.Photos.Changed += (_, _) => UpdateCounts();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSetUp), nameof(NeedsSignIn), nameof(SignInButtonText), nameof(StatusText), nameof(WillUpload), nameof(CanBackUp))]
    [NotifyCanExecuteChangedFor(nameof(BackUpCommand))]
    public partial PhotosState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBackUp))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(BackUpCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string? ProgressText { get; private set; }

    [ObservableProperty]
    public partial bool IsSigningIn { get; private set; }

    public bool IsNotSetUp => State == PhotosState.NotSetUp;

    public bool NeedsSignIn => State is PhotosState.SignedOut or PhotosState.Expired;

    public int PendingPhotos => _pendingPhotos;

    public bool WillUpload => State == PhotosState.SignedIn && _pendingPhotos > 0;

    public bool WillCopy => _app.Settings.DriveMirrorEnabled && DriveHasFolder && _pendingDrive > 0;

    /// <summary>There is somewhere to back up to.</summary>
    public bool IsReady => State == PhotosState.SignedIn || (_app.Settings.DriveMirrorEnabled && DriveHasFolder);

    /// <summary>The last backup got to its end, or the user stopped it: no reason to start again by itself.</summary>
    public bool IsSettled { get; private set; }

    public bool CanBackUp => !IsBusy && (WillUpload || WillCopy);

    public string SignInButtonText => State == PhotosState.Expired ? Loc["SignInAgain"] : Loc["SignIn"];

    public string StatusText => State switch
    {
        PhotosState.SignedIn => Loc["SignedIn"],
        PhotosState.Expired => Loc["SignInExpired"],
        PhotosState.SignedOut => Loc["SignedOut"],
        _ => Loc["PhotosNotSetUp"],
    };

    /// <summary>Photos that were in the library folder already are left out unless Settings says otherwise.</summary>
    public string? FoundText => _found > 0 ? Loc.Plural("FoundNotIncluded", _found) : null;

    public string? PhotosMessage => _photosMessage is { } m ? Loc.Format(m.Key, m.Args) : null;

    public bool DriveHasFolder => !string.IsNullOrWhiteSpace(_app.Settings.DriveFolder);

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

        OnPropertyChanged(string.Empty);
        _ = _app.Photos.RefreshAsync();
    }

    private void UpdateCounts()
    {
        var library = _app.Photos.Current;
        _pendingPhotos = library.Items.Count(i => !library.Whole(i, p => p.InPhotos));
        _pendingDrive = library.Items.Count(i => !library.Whole(i, p => p.InDrive));
        _found = library.Found.Count;
        BackUpCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Sends what is new to Google Photos and, if turned on, copies it to Google Drive.</summary>
    [RelayCommand(CanExecute = nameof(CanBackUp))]
    private async Task BackUpAsync()
    {
        var copy = WillCopy;
        _photosMessage = null;
        _driveMessage = null;
        _stopped = false;
        IsSettled = true;
        if (WillUpload)
        {
            await UploadPhotosAsync();
        }

        if (copy && !_stopped)
        {
            await CopyToDriveAsync();
        }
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
                IsSettled &= summary.Problem is null;
                _photosMessage = summary.Problem is { } problem
                    ? ("UploadDoneProblem", [summary.Uploaded, summary.Failed, summary.Missing, problem])
                    : ("UploadDone", [summary.Uploaded, summary.Failed, summary.Missing]);
            }
            catch (SignInRequiredException)
            {
                IsSettled = false;
                State = PhotosState.Expired;
                _photosMessage = ("SignInExpired", []);
            }
            catch (OperationCanceledException)
            {
                _photosMessage = ("UploadStopped", []);
            }
            catch (Exception ex) when (ex is GooglePhotosException or HttpRequestException or IOException)
            {
                IsSettled = false;
                _photosMessage = ("UploadFailed", [ex.Message]);
            }
        }, "Uploading");
    }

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
                IsSettled &= summary.Failed == 0 || summary.Copied > 0; // When all fail, the folder is out of reach.
                _driveMessage = ("DriveDone", [summary.Copied, summary.AlreadyThere, summary.Failed]);
            }
            catch (OperationCanceledException)
            {
                _driveMessage = ("UploadStopped", []);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                IsSettled = false;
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
    private void Stop()
    {
        _stopped = true;
        _cts?.Cancel();
    }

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
