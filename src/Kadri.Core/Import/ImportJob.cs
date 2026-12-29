using Kadri.Core.Phones;

namespace Kadri.Core.Import;

/// <summary>
/// One press of the Import button: copies new files from each phone into staging, then imports the
/// folders, USB drives and staged phone files in one run with one log.
/// </summary>
public sealed class ImportJob
{
    private readonly Importer _importer;
    private readonly PhoneImporter _phones;

    public ImportJob(Importer importer, TimeProvider? clock = null)
        : this(importer, new PhoneImporter(importer.Library, clock))
    {
    }

    internal ImportJob(Importer importer, PhoneImporter phones)
    {
        _importer = importer;
        _phones = phones;
    }

    public Task<ImportSummary> RunAsync(
        IReadOnlyList<ImportSource> folders,
        IReadOnlyList<IPhone> phones,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Run(folders, phones, progress, cancellationToken), cancellationToken);

    public ImportSummary Run(
        IReadOnlyList<ImportSource> folders,
        IReadOnlyList<IPhone> phones,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var staged = new List<StagedPhone>();
        var problems = new List<ImportProblem>();
        foreach (var phone in phones)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                progress?.Report(new ImportProgress(phone.Name, ImportStage.Scanning, 0, 0, null));
                using var open = phone.KeepOpen();
                var scan = _phones.Scan(phone, cancellationToken);
                var download = _phones.Download(scan, progress, cancellationToken);
                staged.Add(download);
                if (download.Problem is { } problem)
                {
                    problems.Add(problem);
                }
            }
            catch (IOException ex)
            {
                problems.Add(new ImportProblem(phone.Name, ImportProblemKind.SourceUnreadable, ex.Message));
            }
        }

        var imported = staged.ToDictionary(s => s.Source.Path, _ => new List<PhoneFile>(), StringComparer.OrdinalIgnoreCase);
        void OnFile(object? sender, FileImportedEventArgs e)
        {
            if (e.Result != ImportResult.Failed
                && e.Source.Kind == SourceKind.Staging
                && staged.FirstOrDefault(s => s.Source == e.Source) is { } phone
                && phone.ByStagingPath.TryGetValue(Path.GetFullPath(e.SourcePath), out var file))
            {
                imported[phone.Source.Path].Add(file);
            }
        }

        var sources = folders.Concat(staged.Where(s => Directory.Exists(s.Source.Path)).Select(s => s.Source)).ToList();
        _importer.FileImported += OnFile;
        try
        {
            return _importer.Import(sources, [.. staged.SelectMany(s => s.Failures)], problems, progress, cancellationToken);
        }
        finally
        {
            _importer.FileImported -= OnFile;
            // Also after Stop: what reached the library is remembered.
            foreach (var phone in staged)
            {
                _phones.RecordImported(phone.Phone, imported[phone.Source.Path]);
            }
        }
    }
}
