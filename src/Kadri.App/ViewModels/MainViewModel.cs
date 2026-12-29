using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Backup;

namespace Kadri.App.ViewModels;

public enum Page
{
    Home,
    Library,
    Import,
    Dates,
    Similar,
    Settings,
}

/// <summary>The window and its pages (PLAN.md section 2).</summary>
public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);
    private readonly DispatcherTimer? _schedule;
    private DateTime _nextTryUtc;
    private PhoneArrivalViewModel? _arrival;

    public MainViewModel(AppServices app)
    {
        App = app;
        Connect = new ConnectViewModel(app);
        Import = new ImportViewModel(app, Connect);
        Upload = new UploadViewModel(app);
        Home = new HomeViewModel(app, Connect, Upload);
        Library = new LibraryViewModel(app);
        Dates = new DatesViewModel(app);
        Similar = new SimilarViewModel(app);
        Updater = new UpdaterViewModel(app, () => Import.IsRunning || Upload.IsBusy);
        Settings = new SettingsViewModel(app, Connect, Upload, Updater);

        Home.GoToImport = () => Show(Page.Import);
        Home.ImportPhone = card => _ = ImportPhoneAsync(card, backUp: false);
        Import.GoHome = () => Show(Page.Home);
        Import.GoToDates = () => Show(Page.Dates);
        Upload.GoToSettings = () => Show(Page.Settings);
        Import.Finished += (_, _) =>
        {
            Upload.Refresh();
            Connect.RecountAll();
        };
        Connect.PhoneHasNewPhotos += (_, card) => OnPhoneHasNewPhotos(card);
        Connect.PhonesChanged += (_, _) =>
        {
            // Unplugged while the window asks about it.
            if (_arrival is { } arrival && !Connect.Phones.Contains(arrival.Card))
            {
                arrival.Close();
            }
        };

        Library.GoToSimilar = () => Show(Page.Similar);
        Similar.GoToLibrary = () => Show(Page.Library);

        Current = Home;
        if (app.WatchDevices)
        {
            _schedule = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _schedule.Tick += async (_, _) => await BackUpIfDueAsync();
            _schedule.Start();
        }
    }

    public AppServices App { get; }

    public HomeViewModel Home { get; }

    public LibraryViewModel Library { get; }

    public ConnectViewModel Connect { get; }

    public ImportViewModel Import { get; }

    public DatesViewModel Dates { get; }

    public SimilarViewModel Similar { get; }

    public UploadViewModel Upload { get; }

    public SettingsViewModel Settings { get; }

    public UpdaterViewModel Updater { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome), nameof(IsLibrary), nameof(IsInLibrary), nameof(IsImport), nameof(IsDates), nameof(IsSettings), nameof(ScrollingPage))]
    public partial ViewModelBase Current { get; private set; }

    /// <summary>The page inside the window's scroll area; the Library scrolls by itself.</summary>
    public ViewModelBase? ScrollingPage => IsLibrary ? null : Current;

    public bool IsHome => Current == Home;

    public bool IsLibrary => Current == Library;

    /// <summary>Similar photos are reached from the Library and have no place of their own in the menu.</summary>
    public bool IsInLibrary => IsLibrary || Current == Similar;

    public bool IsImport => Current == Import;

    public bool IsDates => Current == Dates;

    public bool IsSettings => Current == Settings;

    /// <summary>A phone with new photos was plugged in: show the small window.</summary>
    public event EventHandler<PhoneArrivalViewModel>? PhoneArrived;

    /// <summary>The user pressed Import in the small window: show the big one.</summary>
    public event EventHandler? ImportStarted;

    public async Task InitializeAsync()
    {
        if (App.Settings.CheckForUpdatesOnStart)
        {
            _ = Updater.CheckAsync(quiet: true);
        }

        await Upload.InitializeAsync();
    }

    [RelayCommand]
    public void Show(Page page)
    {
        switch (page)
        {
            case Page.Library:
                Library.Show();
                Current = Library;
                break;
            case Page.Import:
                Current = Import;
                break;
            case Page.Dates:
                Current = Dates;
                break;
            case Page.Similar:
                Similar.Show();
                Current = Similar;
                break;
            case Page.Settings:
                Settings.Refresh();
                Current = Settings;
                break;
            default:
                Current = Home;
                break;
        }

        if (page != Page.Library)
        {
            Library.Hide();
        }
    }

    public void Dispose()
    {
        _schedule?.Stop();
        _arrival?.Dispose();
        Similar.Dispose();
        Connect.Dispose();
        App.Dispose();
    }

    /// <summary>The automatic backup, when the user turned it on. Asks for nothing: without a sign-in it does not start.</summary>
    internal async Task BackUpIfDueAsync()
    {
        var now = DateTime.UtcNow;
        if (now < _nextTryUtc
            || Import.IsRunning
            || !Upload.CanBackUp
            || !BackupSchedule.IsDue(App.Settings.AutoBackup, App.Settings.LastAutoBackupUtc?.ToLocalTime(), now.ToLocalTime()))
        {
            return;
        }

        await Upload.BackUpCommand.ExecuteAsync(null);
        if (Upload.IsSettled)
        {
            App.Settings.LastAutoBackupUtc = DateTime.UtcNow;
            App.Save();
        }
        else
        {
            _nextTryUtc = DateTime.UtcNow + RetryAfter; // Offline, for example.
        }
    }

    internal PhoneArrivalViewModel CreateArrival(SourceCardViewModel card) =>
        new(App, card, Upload.IsReady, c =>
        {
            ImportStarted?.Invoke(this, EventArgs.Empty);
            _ = ImportPhoneAsync(c, Upload.IsReady);
        });

    private void OnPhoneHasNewPhotos(SourceCardViewModel card)
    {
        if (Import.IsRunning)
        {
            return; // The phones are counted again when it ends.
        }

        if (App.AlwaysImports(card.Phone!))
        {
            card.IsAnnounced = true;
            _ = ImportPhoneAsync(card, backUp: false);
        }
        else if (!card.WasThereAtStart && _arrival is null)
        {
            card.IsAnnounced = true;
            var arrival = _arrival = CreateArrival(card);
            arrival.Closed += (_, _) => _arrival = null;
            PhoneArrived?.Invoke(this, arrival);
        }
    }

    private async Task ImportPhoneAsync(SourceCardViewModel card, bool backUp)
    {
        if (Import.IsRunning)
        {
            Show(Page.Import);
            return;
        }

        _arrival?.Close();
        Show(Page.Import);
        if (await Import.ImportFromAsync([card]) && backUp)
        {
            await App.Photos.RefreshAsync();
            if (Upload.BackUpCommand.CanExecute(null))
            {
                Show(Page.Home);
                await Upload.BackUpCommand.ExecuteAsync(null);
            }
        }
    }
}
