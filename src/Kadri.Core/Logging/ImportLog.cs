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

    /// <summary>
    /// Where library files came from, by their full path in the library, looked up in all logs. For the few files that
    /// need a hint, not for the whole library.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FindOrigins(
        string logsFolder,
        IReadOnlySet<string> libraryFiles,
        CancellationToken cancellationToken = default)
    {
        var origins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (libraryFiles.Count == 0 || !Directory.Exists(logsFolder))
        {
            return origins;
        }

        foreach (var log in Directory.EnumerateFiles(logsFolder, "import-*.csv").Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                while (ReadRow(reader) is { } row)
                {
                    if (row.Count == Header.Length && row[6] is "Copied" or "Moved" && libraryFiles.Contains(row[3]))
                    {
                        origins[row[3]] = row[2];
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Only a hint: go on with the other logs.
            }
        }

        return origins;
    }

    /// <summary>The next row, whose quoted fields may hold commas, quotes and line breaks; null at the end.</summary>
    internal static List<string>? ReadRow(TextReader reader)
    {
        if (reader.Peek() < 0)
        {
            return null;
        }

        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        int c;
        while ((c = reader.Read()) >= 0)
        {
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append((char)c);
                }
                else if (reader.Peek() == '"')
                {
                    field.Append((char)reader.Read());
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n')
            {
                break;
            }
            else if (c != '\r')
            {
                field.Append((char)c);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }

    private void WriteRow(IEnumerable<string> fields) => _writer.WriteLine(string.Join(',', fields.Select(Escape)));

    internal static string Escape(string field) =>
        field.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : field;
}
