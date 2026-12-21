using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core.Import;

namespace Kadri.App.ViewModels;

/// <summary>Progress of one source during an import.</summary>
public sealed partial class SourceProgressViewModel(string name, SourceKind kind) : ViewModelBase
{
    private ImportProgress? _last;
    private bool _done;

    public string Name { get; } = name;

    public bool IsPhone => kind == SourceKind.Phone;

    public bool IsDrive => kind == SourceKind.Drive;

    public bool IsFolder => kind == SourceKind.Folder;

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; private set; }

    public string StatusText => _done ? Loc["StageDone"] : _last switch
    {
        null => Loc["StageWaiting"],
        { Stage: ImportStage.CheckingLibrary, Total: 0 } => Loc["StageCheckingLibrary"],
        { Stage: ImportStage.CheckingLibrary } p => Loc.Format("StageCheckingLibraryCount", p.Done.ToString("N0", Loc.Culture), p.Total.ToString("N0", Loc.Culture)),
        { Stage: ImportStage.Scanning } p => Loc.Format("StageScanning", p.Done.ToString("N0", Loc.Culture)),
        { Stage: ImportStage.Downloading } p => Loc.Format("StageDownloading", (p.Done + 1).ToString("N0", Loc.Culture), p.Total.ToString("N0", Loc.Culture)),
        { Stage: ImportStage.Importing } p => Loc.Format("StageImporting", Math.Min(p.Done + 1, p.Total).ToString("N0", Loc.Culture), p.Total.ToString("N0", Loc.Culture)),
        _ => Loc["StageCleaningUp"],
    };

    public void Update(ImportProgress progress)
    {
        _last = progress;
        IsIndeterminate = progress.Stage is ImportStage.Scanning or ImportStage.CleaningUp || progress.Total == 0;
        Percent = progress.Total == 0 ? 0 : 100.0 * progress.Done / progress.Total;
        OnPropertyChanged(nameof(StatusText));
    }

    public void MarkDone()
    {
        _done = true;
        IsIndeterminate = false;
        Percent = 100;
        OnPropertyChanged(nameof(StatusText));
    }
}

/// <summary>One bar of the "added by year" chart.</summary>
public sealed record YearBar(string Year, int Count, double Height);

/// <summary>Screen 2 (PLAN.md section 2): one Import button, progress per source, then a summary.</summary>
public sealed partial class ImportViewModel : ViewModelBase
{
    private const double MaxBarHeight = 120;
    private readonly AppServices _app;
    private readonly ConnectViewModel _connect;
    private CancellationTokenSource? _cts;
    private ImportSummary? _summary;
    private string? _messageKey;
    private string? _messageDetail;

    public ImportViewModel(AppServices app, ConnectViewModel connect)
    {
        _app = app;
        _connect = connect;
        Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRows));
    }

    public ObservableCollection<SourceProgressViewModel> Rows { get; } = [];

    public ObservableCollection<YearBar> YearBars { get; } = [];

    public ObservableCollection<string> Problems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanImport))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand), nameof(StopCommand))]
    public partial bool IsRunning { get; private set; }

    public bool CanImport => !IsRunning;

    public bool HasSummary => _summary is not null;

    public bool HasNoDateFiles => _summary?.NoDate > 0;

    public bool HasYearBars => YearBars.Count > 0;

    public bool HasProblems => Problems.Count > 0;

    public bool HasRows => Rows.Count > 0;

    public string Added => (_summary?.Added ?? 0).ToString("N0", Loc.Culture);

    public string Duplicates => (_summary?.Duplicates ?? 0).ToString("N0", Loc.Culture);

    public string NoDate => (_summary?.NoDate ?? 0).ToString("N0", Loc.Culture);

    public string Failed => (_summary?.Failed ?? 0).ToString("N0", Loc.Culture);

    public string? Message => _messageKey is null ? null : Loc.Format(_messageKey, _messageDetail);

    public bool HasMessage => _messageKey is not null;

    /// <summary>Raised after an import finished or stopped, so other screens can refresh.</summary>
    public event EventHandler? Finished;

    public Action? GoToUpload { get; set; }

    /// <summary>Shows what will be imported, before pressing the button.</summary>
    public void Refresh()
    {
        if (IsRunning)
        {
            return;
        }

        Rows.Clear();
        foreach (var card in _connect.SelectedCards)
        {
            Rows.Add(new SourceProgressViewModel(card.Title, card.Kind));
        }
    }

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ImportAsync()
    {
        SetMessage(null);
        if (_app.Settings.LibraryPath is null)
        {
            SetMessage("NoLibrary");
            return;
        }

        var cards = _connect.SelectedCards;
        if (cards.Count == 0)
        {
            SetMessage("NothingSelected");
            return;
        }

        _summary = null;
        YearBars.Clear();
        Problems.Clear();
        Rows.Clear();
        var rows = new Dictionary<string, SourceProgressViewModel>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            var row = new SourceProgressViewModel(card.Title, card.Kind);
            Rows.Add(row);
            rows[SourceName(card, rows)] = row;
        }

        RefreshSummary();
        var names = rows.Keys.ToList();
        var folders = cards.Select((c, i) => (Card: c, Name: names[i])).Where(x => x.Card.Kind != SourceKind.Phone).Select(x => new ImportSource(x.Card.Path!, x.Name)).ToList();
        var phones = cards.Where(c => c.Kind == SourceKind.Phone).Select(c => c.Phone!).ToList();

        // Progress arrives very often: pass on at most ~20 updates a second, plus every change of stage.
        var clock = Stopwatch.StartNew();
        ImportProgress? previous = null;
        var progress = new Progress<ImportProgress>(p =>
        {
            if (!rows.TryGetValue(p.SourceName, out var row))
            {
                return;
            }

            if (previous is null || previous.Stage != p.Stage || previous.SourceName != p.SourceName || p.Done == p.Total || clock.ElapsedMilliseconds > 50)
            {
                row.Update(p);
                clock.Restart();
            }

            previous = p;
        });

        _cts = new CancellationTokenSource();
        IsRunning = true;
        try
        {
            var job = new ImportJob(_app.CreateImporter());
            _summary = await job.RunAsync(folders, phones, progress, _cts.Token);
            foreach (var row in Rows)
            {
                row.MarkDone();
            }

            ShowSummary(_summary);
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
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
            Finished?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void OpenNoDate()
    {
        if (_app.Library is { } library)
        {
            Shell.OpenFolder(library.NoDateFolder);
        }
    }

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
    private void Next() => GoToUpload?.Invoke();

    /// <summary>For screenshots: show a finished import.</summary>
    internal void ShowSummary(ImportSummary summary)
    {
        _summary = summary;
        YearBars.Clear();
        var max = Math.Max(1, summary.AddedPerYear.Values.DefaultIfEmpty(0).Max());
        foreach (var (year, count) in summary.AddedPerYear.OrderBy(p => p.Key))
        {
            YearBars.Add(new YearBar(year.ToString(Loc.Culture), count, Math.Max(4, MaxBarHeight * count / max)));
        }

        FillProblems();
        RefreshSummary();
    }

    protected override void OnLanguageChanged()
    {
        FillProblems();
        base.OnLanguageChanged();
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
                ImportProblemKind.NotEnoughSpace => Loc.Format("ProblemSpace", p.SourceName, Gigabytes(p.NeededBytes), Gigabytes(p.FreeBytes)),
                ImportProblemKind.DiskFull => Loc["ProblemDiskFull"],
                _ => Loc.Format("ProblemUnreadable", p.SourceName, p.Detail),
            });
        }
    }

    private static string Gigabytes(long bytes) => (bytes / (1024.0 * 1024 * 1024)).ToString("N1", Loc.Culture);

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

    private void RefreshSummary()
    {
        foreach (var name in new[] { nameof(HasSummary), nameof(HasNoDateFiles), nameof(HasYearBars), nameof(HasProblems), nameof(Added), nameof(Duplicates), nameof(NoDate), nameof(Failed) })
        {
            OnPropertyChanged(name);
        }
    }

}
