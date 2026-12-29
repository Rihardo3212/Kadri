using System.Reflection;
using Kadri.App.Localization;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Phones;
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
        Photos = new LibraryStore(this);
        Loc.Instance.SetLanguage(Settings.Language);
    }

    public SettingsStore Store { get; }

    public AppSettings Settings { get; }

    /// <summary>The photos in the library, as last read.</summary>
    public LibraryStore Photos { get; }

    public DateTime Today => DemoToday ?? DateTime.Today;

    /// <summary>The screenshot tool sets a fixed day.</summary>
    internal DateTime? DemoToday { get; set; }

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

    public string GoogleTokenFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Store.Path))!, "google");

    public event EventHandler? SettingsChanged;

    public void Save()
    {
        Store.Save(Settings);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Tells Windows whether to start Kadri. Not for a demo, which must leave the user's own Kadri alone.</summary>
    public void ApplyAutostart()
    {
        if (WatchDevices)
        {
            Autostart.Set(Settings is { RunInBackground: true, StartWithWindows: true });
        }
    }

    /// <summary>"9 December", with the year when it is not this one.</summary>
    public string Day(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return local.ToString(Loc.Instance[local.Year == Today.Year ? "FormatDay" : "FormatDayYear"], Loc.Instance.Culture);
    }

    public bool AlwaysImports(IPhone phone) => Settings.Phones.Exists(p => p.Id == phone.Id && p.AutoImport);

    /// <summary>"Always import from this phone".</summary>
    public void SetAlwaysImport(IPhone phone, bool always)
    {
        if (AlwaysImports(phone) != always)
        {
            Remember(phone).AutoImport = always;
            Save();
        }
    }

    /// <summary>Keeps a phone's name, so that Home can show it when the phone is not there. Does not save.</summary>
    public KnownPhone Remember(IPhone phone)
    {
        var known = Settings.Phones.Find(p => p.Id == phone.Id);
        if (known is null)
        {
            Settings.Phones.Add(known = new KnownPhone { Id = phone.Id });
        }

        known.Name = phone.Name;
        return known;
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
