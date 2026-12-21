using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Updates;

namespace Kadri.App.ViewModels;

public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    CheckFailed,
    Available,
    Downloading,
    Installing,
    Failed,
}

/// <summary>
/// Finds a newer Kadri on GitHub and installs it: downloads <c>Kadri.exe</c>, checks its SHA-256, swaps it in and
/// restarts. Copies that cannot replace themselves (a build from source, a read-only folder) open the release page.
/// </summary>
public sealed partial class UpdaterViewModel : ViewModelBase
{
    private static readonly Lazy<bool> CanReplaceExe = new(() => UpdateInstaller.CanReplace(Environment.ProcessPath));
    private readonly AppServices _app;
    private readonly Func<bool> _isBusy;
    private (string Key, object?[] Args)? _message;
    private Task _cleanUp = Task.CompletedTask;

    public UpdaterViewModel(AppServices app, Func<bool> isBusy)
    {
        _app = app;
        _isBusy = isBusy;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(ShowBanner), nameof(BannerText), nameof(CanInstallHere), nameof(InstallButtonText))]
    public partial UpdateInfo? Update { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBanner), nameof(IsChecking), nameof(IsWorking), nameof(StatusText), nameof(BannerDetail))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand), nameof(CheckNowCommand))]
    public partial UpdateState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(BannerDetail))]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBanner))]
    public partial bool IsDismissed { get; private set; }

    /// <summary>Set by the app: start the downloaded exe as the update helper and close this Kadri.</summary>
    public Action<string>? StartHelperAndExit { get; set; }

    /// <summary>For screenshots: pretend this copy can replace itself.</summary>
    internal bool? CanReplaceOverride { get; set; }

    public bool HasUpdate => Update is not null;

    public bool ShowBanner => Update is not null && !IsDismissed && State is not (UpdateState.Checking or UpdateState.UpToDate or UpdateState.CheckFailed);

    public bool IsChecking => State == UpdateState.Checking;

    public bool IsWorking => State is UpdateState.Downloading or UpdateState.Installing;

    public bool CanInstallHere => Update?.CanInstall == true && (CanReplaceOverride ?? CanReplaceExe.Value);

    public string InstallButtonText => CanInstallHere ? Loc["UpdateNow"] : Loc["Download"];

    public string BannerText => Update is null ? "" : Loc.Format("UpdateBannerText", Update.Version.ToString(3));

    /// <summary>One line under the banner title: progress, a problem, or what an update keeps.</summary>
    public string BannerDetail => _message is not null || State is not UpdateState.Available
        ? StatusText ?? ""
        : CanInstallHere ? Loc["UpdateKeepsData"] : Loc["UpdateManualOnly"];

    public string? StatusText => _message is { } m
        ? Loc.Format(m.Key, m.Args)
        : State switch
        {
            UpdateState.Checking => Loc["Checking"],
            UpdateState.UpToDate => Loc["UpToDate"],
            UpdateState.Available => Loc.Format("UpdateAvailable", Update?.Version.ToString(3)),
            UpdateState.Downloading => Loc.Format("UpdateDownloading", ((int)Percent).ToString(Loc.Culture)),
            UpdateState.Installing => Loc["UpdateRestarting"],
            _ => null,
        };

    /// <summary>
    /// Deletes what the last update left (the old exe, the helper). The helper is still closing when the new Kadri
    /// starts, so this is retried for a while; a new download waits for it, so it never removes a fresh download.
    /// </summary>
    public void StartCleanUp()
    {
        if (!(CanReplaceOverride ?? CanReplaceExe.Value))
        {
            return;
        }

        var installer = new UpdateInstaller(_app.Http, Environment.ProcessPath!);
        _cleanUp = Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 10 && !installer.CleanUp(); attempt++)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        });
    }

    /// <param name="quiet">At start-up: say nothing if GitHub can't be reached or nothing is new.</param>
    public async Task CheckAsync(bool quiet)
    {
        if (State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing)
        {
            return;
        }

        SetMessage(null);
        var before = State;
        if (!quiet)
        {
            State = UpdateState.Checking;
        }

        try
        {
            Update = await UpdateChecker.CheckAsync(_app.Http, AppServices.Version);
            State = Update is null ? (quiet ? before : UpdateState.UpToDate) : UpdateState.Available;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (quiet)
            {
                State = before;
            }
            else
            {
                State = UpdateState.CheckFailed;
                SetMessage("UpdateFailed", ex.Message);
            }
        }
    }

    /// <summary>Shows an update without asking GitHub, for screenshots.</summary>
    internal void ShowDemo(UpdateInfo update)
    {
        Update = update;
        State = UpdateState.Available;
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task CheckNowAsync() => CheckAsync(quiet: false);

    private bool CanCheck() => State is not (UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing);

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (Update is not { } update)
        {
            return;
        }

        if (!CanInstallHere)
        {
            Shell.Open(update.Url);
            return;
        }

        if (_isBusy())
        {
            SetMessage("UpdateBusy");
            return;
        }

        SetMessage(null);
        Percent = 0;
        State = UpdateState.Downloading;
        var installer = new UpdateInstaller(_app.Http, Environment.ProcessPath!);
        try
        {
            await _cleanUp;
            await installer.DownloadAsync(update, new Progress<double>(p => Percent = p * 100));
            State = UpdateState.Installing;

            // Kadri.exe.new finishes the update once this Kadri has closed (see UpdateHelper).
            StartHelperAndExit?.Invoke(installer.NewPath);
        }
        catch (UpdateChecksumException ex)
        {
            Log(ex);
            State = UpdateState.Failed;
            SetMessage("UpdateChecksumFailed");
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException
                                       or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Nothing was replaced: the running Kadri.exe is untouched.
            Log(ex);
            installer.CleanUp();
            State = UpdateState.Failed;
            SetMessage("UpdateInstallFailed", Describe(ex));
        }
    }

    private static string Describe(Exception ex) => string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;

    private void Log(Exception ex) =>
        UpdateLog.Write(Path.GetDirectoryName(Path.GetFullPath(_app.Store.Path))!, $"Update to {Update?.Tag} failed", ex);

    private bool CanInstall() => Update is not null && State is not (UpdateState.Downloading or UpdateState.Installing);

    [RelayCommand]
    private void OpenReleasePage() => Shell.Open(Update?.Url ?? UpdateChecker.ReleasesPage);

    [RelayCommand]
    private void Dismiss() => IsDismissed = true;

    private void SetMessage(string? key, params object?[] args)
    {
        _message = key is null ? null : (key, args);
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(BannerDetail));
    }
}
