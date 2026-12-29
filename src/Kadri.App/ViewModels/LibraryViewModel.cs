using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Library;

namespace Kadri.App.ViewModels;

public enum LibraryFilter
{
    All,
    Videos,
    NotBackedUp,

    /// <summary>Files that were in the folder already and that Kadri leaves alone.</summary>
    Found,
}

/// <summary>A year beside the photos; the bar shows how many photos it has.</summary>
public sealed partial class YearViewModel(YearMark mark, double width) : ObservableObject
{
    public YearMark Mark { get; } = mark;

    public string Year => Mark.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public double Width { get; } = width;

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}

/// <summary>All photos by month (PLAN.md section 2).</summary>
public sealed partial class LibraryViewModel : ViewModelBase
{
    private const double WidestBar = 36;
    private readonly AppServices _app;
    private bool _stale = true;
    private bool _visible;

    public LibraryViewModel(AppServices app)
    {
        _app = app;
        app.Photos.Changed += (_, _) => Update();
    }

    [ObservableProperty]
    public partial IReadOnlyList<TimelineRow> Rows { get; private set; } = [];

    public ObservableCollection<YearViewModel> Years { get; } = [];

    [ObservableProperty]
    public partial LibraryFilter Filter { get; private set; }

    public bool IsAll => Filter == LibraryFilter.All;

    public bool IsVideos => Filter == LibraryFilter.Videos;

    public bool IsNotBackedUp => Filter == LibraryFilter.NotBackedUp;

    public bool IsFound => Filter == LibraryFilter.Found;

    public bool HasFound => Library.Found.Count > 0;

    public bool IsNothingHere => _app.Photos.IsLoaded && Rows.Count == 0;

    public string NothingText => Filter switch
    {
        LibraryFilter.NotBackedUp when Library.Photos.Count > 0 => Loc["LibraryAllBackedUp"],
        LibraryFilter.Videos when Library.Photos.Count > 0 => Loc["LibraryNoVideos"],
        _ when HasFound => Loc.Plural("LibraryEmptyFound", Library.Found.Count),
        _ => Loc["LibraryEmpty"],
    };

    public string Subtitle
    {
        get
        {
            if (IsFound)
            {
                return Loc.Plural("FoundNotIncluded", Library.Found.Count);
            }

            if (Library.Photos.Count == 0)
            {
                return "";
            }

            var count = Loc.Plural("PhotosAndVideos", Library.Items.Count());
            return Library.Photos.LastOrDefault(p => p.Date is not null)?.Date is { } first
                ? Loc.Format("LibrarySince", count, first.Year.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : count;
        }
    }

    /// <summary>Asks the view to scroll to a row.</summary>
    public event EventHandler<int>? ScrollTo;

    public Action? GoToSimilar { get; set; }

    private LibrarySnapshot Library => _app.Photos.Current;

    /// <summary>Lays the photos out if the library changed since this screen was last shown.</summary>
    public void Show()
    {
        _visible = true;
        if (_stale)
        {
            Rebuild();
        }
    }

    public void Hide() => _visible = false;

    [RelayCommand]
    private void ShowOnly(LibraryFilter filter)
    {
        Filter = filter;
        Rebuild();
        ScrollTo?.Invoke(this, 0);
    }

    [RelayCommand]
    private void FindSimilar() => GoToSimilar?.Invoke();

    [RelayCommand]
    private void GoToYear(YearViewModel year)
    {
        ScrollTo?.Invoke(this, year.Mark.Row);
        MarkYear(year);
    }

    /// <summary>The view tells which row is at the top, to mark its year.</summary>
    public void AtRow(int row) => MarkYear(Years.LastOrDefault(y => y.Mark.Row <= row) ?? Years.FirstOrDefault());

    protected override void OnLanguageChanged() => Update();

    private void MarkYear(YearViewModel? current)
    {
        foreach (var year in Years)
        {
            year.IsCurrent = year == current;
        }
    }

    private void Update()
    {
        _stale = true;
        if (IsFound && !HasFound)
        {
            Filter = LibraryFilter.All;
        }

        if (_visible)
        {
            Rebuild();
        }
    }

    /// <summary>A Live Photo is backed up when both its files are.</summary>
    private bool IsInPhotos(LibraryPhoto photo) => Library.Whole(photo, p => p.InPhotos);

    private void Rebuild()
    {
        _stale = false;
        var photos = Filter switch
        {
            LibraryFilter.Videos => Library.Photos.Where(p => p.IsVideo),
            LibraryFilter.NotBackedUp => Library.Photos.Where(p => !IsInPhotos(p)),
            LibraryFilter.Found => Library.Found,
            _ => Library.Photos,
        };
        var (rows, years) = _app.Library is { } library
            ? Timeline.Build(photos.Where(p => !Library.IsPartOfLivePhoto(p)).Select(p => new PhotoTile(
                p,
                library.ToFull(p.File.LibraryPath),
                !IsFound && !IsInPhotos(p),
                Library.LiveVideoOf(p) is { } video ? library.ToFull(video.File.LibraryPath) : null)))
            : ([], []);
        Rows = rows;

        Years.Clear();
        var most = years.Select(y => y.Count).DefaultIfEmpty(1).Max();
        foreach (var year in years)
        {
            Years.Add(new YearViewModel(year, Math.Max(4, WidestBar * year.Count / most)) { IsCurrent = Years.Count == 0 });
        }

        OnPropertyChanged(string.Empty);
    }
}
