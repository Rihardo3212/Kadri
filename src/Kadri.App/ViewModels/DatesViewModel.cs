using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Library;
using Kadri.Core.Logging;

namespace Kadri.App.ViewModels;

public sealed partial class UndatedPhoto(LibraryPhoto photo, string fullPath) : ObservableObject
{
    public LibraryPhoto Photo { get; } = photo;

    public string FullPath { get; } = fullPath;

    public string Name => Path.GetFileName(FullPath);

    /// <summary>Where it was before the import; null until looked up, empty when the log does not know.</summary>
    public string? Origin { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A year or month to choose.</summary>
public sealed partial class DateChoice(int value) : ObservableObject
{
    public int Value { get; } = value;

    [ObservableProperty]
    public partial string Label { get; set; } = "";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>"Needs a date" (PLAN.md 5.3): photos without a date, given a month by somebody who remembers.</summary>
public sealed partial class DatesViewModel : ViewModelBase
{
    private const int YearsShown = 8;
    private const int OldestYear = 1900;
    private readonly AppServices _app;
    private UndatedPhoto? _shown;
    private DateTime? _shownChanged;
    private int? _year;
    private int? _month;
    private int _firstYear;
    private Func<string>? _message;

    public DatesViewModel(AppServices app)
    {
        _app = app;
        _firstYear = LatestFirstYear;
        for (var month = 1; month <= 12; month++)
        {
            Months.Add(new DateChoice(month));
        }

        LabelMonths();
        ShowYears();
        app.Photos.Changed += (_, _) => Update();
    }

    public ObservableCollection<UndatedPhoto> Photos { get; } = [];

    public ObservableCollection<DateChoice> Years { get; } = [];

    public ObservableCollection<DateChoice> Months { get; } = [];

    [ObservableProperty]
    public partial bool IsWorking { get; private set; }

    public bool HasPhotos => Photos.Count > 0;

    public bool IsDone => _app.Photos.IsLoaded && Photos.Count == 0;

    /// <summary>The number beside "Needs a date" in the sidebar.</summary>
    public string? Badge => HasPhotos ? Photos.Count.ToString("N0", Loc.Culture) : null;

    public string Subtitle => HasPhotos ? Loc.Plural("DatesText", Photos.Count) : Loc["DatesDone"];

    public string? PreviewPath => _shown?.FullPath;

    public string PreviewName => _shown?.Name ?? "";

    public string PreviewSource
    {
        get
        {
            if (_shown is null)
            {
                return "";
            }

            var source = _shown.Photo.File.SourceName;
            var folder = Path.GetFileName(Path.GetDirectoryName(_shown.Origin ?? ""));
            return string.IsNullOrEmpty(folder) || folder == source ? source : Loc.Format("SourceAndFolder", source, folder);
        }
    }

    public string PreviewChanged => _shownChanged?.ToString(Loc["FormatDayYear"], Loc.Culture) ?? "";

    /// <summary>"Select 40 more from the same folder".</summary>
    public string? SelectFolderText =>
        SameFolder().Count(p => !p.IsSelected) is > 0 and var count ? Loc.Plural("SelectFolder", count) : null;

    public string MoveText
    {
        get
        {
            var selected = Photos.Count(p => p.IsSelected);
            return selected == 0 ? Loc["SelectPhotoFirst"]
                : _year is not { } year ? Loc["ChooseYear"]
                : _month is not { } month ? Loc["ChooseMonth"]
                : Loc.Plural("MoveTo", selected, FolderMonth(year, month));
        }
    }

    public string? Message => _message?.Invoke();

    private bool CanMove => CanSkip && _year is not null && _month is not null;

    private bool CanSkip => !IsWorking && Photos.Any(p => p.IsSelected);

    private bool CanShowEarlier => _firstYear > OldestYear;

    private bool CanShowLater => _firstYear < LatestFirstYear;

    private int LatestFirstYear => _app.Today.Year - YearsShown + 1;

    [RelayCommand]
    private void Toggle(UndatedPhoto photo)
    {
        photo.IsSelected = !photo.IsSelected;
        _message = null;
        Preview(photo);
    }

    [RelayCommand]
    private void SelectFolder()
    {
        foreach (var photo in SameFolder())
        {
            photo.IsSelected = true;
        }

        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanShowEarlier))]
    private void EarlierYears() => MoveYears(-YearsShown);

    [RelayCommand(CanExecute = nameof(CanShowLater))]
    private void LaterYears() => MoveYears(YearsShown);

    [RelayCommand]
    private void ChooseYear(DateChoice year)
    {
        _year = year.Value;
        Mark(Years, year.Value);
        Refresh();
    }

    [RelayCommand]
    private void ChooseMonth(DateChoice month)
    {
        _month = month.Value;
        Mark(Months, month.Value);
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanMove))]
    private async Task MoveAsync()
    {
        if (_app.Library is not { } library || _year is not { } year || _month is not { } month)
        {
            return;
        }

        await WorkAsync(async files =>
        {
            var layout = _app.Settings.Layout(Loc.Culture);
            var result = await DateAssigner.MoveToMonthAsync(library, files, new DateTime(year, month, 1), layout);
            var left = result.Missing + result.Failed;
            _message = left > 0
                ? () => Loc.Plural("NotMoved", left)
                : () => Loc.Plural("MovedTo", result.Moved, FolderMonth(year, month));
        });
    }

    [RelayCommand(CanExecute = nameof(CanSkip))]
    private async Task SkipAsync()
    {
        if (_app.Library is { } library)
        {
            await WorkAsync(async files =>
            {
                await Task.Run(() => DateAssigner.Skip(library, files));
                _message = () => Loc.Plural("DateSkipped", files.Count);
            });
        }
    }

    protected override void OnLanguageChanged()
    {
        LabelMonths();
        base.OnLanguageChanged();
    }

    private static void Mark(IEnumerable<DateChoice> choices, int? value)
    {
        foreach (var choice in choices)
        {
            choice.IsSelected = choice.Value == value;
        }
    }

    private static string FolderMonth(int year, int month) => new DateTime(year, month, 1).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private async Task WorkAsync(Func<IReadOnlyList<IndexedFile>, Task> work)
    {
        var files = Photos.Where(p => p.IsSelected).Select(p => p.Photo.File).ToList();
        IsWorking = true;
        _message = null;
        Refresh();
        try
        {
            await work(files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            _message = () => Loc.Plural("NotMoved", files.Count);
        }
        finally
        {
            await _app.Photos.RefreshAsync();
            IsWorking = false;
            Refresh();
        }
    }

    private void Update()
    {
        var before = Photos.ToDictionary(p => p.FullPath, StringComparer.OrdinalIgnoreCase);
        var library = _app.Library;
        Photos.Clear();
        if (library is not null)
        {
            foreach (var photo in _app.Photos.Current.NeedsDate)
            {
                var path = library.ToFull(photo.File.LibraryPath);
                var old = before.GetValueOrDefault(path);
                Photos.Add(new UndatedPhoto(photo, path) { IsSelected = old?.IsSelected == true, Origin = old?.Origin });
            }
        }

        var shown = Photos.FirstOrDefault(p => p.FullPath == _shown?.FullPath) ?? Photos.FirstOrDefault();
        if (shown is not null && !Photos.Any(p => p.IsSelected))
        {
            shown.IsSelected = true;
        }

        Preview(shown);
        if (library is not null && Photos.Any(p => p.Origin is null))
        {
            _ = FindOriginsAsync(library);
        }
    }

    private async Task FindOriginsAsync(LibraryPaths library)
    {
        var paths = Photos.Select(p => p.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var origins = await Task.Run(() => ImportLog.FindOrigins(library.LogsFolder, paths));
        foreach (var photo in Photos.Where(p => paths.Contains(p.FullPath)))
        {
            photo.Origin = origins.GetValueOrDefault(photo.FullPath, "");
        }

        Refresh();
    }

    private void Preview(UndatedPhoto? photo)
    {
        if (photo?.FullPath != _shown?.FullPath)
        {
            _shownChanged = photo is not null && File.Exists(photo.FullPath) ? File.GetLastWriteTime(photo.FullPath) : null;
            if (_year is null && _shownChanged is { } changed)
            {
                // Only a hint for which years to show first; the year still has to be chosen.
                _firstYear = Math.Clamp(changed.Year - (YearsShown / 2), OldestYear, LatestFirstYear);
                ShowYears();
            }
        }

        _shown = photo;
        Refresh();
    }

    private IEnumerable<UndatedPhoto> SameFolder() =>
        _shown?.Origin is { Length: > 0 } from
            ? Photos.Where(p => p.Origin is { Length: > 0 } other
                && string.Equals(Path.GetDirectoryName(other), Path.GetDirectoryName(from), StringComparison.OrdinalIgnoreCase))
            : [];

    private void MoveYears(int by)
    {
        _firstYear = Math.Clamp(_firstYear + by, OldestYear, LatestFirstYear);
        ShowYears();
        Refresh();
    }

    private void ShowYears()
    {
        Years.Clear();
        for (var year = _firstYear; year < _firstYear + YearsShown; year++)
        {
            Years.Add(new DateChoice(year) { Label = year.ToString(CultureInfo.InvariantCulture), IsSelected = year == _year });
        }
    }

    private void LabelMonths()
    {
        foreach (var month in Months)
        {
            month.Label = Loc.Culture.DateTimeFormat.GetAbbreviatedMonthName(month.Value).TrimEnd('.');
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        MoveCommand.NotifyCanExecuteChanged();
        SkipCommand.NotifyCanExecuteChanged();
        EarlierYearsCommand.NotifyCanExecuteChanged();
        LaterYearsCommand.NotifyCanExecuteChanged();
    }
}
