using System.Globalization;
using Kadri.Core.Dates;
using Microsoft.Data.Sqlite;

namespace Kadri.Core.Library;

/// <summary>A file Kadri put into (or found in) the library.</summary>
/// <param name="LibraryPath">Relative to the library root, with '/' separators.</param>
public sealed record IndexedFile(
    string Fingerprint,
    string LibraryPath,
    long Size,
    DateTime? DateTaken,
    DateSource DateSource,
    string SourceName,
    DateTime AddedAtUtc);

/// <summary>
/// The library index in <c>_kadri\index.db</c> (PLAN.md section 4): which files are in the library,
/// which phone files were imported and which files were uploaded.
/// </summary>
public sealed class LibraryIndex : IDisposable
{
    private const int SchemaVersion = 1;
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss";
    private readonly SqliteConnection _connection;

    private LibraryIndex(SqliteConnection connection) => _connection = connection;

    /// <summary>Opens the index, creating the file and tables if needed.</summary>
    public static LibraryIndex Open(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            // No pooling: the file is closed on Dispose, so the library can be moved or deleted.
            Pooling = false,
        };

        var connection = new SqliteConnection(builder.ConnectionString);
        try
        {
            connection.Open();
            var index = new LibraryIndex(connection);
            index.Migrate();
            return index;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public static LibraryIndex Open(LibraryPaths library) => Open(library.IndexFile);

    public void Dispose() => _connection.Dispose();

    public IndexedFile? FindByFingerprint(string fingerprint)
    {
        using var cmd = Command(
            "SELECT fingerprint, library_path, size, date_taken, date_source, source_name, added_at FROM files WHERE fingerprint = $fp",
            ("$fp", fingerprint));
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new IndexedFile(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2),
            reader.IsDBNull(3) ? null : ParseDate(reader.GetString(3)),
            Enum.Parse<DateSource>(reader.GetString(4)),
            reader.GetString(5),
            DateTime.SpecifyKind(ParseDate(reader.GetString(6)), DateTimeKind.Utc));
    }

    /// <summary>Adds a file. Returns false if a file with the same fingerprint is already indexed.</summary>
    public bool AddFile(IndexedFile file)
    {
        using var cmd = Command(
            """
            INSERT OR IGNORE INTO files (fingerprint, library_path, size, date_taken, date_source, source_name, added_at)
            VALUES ($fp, $path, $size, $date, $dsrc, $src, $added)
            """,
            ("$fp", file.Fingerprint),
            ("$path", file.LibraryPath),
            ("$size", file.Size),
            ("$date", file.DateTaken is { } d ? FormatDate(d) : null),
            ("$dsrc", file.DateSource.ToString()),
            ("$src", file.SourceName),
            ("$added", FormatDate(file.AddedAtUtc)));
        return cmd.ExecuteNonQuery() == 1;
    }

    public long FileCount()
    {
        using var cmd = Command("SELECT COUNT(*) FROM files");
        return (long)cmd.ExecuteScalar()!;
    }

    /// <summary>True when this file on this phone was imported before (PLAN.md 5.2).</summary>
    public bool IsPhoneFileImported(string deviceId, string objectPath, long size)
    {
        using var cmd = Command(
            "SELECT 1 FROM phone_imports WHERE device_id = $dev AND object_path = $obj AND size = $size",
            ("$dev", deviceId),
            ("$obj", objectPath),
            ("$size", size));
        return cmd.ExecuteScalar() is not null;
    }

    public void AddPhoneImport(string deviceId, string objectPath, long size, DateTime importedAtUtc)
    {
        using var cmd = Command(
            "INSERT OR IGNORE INTO phone_imports (device_id, object_path, size, imported_at) VALUES ($dev, $obj, $size, $at)",
            ("$dev", deviceId),
            ("$obj", objectPath),
            ("$size", size),
            ("$at", FormatDate(importedAtUtc)));
        cmd.ExecuteNonQuery();
    }

    private void Migrate()
    {
        using (var check = Command("PRAGMA user_version"))
        {
            var version = Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (version >= SchemaVersion)
            {
                return;
            }
        }

        using var tx = _connection.BeginTransaction();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText =
                $"""
                CREATE TABLE IF NOT EXISTS files (
                    fingerprint  TEXT NOT NULL PRIMARY KEY,
                    library_path TEXT NOT NULL,
                    size         INTEGER NOT NULL,
                    date_taken   TEXT NULL,
                    date_source  TEXT NOT NULL,
                    source_name  TEXT NOT NULL,
                    added_at     TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS phone_imports (
                    device_id   TEXT NOT NULL,
                    object_path TEXT NOT NULL,
                    size        INTEGER NOT NULL,
                    imported_at TEXT NOT NULL,
                    PRIMARY KEY (device_id, object_path, size)
                );
                CREATE TABLE IF NOT EXISTS uploads (
                    fingerprint   TEXT NOT NULL,
                    target        TEXT NOT NULL CHECK (target IN ('drive', 'photos')),
                    media_item_id TEXT NULL,
                    album         TEXT NULL,
                    uploaded_at   TEXT NOT NULL,
                    PRIMARY KEY (fingerprint, target)
                );
                PRAGMA user_version = {SchemaVersion};
                """;
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private SqliteCommand Command(string sql, params (string Name, object? Value)[] parameters)
    {
        var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return cmd;
    }

    private static string FormatDate(DateTime value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static DateTime ParseDate(string value) =>
        DateTime.ParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
