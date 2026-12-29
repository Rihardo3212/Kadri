using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Import;
using Kadri.Core.Library;

namespace Kadri.App.ViewModels;

/// <summary>Progress of one source during an import.</summary>
public sealed partial class SourceProgressViewModel(string name, SourceKind kind, int files) : ViewModelBase
{
    private ImportProgress? _last;
    private bool _done;

    public string Name { get; } = name;

    public bool IsPhone => kind == SourceKind.Phone;

    public bool IsDrive => kind == SourceKind.Drive;

    public bool IsFolder => kind == SourceKind.Folder;

    /// <summary>Files to import from here, as far as known.</summary>
    public int Files { get; private set; } = files;

    /// <summary>0 to 1. A phone's files are first copied and then sorted, so each of the two counts for half.</summary>
    public double Fraction { get; private set; }

    public double Percent => 100 * Fraction;

    public string StatusText =>
        _done ? Loc["StageDone"]
        : _last is null || (_last.Stage == ImportStage.CheckingLibrary && Fraction == 0) ? (Files == 0 ? Loc["StageWaiting"] : Loc.Plural("FilesWaiting", Files))
        : _last.Stage == ImportStage.Scanning && Fraction == 0 ? Loc["StageLooking"]
        : Loc.Format("CountOf", ((int)(Fraction * Files)).ToString("N0", Loc.Culture), Files.ToString("N0", Loc.Culture));

    public void Update(ImportProgress progress)
    {
        _last = progress;
        if (progress.Stage is ImportStage.Downloading or ImportStage.Importing && progress.Total > 0)
        {
            Files = progress.Total;
            var part = (double)progress.Done / progress.Total;
            Fraction = !IsPhone ? part : progress.Stage == ImportStage.Downloading ? part / 2 : (1 + part) / 2;
        }

        OnPropertyChanged(string.Empty);
    }

    public void MarkDone()
    {
        _done = true;
        Fraction = 1;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>One bar of the "added by year" chart.</summary>
public sealed record YearBar(string Year, int Count, double Height);

/// <summary>A photo that could not be copied, on the summary.</summary>
public sealed record FailedFile(string Name, string Reason);

/// <summary>
/// The Import screen (PLAN.md section 2): choose what to import, then progress with the photos as they arrive, then a
/// summary.
/// </summary>
public sealed partial class ImportViewModel : ViewModelBase
{
    private const double MaxBarHeight = 120;
    private const int LatestCount = 10;
    private const int FailedShown = 5;
    private readonly AppServices _app;
    private readonly Lock _arrivedLock = new();
    private readonly List<string> _arrived = [];
    private CancellationTokenSource? _cts;
    private ImportSummary? _summary;
    private ImportProgress? _last;
    private string? _messageKey;
    private string? _messageDetail;
    private int _added;
    private int _duplicates;
    private int _addedSoFar;
    private int _duplicatesSoFar;
    private long _neededBytes;

    public ImportViewModel(AppServices app, ConnectViewModel connect)
    {
        _app = app;
        Connect = connect;
    }

    /// <summary>What can be imported from.</summary>
    public ConnectViewModel Connect { get; }

    public ObservableCollection<SourceProgressViewModel> Rows { get; } = [];

    /// <summary>The photos added last, newest first.</summary>
    public ObservableCollection<string> Latest { get; } = [];

    public ObservableCollection<YearBar> YearBars { get; } = [];

    public ObservableCollection<string> Problems { get; } = [];

    /// <summary>The first photos that could not be copied; the log has them all.</summary>
    public ObservableCollection<FailedFile> FailedFiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanImport), nameof(IsChoosing), nameof(Title), nameof(Subtitle))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand), nameof(StopCommand))]
    public partial bool IsRunning { get; private set; }

    public bool CanImport => !IsRunning;

    /// <summary>Nothing is running and there is no result to show.</summary>
    public bool IsChoosing => !IsRunning && !HasSummary;

    public string Title => Loc[IsRunning ? "ImportingTitle" : HasSummary ? "SummaryTitle" : "ImportTitle"];

    public string Subtitle =>
        IsRunning ? Loc[Rows.Any(r => r.IsPhone) ? "ImportingPhoneText" : "ImportingText"]
        : _summary is { } done ? (done is { Added: 0, Failed: 0, Problems.Count: 0 } ? Loc["SummaryNothing"] : Loc.Plural("SummaryText", done.Added))
        : Loc["ImportIntro"];

    // While running

    public double Percent => 100 * DoneFiles / Math.Max(1, TotalFiles);

    public string PercentText => ((int)Percent).ToString(Loc.Culture) + (Loc.IsLatvian ? "\u00A0%" : "%");

    public string CountText => TotalFiles == 0 ? "" : Loc.Format("CountOf", ((int)DoneFiles).ToString("N0", Loc.Culture), TotalFiles.ToString("N0", Loc.Culture));

    /// <summary>What is happening now.</summary>
    public string StageText => _last switch
    {
        null => Loc["StageLooking"],
        { Stage: ImportStage.CheckingLibrary, Total: 0 } => Loc["StageCheckingLibrary"],
        { Stage: ImportStage.CheckingLibrary } p => Loc.Format("StageCheckingLibraryCount", p.Done.ToString("N0", Loc.Culture), p.Total.ToString("N0", Loc.Culture)),
        { Stage: ImportStage.Scanning } p => Loc.Format("StageScanning", p.SourceName),
        { Stage: ImportStage.Downloading } p => Loc.Format("StageDownloading", p.SourceName),
        { Stage: ImportStage.Importing } p => Loc.Format("StageImporting", p.SourceName),
        _ => Loc["StageCleaningUp"],
    };

    public string AddedSoFar => _addedSoFar.ToString("N0", Loc.Culture);

    public string DuplicatesSoFar => _duplicatesSoFar.ToString("N0", Loc.Culture);

    /// <summary>"Needs up to 1.4 GB, 212 GB free": less when some photos are in the library already.</summary>
    public string? SpaceText =>
        _neededBytes <= 0 ? null
        : _app.Photos.FreeBytes is { } free ? Loc.Format("SpaceNeeded", Text.Size(_neededBytes), Text.Size(free))
        : Loc.Format("SpaceNeededOnly", Text.Size(_neededBytes));

    public string? CurrentPath => Latest.FirstOrDefault();

    public bool HasLatest => Latest.Count > 0;

    public string CurrentName => Path.GetFileName(CurrentPath) ?? "";

    /// <summary>"Sorted into 2026, 2026-08".</summary>
    public string CurrentFolder
    {
        get
        {
            if (CurrentPath is not { } path || _app.Library is not { } library)
            {
                return "";
            }

            var folder = Path.GetDirectoryName(library.ToRelative(path)) ?? "";
            return folder == LibraryPaths.NoDateFolderName ? Loc["SortedNoDate"] : Loc.Format("SortedInto", string.Join(", ", folder.Split('\\', '/')));
        }
    }

    // Afterwards

    public bool HasSummary => _summary is not null;

    public bool HasNoDateFiles => _summary?.NoDate > 0;

    public bool HasYearBars => YearBars.Count > 0;

    public bool HasProblems => Problems.Count > 0;

    public bool HasFailedFiles => FailedFiles.Count > 0;

    public string? FailedMore => _summary is { } s && s.Failed > FailedFiles.Count ? Loc.Plural("FailedMore", s.Failed - FailedFiles.Count) : null;

    /// <summary>A phone did not hand over its photos, so say what usually helps.</summary>
    public bool ShowPhoneTips =>
        _summary is { } s
        && (s.Failures.Any(f => f.IsOnPhone)
            || s.Problems.Any(p => p.Kind == ImportProblemKind.PhoneNotResponding)
            || s.Problems.Any(p => p.Kind == ImportProblemKind.SourceUnreadable && Rows.Any(r => r.IsPhone && r.Name == p.SourceName)));

    public string Added => (_summary?.Added ?? 0).ToString("N0", Loc.Culture);

    public string Duplicates => (_summary?.Duplicates ?? 0).ToString("N0", Loc.Culture);

    public string NoDate => (_summary?.NoDate ?? 0).ToString("N0", Loc.Culture);

    public string Failed => (_summary?.Failed ?? 0).ToString("N0", Loc.Culture);

    public string? Message => _messageKey is null ? null : Loc.Format(_messageKey, _messageDetail);

    public bool HasMessage => _messageKey is not null;

    /// <summary>Raised after an import finished or stopped, so other screens can refresh.</summary>
    public event EventHandler? Finished;

    public Action? GoHome { get; set; }

    public Action? GoToDates { get; set; }

    private double DoneFiles => Rows.Sum(r => r.Fraction * r.Files);

    private int TotalFiles => Rows.Sum(r => r.Files);

    [RelayCommand(CanExecute = nameof(CanImport))]
    private Task ImportAsync() => ImportFromAsync(Connect.SelectedCards);

    /// <summary>Imports from these phones, drives and folders. False when it did not get to the end.</summary>
    public async Task<bool> ImportFromAsync(IReadOnlyList<SourceCardViewModel> cards)
    {
        if (IsRunning)
        {
            return false;
        }

        SetMessage(_app.Settings.LibraryPath is null ? "NoLibrary" : cards.Count == 0 ? "NothingSelected" : null);
        if (HasMessage)
        {
            return false;
        }

        Reset();
        var rows = new Dictionary<string, SourceProgressViewModel>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            var row = new SourceProgressViewModel(card.Title, card.Kind, card.State == CountState.Counted ? card.NewCount : 0);
            Rows.Add(row);
            rows[SourceName(card, rows)] = row;
        }

        _neededBytes = cards.Sum(c => c.NewBytes);
        var names = rows.Keys.ToList();
        var folders = cards.Select((c, i) => (Card: c, Name: names[i])).Where(x => x.Card.Kind != SourceKind.Phone).Select(x => new ImportSource(x.Card.Path!, x.Name)).ToList();
        var phones = cards.Where(c => c.Kind == SourceKind.Phone).Select(c => c.Phone!).ToList();
        if (phones.Count > 0)
        {
            phones.ForEach(p => _app.Remember(p));
            _app.Save();
        }

        // Progress arrives very often: pass on at most ~20 updates a second, plus every change of stage.
        var clock = Stopwatch.StartNew();
        var progress = new Progress<ImportProgress>(p =>
        {
            if (!IsRunning || !rows.TryGetValue(p.SourceName, out var row))
            {
                return;
            }

            if (_last is null || _last.Stage != p.Stage || _last.SourceName != p.SourceName || p.Done == p.Total || clock.ElapsedMilliseconds > 50)
            {
                _last = p;
                row.Update(p);
                RefreshProgress();
                clock.Restart();
            }
        });

        var importer = _app.CreateImporter();
        importer.FileImported += OnFileImported;
        // Photos can arrive faster than anybody can look at them.
        var pictures = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        pictures.Tick += (_, _) => ShowArrived();
        pictures.Start();
        _cts = new CancellationTokenSource();
        IsRunning = true;
        OnPropertyChanged(string.Empty);
        try
        {
            var summary = await new ImportJob(importer).RunAsync(folders, phones, progress, _cts.Token);
            foreach (var row in Rows)
            {
                row.MarkDone();
            }

            ShowSummary(summary);
            return true;
        }
        catch (OperationCanceledException)
        {
            SetMessage("ImportStopped");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetMessage("ImportFailed", ex.Message);
        }
        finally
        {
            pictures.Stop();
            importer.FileImported -= OnFileImported;
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
            OnPropertyChanged(string.Empty);
            Finished?.Invoke(this, EventArgs.Empty);
        }

        return false;
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => _cts?.Cancel();

    /// <summary>Back from the summary to the list of phones, drives and folders.</summary>
    [RelayCommand]
    private void ImportMore()
    {
        Reset();
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void ChooseDates() => GoToDates?.Invoke();

    [RelayCommand]
    private void OpenLibrary()
    {
        if (_app.Library is { } library)
        {
            Shell.OpenFolder(library.Root);
        }
    }

    [RelayCommand]
    private void OpenLog()
    {
        if (_summary?.LogPath is { Length: > 0 } log)
        {
            Shell.Open(log);
        }
    }

    [RelayCommand]
    private void Next() => GoHome?.Invoke();

    /// <summary>For screenshots: an import that is under way.</summary>
    internal void ShowDemoProgress(IEnumerable<(SourceProgressViewModel Row, ImportProgress? Progress)> rows, IEnumerable<string> latest, int added, int duplicates, long neededBytes)
    {
        Reset();
        foreach (var (row, progress) in rows)
        {
            if (progress is not null)
            {
                row.Update(progress);
                _last = progress;
            }

            Rows.Add(row);
        }

        foreach (var path in latest)
        {
            Latest.Add(path);
        }

        (_addedSoFar, _duplicatesSoFar, _neededBytes) = (added, duplicates, neededBytes);
        IsRunning = true;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>For screenshots: the end of <see cref="ShowDemoProgress"/>.</summary>
    internal void EndDemoProgress() => IsRunning = false;

    protected override void OnLanguageChanged()
    {
        FillProblems();
        base.OnLanguageChanged();
    }

    private void Reset()
    {
        _summary = null;
        _last = null;
        (_added, _duplicates, _addedSoFar, _duplicatesSoFar) = (0, 0, 0, 0);
        _arrived.Clear();
        Rows.Clear();
        Latest.Clear();
        YearBars.Clear();
        Problems.Clear();
        FailedFiles.Clear();
    }

    /// <summary>Called on the import's own thread.</summary>
    private void OnFileImported(object? sender, FileImportedEventArgs e)
    {
        lock (_arrivedLock)
        {
            if (e.Result == ImportResult.Duplicate)
            {
                _duplicates++;
            }
            else if (e.Result != ImportResult.Failed)
            {
                _added++;
                _arrived.Add(e.LibraryPath!);
                if (_arrived.Count > LatestCount)
                {
                    _arrived.RemoveAt(0);
                }
            }
        }
    }

    private void ShowArrived()
    {
        List<string> arrived;
        lock (_arrivedLock)
        {
            (_addedSoFar, _duplicatesSoFar) = (_added, _duplicates);
            arrived = [.. _arrived];
            _arrived.Clear();
        }

        foreach (var path in arrived)
        {
            Latest.Insert(0, path);
        }

        while (Latest.Count > LatestCount)
        {
            Latest.RemoveAt(Latest.Count - 1);
        }

        foreach (var name in new[] { nameof(AddedSoFar), nameof(DuplicatesSoFar), nameof(HasLatest), nameof(CurrentPath), nameof(CurrentName), nameof(CurrentFolder) })
        {
            OnPropertyChanged(name);
        }
    }

    private void RefreshProgress()
    {
        foreach (var name in new[] { nameof(Percent), nameof(PercentText), nameof(CountText), nameof(StageText) })
        {
            OnPropertyChanged(name);
        }
    }

    private void ShowSummary(ImportSummary summary)
    {
        _summary = summary;
        foreach (var failure in summary.Failures.Take(FailedShown))
        {
            FailedFiles.Add(new FailedFile(failure.FileName, failure.Reason));
        }

        YearBars.Clear();
        var max = Math.Max(1, summary.AddedPerYear.Values.DefaultIfEmpty(0).Max());
        foreach (var (year, count) in summary.AddedPerYear.OrderBy(p => p.Key))
        {
            YearBars.Add(new YearBar(year.ToString(System.Globalization.CultureInfo.InvariantCulture), count, Math.Max(4, MaxBarHeight * count / max)));
        }

        FillProblems();
    }

    private void FillProblems()
    {
        Problems.Clear();
        foreach (var p in _summary?.Problems ?? [])
        {
            Problems.Add(p.Kind switch
            {
                ImportProblemKind.SourceNotFound => Loc.Format("ProblemNotFound", p.SourceName),
                ImportProblemKind.PhoneNotResponding => Loc.Format("ProblemPhone", p.SourceName),
                ImportProblemKind.NotEnoughSpace => Loc.Format("ProblemSpace", p.SourceName, Text.Size(p.NeededBytes), Text.Size(p.FreeBytes)),
                ImportProblemKind.DiskFull => Loc["ProblemDiskFull"],
                _ => Loc.Format("ProblemUnreadable", p.SourceName, p.Detail),
            });
        }
    }

    /// <summary>The name a source has in progress reports, the index and the log; unique within one import.</summary>
    private static string SourceName(SourceCardViewModel card, Dictionary<string, SourceProgressViewModel> taken)
    {
        var name = card.Kind == SourceKind.Phone ? card.Phone!.Name : card.Title;
        return taken.ContainsKey(name) ? card.Path ?? card.Key : name;
    }

    private void SetMessage(string? key, string? detail = null)
    {
        _messageKey = key;
        _messageDetail = detail;
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasMessage));
    }
}
