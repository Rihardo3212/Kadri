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
    private readonly List<string> _problems = [];

    public int Added { get; internal set; }

    public int Duplicates { get; internal set; }

    /// <summary>Added files that went to <c>_No date</c>.</summary>
    public int NoDate { get; internal set; }

    public int Failed { get; internal set; }

    /// <summary>Added files per year, for the bar chart.</summary>
    public IReadOnlyDictionary<int, int> AddedPerYear => _addedPerYear;

    /// <summary>Sources that could not be read at all, with the reason.</summary>
    public IReadOnlyList<string> Problems => _problems;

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

    internal void AddProblem(string problem) => _problems.Add(problem);
}

/// <param name="SourcePath">The file in the source (for a phone: its copy in staging).</param>
public sealed record FileImportedEventArgs(ImportSource Source, string SourcePath, ImportResult Result);
