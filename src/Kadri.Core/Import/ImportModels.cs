using Kadri.Core.Sorting;

namespace Kadri.Core.Import;

public enum SourceKind
{
    /// <summary>A folder or USB drive. Only read; files are copied.</summary>
    Folder,

    /// <summary>
    /// Kadri's own staging folder for a phone (<c>_kadri\staging\&lt;phone&gt;</c>). Files are moved, and the
    /// folder is emptied afterwards.
    /// </summary>
    Staging,
}

/// <param name="Name">Shown to the user and written to the index and log, for example "Anna's iPhone" or "E:\".</param>
public sealed record ImportSource(string Path, string Name, SourceKind Kind = SourceKind.Folder);

public sealed record ImportOptions
{
    public LayoutOptions Layout { get; init; } = new();

    /// <summary>Use the file's modified date when nothing better is found. Off by default: it is often wrong.</summary>
    public bool UseModifiedDateFallback { get; init; }
}

public enum ImportStage
{
    /// <summary>Copying new files from a phone into staging.</summary>
    Downloading,

    /// <summary>Looking for files that were moved, added or removed in the library since last time.</summary>
    CheckingLibrary,
    Scanning,
    Importing,
    CleaningUp,
}

/// <param name="Done">Files handled so far in this source (while scanning: files found).</param>
/// <param name="Total">Files in this source (0 while scanning).</param>
public sealed record ImportProgress(string SourceName, ImportStage Stage, int Done, int Total, string? CurrentFile);

public enum ImportResult
{
    Copied,
    Moved,
    Duplicate,
    Failed,
}

public sealed class ImportSummary
{
    private readonly Dictionary<int, int> _addedPerYear = [];
    private readonly List<ImportProblem> _problems = [];
    private readonly List<ImportFailure> _failures = [];

    public int Added { get; internal set; }

    public int Duplicates { get; internal set; }

    /// <summary>Added files that went to <c>_No date</c>.</summary>
    public int NoDate { get; internal set; }

    public int Failed => _failures.Count;

    /// <summary>Files that could not be copied, and why.</summary>
    public IReadOnlyList<ImportFailure> Failures => _failures;

    /// <summary>Added files per year, for the bar chart.</summary>
    public IReadOnlyDictionary<int, int> AddedPerYear => _addedPerYear;

    /// <summary>Sources that could not be read at all, with the reason.</summary>
    public IReadOnlyList<ImportProblem> Problems => _problems;

    public string LogPath { get; internal set; } = "";

    internal void CountAdded(DateTime? date)
    {
        Added++;
        if (date is { } d)
        {
            _addedPerYear[d.Year] = _addedPerYear.GetValueOrDefault(d.Year) + 1;
        }
        else
        {
            NoDate++;
        }
    }

    internal void AddFailure(ImportFailure failure) => _failures.Add(failure);

    internal void AddProblem(ImportProblem problem) => _problems.Add(problem);
}

/// <summary>A file that could not be copied.</summary>
/// <param name="Path">The file in the source, or on the phone.</param>
/// <param name="Reason">What Windows or the phone said.</param>
/// <param name="IsOnPhone">The phone did not hand the file over.</param>
public sealed record ImportFailure(string SourceName, string Path, string Reason, bool IsOnPhone = false)
{
    public string FileName => Path[(Path.LastIndexOfAny(['\\', '/']) + 1)..];
}

/// <param name="SourcePath">The file in the source (for a phone: its copy in staging).</param>
/// <param name="LibraryPath">Where it is in the library, or null when it failed.</param>
public sealed record FileImportedEventArgs(ImportSource Source, string SourcePath, ImportResult Result, string? LibraryPath);

public enum ImportProblemKind
{
    /// <summary>The folder or drive is not there (unplugged?).</summary>
    SourceNotFound,

    /// <summary>The source could not be read; see the detail.</summary>
    SourceUnreadable,

    /// <summary>The phone stopped answering while files were copied.</summary>
    PhoneNotResponding,

    /// <summary>The new photos on a phone don't fit on the library's drive, so none were copied.</summary>
    NotEnoughSpace,

    /// <summary>The library's drive became full.</summary>
    DiskFull,
}

/// <summary>A source that could not be imported. The app turns <see cref="Kind"/> into words.</summary>
/// <param name="NeededBytes">For <see cref="ImportProblemKind.NotEnoughSpace"/>, with <paramref name="FreeBytes"/>.</param>
public sealed record ImportProblem(string SourceName, ImportProblemKind Kind, string Detail, long NeededBytes = 0, long FreeBytes = 0);
