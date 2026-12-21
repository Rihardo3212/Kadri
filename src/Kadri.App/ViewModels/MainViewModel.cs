using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;

namespace Kadri.App.ViewModels;

public enum Page
{
    Connect,
    Import,
    Upload,
    Settings,
}

/// <summary>The window: three steps plus Settings (PLAN.md section 2).</summary>
public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    public MainViewModel(AppServices app)
    {
        App = app;
        Connect = new ConnectViewModel(app);
        Import = new ImportViewModel(app, Connect);
        Upload = new UploadViewModel(app);
        Updater = new UpdaterViewModel(app, () => Import.IsRunning || Upload.IsBusy);
        Settings = new SettingsViewModel(app, Connect, Upload, Updater);

        Connect.GoToImport = () => Show(Page.Import);
        Import.GoToUpload = () => Show(Page.Upload);
        Upload.GoToSettings = () => Show(Page.Settings);
        Import.Finished += (_, _) =>
        {
            Upload.Refresh();
            Connect.RecountAll();
        };

        Current = Connect;
    }

    public AppServices App { get; }

    public ConnectViewModel Connect { get; }

    public ImportViewModel Import { get; }

    public UploadViewModel Upload { get; }

    public SettingsViewModel Settings { get; }

    public UpdaterViewModel Updater { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnect), nameof(IsImport), nameof(IsUpload), nameof(IsSettings))]
    public partial ViewModelBase Current { get; private set; }

    public bool IsConnect => Current == Connect;

    public bool IsImport => Current == Import;

    public bool IsUpload => Current == Upload;

    public bool IsSettings => Current == Settings;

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
            case Page.Import:
                Import.Refresh();
                Current = Import;
                break;
            case Page.Upload:
                Upload.Refresh();
                Current = Upload;
                break;
            case Page.Settings:
                Settings.Refresh();
                Current = Settings;
                break;
            default:
                Current = Connect;
                break;
        }
    }

    public void Dispose()
    {
        Connect.Dispose();
        App.Dispose();
    }
}
