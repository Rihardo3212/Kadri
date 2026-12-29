using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Library;
using Kadri.Core.Similar;

namespace Kadri.App.ViewModels;

/// <param name="Detail">Size and date.</param>
public sealed record SimilarPhoto(string FullPath, string Name, string Detail, bool IsLargest);

/// <param name="More">"And 5 more like these", when a group is too big to show whole.</param>
public sealed record SimilarGroup(IReadOnlyList<SimilarPhoto> Photos, string? More);

/// <summary>
/// Photos that look nearly the same (PLAN.md 5.4). Only shows them: Kadri deletes nothing, people do that themselves in the
/// photo's folder.
/// </summary>
public sealed partial class SimilarViewModel(AppServices app) : ViewModelBase, IDisposable
{
    private const int GroupsAtOnce = 20;
    private const int MostPerGroup = 12;
    private const int SaveEvery = 200;
    private IReadOnlyList<IReadOnlyList<LibraryPhoto>> _found = [];
    private LibrarySnapshot? _searched;
    private LibraryPaths? _library;
    private CancellationTokenSource? _cts;
    private (string Key, object?[] Args)? _message;
    private int _unread;
    private int _done;
    private int _total;

    public ObservableCollection<SimilarGroup> Groups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(LookAgainCommand))]
    [NotifyPropertyChangedFor(nameof(CanLookAgain), nameof(ResultText), nameof(HasGroups))]
    public partial bool IsRunning { get; private set; }

    public bool CanLookAgain => !IsRunning;

    public double Percent => _total == 0 ? 0 : 100.0 * _done / _total;

    public string ProgressText =>
        _done < _total ? Loc.Format("SimilarLooking", (_done + 1).ToString("N0", Loc.Culture), _total.ToString("N0", Loc.Culture)) : Loc["SimilarComparing"];

    public string? ResultText =>
        IsRunning ? null
        : _message is { } m ? Loc.Format(m.Key, m.Args)
        : _searched is null ? null
        : _found.Count == 0 ? Loc["SimilarNone"] : Loc.Plural("SimilarFound", _found.Count);

    public string? UnreadText => _unread > 0 ? Loc.Plural("SimilarUnread", _unread) : null;

    public bool HasGroups => !IsRunning && Groups.Count > 0;

    public bool HasMore => Groups.Count < _found.Count;

    public Action? GoToLibrary { get; set; }

    /// <summary>Looks through the library when the page opens, unless nothing changed since the last time.</summary>
    public void Show()
    {
        if (!IsRunning && !ReferenceEquals(_searched, app.Photos.Current))
        {
            _ = LookAsync();
        }
    }

    public void Dispose() => _cts?.Cancel();

    protected override void OnLanguageChanged()
    {
        var shown = Groups.Count;
        Groups.Clear();
        Add(shown);
        base.OnLanguageChanged();
    }

    internal async Task LookAsync()
    {
        if (IsRunning || app.Library is not { } library)
        {
            return;
        }

        var snapshot = app.Photos.Current;
        _library = library;
        _found = [];
        (_message, _unread, _done, _total) = (null, 0, 0, 0);
        Groups.Clear();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        IsRunning = true;
        OnPropertyChanged(string.Empty);
        // Reported many times a second; Progress brings it to the UI thread.
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            (_done, _total) = p;
            OnPropertyChanged(nameof(Percent));
            OnPropertyChanged(nameof(ProgressText));
        });
        try
        {
            (_found, _unread) = await Task.Run(() => FindAsync(library, snapshot, progress, token), token);
            _searched = snapshot;
        }
        catch (OperationCanceledException)
        {
            _message = ("SimilarStopped", []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _message = ("SimilarFailed", [ex.Message]);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            Add(GroupsAtOnce);
            IsRunning = false;
            OnPropertyChanged(string.Empty);
        }
    }

    [RelayCommand(CanExecute = nameof(CanLookAgain))]
    private Task LookAgainAsync() => LookAsync();

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void ShowMore()
    {
        Add(GroupsAtOnce);
        OnPropertyChanged(nameof(HasMore));
    }

    [RelayCommand]
    private void Back() => GoToLibrary?.Invoke();

    [RelayCommand]
    private static void OpenPhoto(SimilarPhoto photo) => Shell.Open(photo.FullPath);

    [RelayCommand]
    private static void ShowInFolder(SimilarPhoto photo) => Shell.ShowInFolder(photo.FullPath);

    private static async Task<(IReadOnlyList<IReadOnlyList<LibraryPhoto>> Groups, int Unread)> FindAsync(
        LibraryPaths library,
        LibrarySnapshot snapshot,
        IProgress<(int Done, int Total)> progress,
        CancellationToken cancellationToken)
    {
        var cache = new LookCache(library);
        var looks = cache.Load();
        var photos = snapshot.Photos.Where(p => !p.IsVideo && File.Exists(library.ToFull(p.File.LibraryPath))).ToList();
        var unseen = photos.Where(p => !looks.ContainsKey(p.File.Fingerprint)).ToList();
        var fresh = new List<KeyValuePair<string, PictureLook>>();
        var done = 0;
        void Save()
        {
            if (fresh.Count > 0)
            {
                cache.Add(fresh);
                fresh.Clear();
            }
        }

        progress.Report((0, unseen.Count));
        try
        {
            await LookReader.ReadAsync([.. unseen.Select(p => library.ToFull(p.File.LibraryPath))], (i, look) =>
            {
                if (look is { } seen)
                {
                    looks[unseen[i].File.Fingerprint] = seen;
                    fresh.Add(new(unseen[i].File.Fingerprint, seen));
                    if (fresh.Count >= SaveEvery)
                    {
                        Save();
                    }
                }

                if (++done % 10 == 0 || done == unseen.Count)
                {
                    progress.Report((done, unseen.Count));
                }
            }, cancellationToken);
        }
        finally
        {
            Save(); // Also after Stop.
        }

        cancellationToken.ThrowIfCancellationRequested();
        var seen = photos.Where(p => looks.ContainsKey(p.File.Fingerprint)).Select(p => (p, looks[p.File.Fingerprint])).ToList();
        return (SimilarPhotos.Group(seen, cancellationToken), photos.Count - seen.Count);
    }

    private void Add(int count)
    {
        if (_library is not { } library)
        {
            return;
        }

        foreach (var group in _found.Skip(Groups.Count).Take(count).ToList())
        {
            var photos = group.Take(MostPerGroup).Select((p, i) =>
            {
                var path = library.ToFull(p.File.LibraryPath);
                var size = Text.Size(p.File.Size);
                return new SimilarPhoto(path, Path.GetFileName(path), p.HasDay ? $"{size}, {p.Date!.Value.ToString(Loc["FormatDayYear"], Loc.Culture)}" : size, i == 0);
            });
            Groups.Add(new SimilarGroup([.. photos], group.Count > MostPerGroup ? Loc.Plural("SimilarMore", group.Count - MostPerGroup) : null));
        }
    }
}
