using System.Globalization;
using System.Text;

namespace Kadri.Core.Logging;

/// <summary>One row of the import log.</summary>
public sealed record ImportLogEntry(
    DateTime TimeLocal,
    string Source,
    string From,
    string? To,
    DateTime? Date,
    string DateSource,
    string Result,
    string? Message = null);

/// <summary>
/// One CSV file per import in <c>_kadri\logs</c> (PLAN.md 5.5): from, to, date, where the date came from, result.
/// UTF-8 with a byte order mark so Excel shows Latvian letters correctly. Every row is flushed at once.
/// </summary>
public sealed class ImportLog : IDisposable
{
    private static readonly string[] Header = ["time", "source", "from", "to", "date", "date_source", "result", "message"];
    private readonly StreamWriter _writer;

    private ImportLog(string path, StreamWriter writer)
    {
        Path = path;
        _writer = writer;
    }

    public string Path { get; }

    public static ImportLog Create(string logsFolder, DateTime startedLocal)
    {
        Directory.CreateDirectory(logsFolder);
        var baseName = "import-" + startedLocal.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        for (var n = 0; ; n++)
        {
            var path = System.IO.Path.Combine(logsFolder, n == 0 ? $"{baseName}.csv" : $"{baseName} ({n}).csv");
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            }
            catch (IOException) when (File.Exists(path))
            {
                continue;
            }

            var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)) { AutoFlush = true };
            var log = new ImportLog(path, writer);
            log.WriteRow(Header);
            return log;
        }
    }

    public void Write(ImportLogEntry e) => WriteRow(
    [
        e.TimeLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        e.Source,
        e.From,
        e.To ?? "",
        e.Date?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "",
        e.DateSource,
        e.Result,
        e.Message ?? "",
    ]);

    public void Dispose() => _writer.Dispose();

    private void WriteRow(IEnumerable<string> fields) => _writer.WriteLine(string.Join(',', fields.Select(Escape)));

    internal static string Escape(string field) =>
        field.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : field;
}
