using System.Reflection;
using Kadri.App.Localization;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Settings;
using Kadri.Google;

namespace Kadri.App.Services;

/// <summary>Things the screens share: settings, the library, the Google account and dialogs.</summary>
public sealed class AppServices : IDisposable
{
    private GoogleAccount? _google;

    public AppServices(SettingsStore store, bool watchDevices = true)
    {
        Store = store;
        Settings = store.Load();
        WatchDevices = watchDevices;
        Loc.Instance.SetLanguage(Settings.Language);
    }

    public SettingsStore Store { get; }

    public AppSettings Settings { get; }

    /// <summary>False for screenshots and tests: no polling for phones and drives.</summary>
    public bool WatchDevices { get; }

    public IDialogs? Dialogs { get; set; }

    public HttpClient Http { get; } = new() { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>
    /// For Google Photos: no time limit, because a long video can take hours to upload.
    /// <see cref="GooglePhotosClient"/> ends requests that stand still.
    /// </summary>
    public HttpClient PhotosHttp { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static Version Version =>
        typeof(AppServices).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);

    public static string VersionText =>
        typeof(AppServices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? Version.ToString(3);

    /// <summary>How a path is shown. The screenshot tool swaps its temp folder for a tidy one.</summary>
    internal static Func<string, string> DisplayPath { get; set; } = path => path;

    public static string SuggestedLibrary =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Kadri");

    public LibraryPaths? Library => string.IsNullOrWhiteSpace(Settings.LibraryPath) ? null : new LibraryPaths(Settings.LibraryPath);

    /// <summary>True once the library has an index, so counts can be read without creating anything.</summary>
    public bool LibraryHasIndex => Library is { } lib && File.Exists(lib.IndexFile);

    public string GoogleTokenFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Store.Path))!, "google");

    public event EventHandler? SettingsChanged;

    public void Save()
    {
        Store.Save(Settings);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public Importer CreateImporter()
    {
        var options = new ImportOptions
        {
            Layout = Settings.Layout(Loc.Instance.Culture),
            UseModifiedDateFallback = Settings.UseModifiedDateFallback,
        };
        return new Importer(Settings.LibraryPath ?? throw new InvalidOperationException("No library chosen."), options);
    }

    public bool GoogleConfigured =>
        !string.IsNullOrWhiteSpace(Settings.GoogleClientId) && SecretProtector.Unprotect(Settings.GoogleClientSecretProtected) is { Length: > 0 };

    /// <summary>The Google account for the client in Settings, or null when it is not set up.</summary>
    public GoogleAccount? Google
    {
        get
        {
            if (_google is null && GoogleConfigured)
            {
                _google = new GoogleAccount(Settings.GoogleClientId!, SecretProtector.Unprotect(Settings.GoogleClientSecretProtected)!, GoogleTokenFolder);
            }

            return _google;
        }
    }

    /// <summary>Call after the client ID or secret changed.</summary>
    public void ResetGoogle()
    {
        _google?.Dispose();
        _google = null;
    }

    public void Dispose()
    {
        _google?.Dispose();
        Http.Dispose();
        PhotosHttp.Dispose();
    }
}
