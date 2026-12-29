using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Library;

namespace Kadri.App.ViewModels;

/// <summary>One place the photos are in: this PC, Google Photos or Google Drive.</summary>
public sealed record PlaceRow(string Name, string Detail, string Count, double Percent, bool IsPc, bool IsCloud, bool IsFolder, bool HasLine);

/// <summary>A phone that is connected or was imported from before.</summary>
/// <param name="Card">Set while the phone is connected.</param>
public sealed record PhoneRow(string Name, string Detail, bool IsUpToDate, bool HasNew, SourceCardViewModel? Card);

public sealed record MemoryItem(string Path, string Year);

/// <summary>A photo in the strip at the top, or the number that did not fit ("+29").</summary>
public sealed record StripItem(string? Path, string? More = null);

/// <summary>The first screen (PLAN.md section 2): are the photos safe, where are they, and what is new.</summary>
public sealed partial class HomeViewModel : ViewModelBase
{
    private const int StripLength = 8;
    private readonly AppServices _app;
    private int _onlyHere;
    private long _pendingBytes;

    public HomeViewModel(AppServices app, ConnectViewModel connect, UploadViewModel upload)
    {
        _app = app;
        Connect = connect;
        Upload = upload;
        app.Photos.Changed += (_, _) => Update();
        connect.PhonesChanged += (_, _) => UpdatePhones();
        connect.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ConnectViewModel.NeedsLibrary))
            {
                OnPropertyChanged(string.Empty);
            }
        };
        upload.PropertyChanged += (_, e) =>
        {
            // Progress comes many times a second and changes nothing here.
            if (e.PropertyName is null or "" or nameof(UploadViewModel.State) or nameof(UploadViewModel.IsBusy))
            {
                RefreshHero();
            }
        };
    }

    public ConnectViewModel Connect { get; }

    public UploadViewModel Upload { get; }

    /// <summary>Photos that wait for a backup, or the latest ones when none do.</summary>
    public ObservableCollection<StripItem> Strip { get; } = [];

    public ObservableCollection<PlaceRow> Places { get; } = [];

    public ObservableCollection<PhoneRow> Phones { get; } = [];

    public ObservableCollection<MemoryItem> Memories { get; } = [];

    public bool NeedsLibrary => _app.Settings.LibraryPath is null;

    public bool IsReady => !NeedsLibrary && _app.Photos.IsLoaded;

    public bool IsEmpty => IsReady && Library.Photos.Count == 0;

    public bool HasPhotos => IsReady && Library.Photos.Count > 0;

    public bool HasNoPhones => Phones.Count == 0;

    public bool HasMemories => Memories.Count > 0;

    public string MemoriesTitle => Loc.Format("OnThisDay", _app.Today.ToString(Loc["FormatDay"], Loc.Culture));

    public string Title
    {
        get
        {
            if (NeedsLibrary)
            {
                return Loc["HomeWelcome"];
            }

            if (!IsReady)
            {
                return Loc["NavHome"];
            }

            var total = Library.Items.Count();
            return total == 0 ? Loc["HomeEmptyTitle"]
                : Upload.IsBusy ? Loc["HomeBackingUp"]
                : _onlyHere > 0 ? Loc.Plural("HomeOnlyHere", _onlyHere)
                : Loc.Plural("HomeSafe", total);
        }
    }

    public string Subtitle
    {
        get
        {
            if (NeedsLibrary)
            {
                return Loc["AppTagline"];
            }

            if (!IsReady)
            {
                return "";
            }

            var total = Library.Items.Count();
            return total == 0 ? Loc["HomeEmptyText"]
                : Upload.IsBusy ? Loc["HomeBackingUpText"]
                : _onlyHere > 0 ? Loc.Plural("HomeOnlyHereText", _onlyHere, total.ToString("N0", Loc.Culture))
                : Upload.PendingPhotos > 0 ? Loc.Plural("HomeNotInPhotos", Upload.PendingPhotos)
                : Loc["HomeSafeText"];
        }
    }

    /// <summary>"To Google Photos, 214 MB".</summary>
    public string? BackUpDetail =>
        !Upload.CanBackUp ? null
        : Upload.WillUpload ? Loc.Format(Upload.WillCopy ? "BackUpToBoth" : "BackUpToPhotos", Text.Size(_pendingBytes))
        : Loc["BackUpToDrive"];

    public Action? GoToImport { get; set; }

    public Action<SourceCardViewModel>? ImportPhone { get; set; }

    private LibrarySnapshot Library => _app.Photos.Current;

    [RelayCommand]
    private void Import() => GoToImport?.Invoke();

    [RelayCommand]
    private void ImportFromPhone(PhoneRow row)
    {
        if (row.Card is { } card)
        {
            ImportPhone?.Invoke(card);
        }
    }

    [RelayCommand]
    private static void OpenPhoto(string path) => Shell.Open(path);

    public void Update()
    {
        Strip.Clear();
        Memories.Clear();
        // Photos with no second copy anywhere.
        _onlyHere = Library.Items.Count(i => !Library.Whole(i, p => p.InPhotos || (p.InDrive && _app.Settings.DriveMirrorEnabled)));
        _pendingBytes = Library.NotInPhotos.Sum(p => p.File.Size);
        if (_app.Library is { } library)
        {
            var waiting = Library.Items.Where(i => !Library.Whole(i, p => p.InPhotos)).Select(p => p.File.LibraryPath).ToList();
            var shown = waiting.Count > 0 ? waiting : [.. Library.Items.Take(StripLength).Select(p => p.File.LibraryPath)];
            var fits = shown.Count <= StripLength;
            foreach (var path in shown.Take(fits ? StripLength : StripLength - 1))
            {
                Strip.Add(new StripItem(library.ToFull(path)));
            }

            if (!fits)
            {
                Strip.Add(new StripItem(null, "+" + (shown.Count - StripLength + 1).ToString("N0", Loc.Culture)));
            }

            foreach (var photo in Library.OnThisDay(_app.Today, 3))
            {
                Memories.Add(new MemoryItem(library.ToFull(photo.File.LibraryPath), photo.Date!.Value.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        UpdatePlaces();
        UpdatePhones();
        OnPropertyChanged(string.Empty);
    }

    protected override void OnLanguageChanged() => Update();

    private void RefreshHero()
    {
        foreach (var name in new[] { nameof(Title), nameof(Subtitle), nameof(BackUpDetail) })
        {
            OnPropertyChanged(name);
        }

        UpdatePlaces();
    }

    private void UpdatePlaces()
    {
        Places.Clear();
        if (_app.Library is not { } library)
        {
            return;
        }

        var total = Library.Items.Count();
        var drive = _app.Settings.DriveMirrorEnabled;
        var path = AppServices.DisplayPath(library.Root);
        Places.Add(new PlaceRow(
            Loc["ThisPc"],
            _app.Photos.FreeBytes is { } free ? Loc.Format("PlaceFree", path, Text.Size(free)) : path,
            total.ToString("N0", Loc.Culture), total == 0 ? 0 : 100, true, false, false, true));

        var inPhotos = Library.Items.Count(i => Library.Whole(i, p => p.InPhotos));
        var photosDetail = Upload.State switch
        {
            PhotosState.NotSetUp => Loc["PlaceNotSetUp"],
            PhotosState.SignedOut => Loc["PlaceSignedOut"],
            PhotosState.Expired => Loc["PlaceExpired"],
            _ => Library.LastPhotosUploadUtc is { } upload ? Loc.Format("LastUpload", _app.Day(upload)) : Loc["NothingUploaded"],
        };
        Places.Add(new PlaceRow("Google Photos", photosDetail, inPhotos.ToString("N0", Loc.Culture), Share(inPhotos, total), false, true, false, drive));

        if (drive)
        {
            var inDrive = Library.Items.Count(i => Library.Whole(i, p => p.InDrive));
            var driveDetail = !Upload.DriveHasFolder ? Loc["PlaceNoFolder"]
                : Library.LastDriveCopyUtc is { } copy ? Loc.Format("LastCopy", _app.Day(copy)) : Loc["NothingCopied"];
            Places.Add(new PlaceRow("Google Drive", driveDetail, inDrive.ToString("N0", Loc.Culture), Share(inDrive, total), false, false, true, false));
        }
    }

    private static double Share(int part, int total) => total == 0 ? 0 : 100.0 * part / total;

    private void UpdatePhones()
    {
        Phones.Clear();
        var imports = Library.LastPhoneImportsUtc;
        foreach (var card in Connect.Phones)
        {
            var isNew = card.State == CountState.Counted && card.NewCount > 0;
            var detail = card.IsUpToDate && imports.TryGetValue(card.Phone!.Id, out var at) ? LastImport(at) : card.Status;
            Phones.Add(new PhoneRow(card.Title, detail, card.IsUpToDate, isNew, card));
        }

        foreach (var known in _app.Settings.Phones.Where(k => Connect.Phones.All(c => c.Phone!.Id != k.Id)))
        {
            if (imports.TryGetValue(known.Id, out var at))
            {
                Phones.Add(new PhoneRow(known.Name, LastImport(at), false, false, null));
            }
        }

        OnPropertyChanged(nameof(HasNoPhones));
    }

    private string LastImport(DateTime utc)
    {
        var days = (_app.Today - utc.ToLocalTime().Date).Days;
        return days <= 0 ? Loc["ImportedToday"] : Loc.Format("LastImport", _app.Day(utc), Loc.Plural("DaysAgo", days));
    }
}
