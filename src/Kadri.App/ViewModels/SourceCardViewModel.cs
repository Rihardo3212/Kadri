using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.Core.Phones;
using Kadri.Core.Scanning;

namespace Kadri.App.ViewModels;

public enum SourceKind
{
    Phone,
    Drive,
    Folder,
}

public enum CountState
{
    Counting,
    Counted,
    Failed,
    Missing,
}

/// <summary>A phone, USB drive or folder card on the Connect screen.</summary>
public sealed partial class SourceCardViewModel : ViewModelBase, IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<string?> _libraryRoot;
    private readonly Action<SourceCardViewModel>? _remove;
    private readonly string? _label;
    private int _count;
    private int _total;
    private bool _counting;

    private SourceCardViewModel(SourceKind kind, string key, string? path, string? label, IPhone? phone, Func<string?> libraryRoot, Action<SourceCardViewModel>? remove)
    {
        Kind = kind;
        Key = key;
        Path = path;
        _label = label;
        Phone = phone;
        _libraryRoot = libraryRoot;
        _remove = remove;
    }

    public SourceKind Kind { get; }

    /// <summary>Drive root, folder path or Windows device id.</summary>
    public string Key { get; }

    public string? Path { get; }

    public IPhone? Phone { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(IsCounting))]
    public partial CountState State { get; private set; } = CountState.Counting;

    [ObservableProperty]
    public partial bool ShowCloudHint { get; private set; }

    /// <summary>What Windows or the phone said when it could not be read.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>A phone that is connected but shows no photos.</summary>
    public bool NeedsTips => IsPhone && (State == CountState.Failed || (State == CountState.Counted && _total == 0));

    public bool IsPhone => Kind == SourceKind.Phone;

    public bool IsDrive => Kind == SourceKind.Drive;

    public bool IsFolder => Kind == SourceKind.Folder;

    public string Title => Kind switch
    {
        SourceKind.Phone => Phone!.Name,
        SourceKind.Drive => $"{(string.IsNullOrWhiteSpace(_label) ? Loc["UsbDrive"] : _label)} ({Path!.TrimEnd('\\')})",
        _ => System.IO.Path.GetFileName(Path!.TrimEnd('\\')) is { Length: > 0 } name ? name : Path!,
    };

    public string Subtitle => Kind == SourceKind.Phone ? "" : Services.AppServices.DisplayPath(Path!);

    public bool CanRemove => Kind == SourceKind.Folder;

    /// <summary>New files on a phone, or all files in a folder.</summary>
    public int NewCount => _count;

    public long NewBytes { get; private set; }

    /// <summary>For a phone: what the next import would copy.</summary>
    public IReadOnlyList<PhoneFile> NewFiles { get; private set; } = [];

    public bool IsUpToDate => IsPhone && State == CountState.Counted && _total > 0 && _count == 0;

    /// <summary>The phone was there when Kadri started, so nobody just plugged it in.</summary>
    internal bool WasThereAtStart { get; init; }

    /// <summary>Its new photos were announced already.</summary>
    internal bool IsAnnounced { get; set; }

    public bool IsCounting => State == CountState.Counting;

    public string Status => State switch
    {
        CountState.Counting => Loc["Counting"],
        CountState.Failed => Loc["CouldNotRead"],
        CountState.Missing => Loc["FolderMissing"],
        _ when Kind != SourceKind.Phone => Loc.Plural("Photos", _count),
        _ when _total == 0 => Loc["PhoneEmpty"],
        _ when _count == 0 => Loc["NothingNew"],
        _ => Loc.Plural("NewPhotos", _count),
    };

    public static SourceCardViewModel ForPhone(IPhone phone, string deviceId, Func<string?> libraryRoot, bool wasThereAtStart = false) =>
        new(SourceKind.Phone, deviceId, null, null, phone, libraryRoot, null) { WasThereAtStart = wasThereAtStart };

    public static SourceCardViewModel ForDrive(string root, string label, Func<string?> libraryRoot) =>
        new(SourceKind.Drive, root, root, label, null, libraryRoot, null);

    public static SourceCardViewModel ForFolder(string folder, Func<string?> libraryRoot, Action<SourceCardViewModel> remove) =>
        new(SourceKind.Folder, folder, folder, null, null, libraryRoot, remove);

    /// <summary>
    /// True for a phone that showed nothing (locked, or "Trust this computer" not tapped yet) or could not be read:
    /// it is asked again on the next device check, so the card updates once the phone is unlocked.
    /// </summary>
    public bool ShouldRecount => NeedsTips && !_counting;

    /// <summary>Counts photos (or new phone photos) in the background.</summary>
    /// <param name="quiet">Keep showing the last result while counting again.</param>
    public async Task CountAsync(bool quiet = false)
    {
        if (_counting)
        {
            return;
        }

        _counting = true;
        if (!quiet)
        {
            State = CountState.Counting;
        }

        var token = _cts.Token;
        try
        {
            if (Kind == SourceKind.Folder && !Directory.Exists(Path))
            {
                State = CountState.Missing;
                IsSelected = false;
                return;
            }

            var library = _libraryRoot();
            if (Phone is not null)
            {
                var scan = await Task.Run(
                    () =>
                    {
                        if (library is not null)
                        {
                            return new PhoneImporter(new Kadri.Core.Library.LibraryPaths(library)).Scan(Phone, token);
                        }

                        var files = Phone.ListMedia(token);
                        return new PhoneScan(Phone, files, files);
                    },
                    token);
                _total = scan.AllFiles.Count;
                _count = scan.NewFiles.Count;
                NewFiles = scan.NewFiles;
                NewBytes = scan.NewFiles.Sum(f => f.Size);
                // The hint is about iCloud ("Optimise iPhone Storage"), so not for Android phones.
                ShowCloudHint = scan.LooksLikeCloudPreviews && Phone is not Kadri.Devices.WpdPhone { IsApple: false };
            }
            else
            {
                (_count, NewBytes) = await Task.Run(
                    () =>
                    {
                        var files = FolderScanner.Scan(Path!, library is null ? null : [library], null, token);
                        return (files.Count, files.Sum(f => f.Size));
                    },
                    token);
            }

            Problem = null;
            State = CountState.Counted;
            OnPropertyChanged(nameof(Status));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = ex.Message;
            State = CountState.Failed;
        }
        finally
        {
            _counting = false;
        }
    }

    [RelayCommand]
    private void Remove() => _remove?.Invoke(this);

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        StopFollowingLanguage();
        (Phone as IDisposable)?.Dispose();
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Kind} {Key}");
}
