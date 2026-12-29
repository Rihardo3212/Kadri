using System.Globalization;
using Kadri.Core.Dates;
using Kadri.Core.Phones;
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
    /// <summary>
    /// The source name of files that were in the library folder already and not put there by Kadri. They count as
    /// duplicates, but are backed up only when the user asks for that.
    /// </summary>
    public const string FoundInLibrary = "(library)";

    private const int SchemaVersion = 2;
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss";
    private readonly SqliteConnection _connection;
    private SqliteTransaction? _transaction;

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
        return reader.Read() ? ReadFile(reader) : null;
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

    /// <summary>
    /// Adds a file that was just put into the library, or updates its entry when the index knew it from before (it was
    /// lost and is back). Another entry that still claims the same path is out of date and lets go of it.
    /// </summary>
    public void SaveFile(IndexedFile file)
    {
        using (var release = Command(
            "UPDATE files SET library_path = '' WHERE library_path = $path AND fingerprint <> $fp",
            ("$path", file.LibraryPath),
            ("$fp", file.Fingerprint)))
        {
            release.ExecuteNonQuery();
        }

        if (!AddFile(file))
        {
            using var update = Command(
                """
                UPDATE files SET library_path = $path, date_taken = $date, date_source = $dsrc, source_name = $src
                WHERE fingerprint = $fp
                """,
                ("$fp", file.Fingerprint),
                ("$path", file.LibraryPath),
                ("$date", file.DateTaken is { } d ? FormatDate(d) : null),
                ("$dsrc", file.DateSource.ToString()),
                ("$src", file.SourceName));
            update.ExecuteNonQuery();
        }
    }

    /// <summary>The file is now at another place in the library.</summary>
    public void SetLibraryPath(string fingerprint, string libraryPath)
    {
        using var cmd = Command("UPDATE files SET library_path = $path WHERE fingerprint = $fp", ("$path", libraryPath), ("$fp", fingerprint));
        cmd.ExecuteNonQuery();
    }

    /// <summary>A file that was only <see cref="FoundInLibrary"/> is now also imported from a source.</summary>
    public void SetSourceName(string fingerprint, string sourceName)
    {
        using var cmd = Command("UPDATE files SET source_name = $src WHERE fingerprint = $fp", ("$src", sourceName), ("$fp", fingerprint));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<IndexedFile> AllFiles()
    {
        using var cmd = Command("SELECT fingerprint, library_path, size, date_taken, date_source, source_name, added_at FROM files");
        using var reader = cmd.ExecuteReader();
        var files = new List<IndexedFile>();
        while (reader.Read())
        {
            files.Add(ReadFile(reader));
        }

        return files;
    }

    public void SetDateSource(string fingerprint, DateSource source)
    {
        using var cmd = Command("UPDATE files SET date_source = $dsrc WHERE fingerprint = $fp", ("$dsrc", source.ToString()), ("$fp", fingerprint));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Every file that has a place in the library, with where it is backed up.</summary>
    public IReadOnlyList<LibraryPhoto> Photos()
    {
        using var cmd = Command(
            """
            SELECT f.fingerprint, f.library_path, f.size, f.date_taken, f.date_source, f.source_name, f.added_at,
                   p.fingerprint IS NOT NULL, d.fingerprint IS NOT NULL
            FROM files f
            LEFT JOIN uploads p ON p.fingerprint = f.fingerprint AND p.target = $photos
            LEFT JOIN uploads d ON d.fingerprint = f.fingerprint AND d.target = $drive
            WHERE f.library_path <> ''
            """,
            ("$photos", UploadTargets.GooglePhotos),
            ("$drive", UploadTargets.GoogleDrive));
        using var reader = cmd.ExecuteReader();
        var photos = new List<LibraryPhoto>();
        while (reader.Read())
        {
            photos.Add(new LibraryPhoto(ReadFile(reader), reader.GetBoolean(7), reader.GetBoolean(8)));
        }

        return photos;
    }

    /// <summary>When something was last sent to <paramref name="target"/>, in UTC.</summary>
    public DateTime? LastUpload(string target)
    {
        using var cmd = Command("SELECT MAX(uploaded_at) FROM uploads WHERE target = $target", ("$target", target));
        return cmd.ExecuteScalar() is string value ? DateTime.SpecifyKind(ParseDate(value), DateTimeKind.Utc) : null;
    }

    /// <summary>When something was last imported from each phone, in UTC, by phone id.</summary>
    public IReadOnlyDictionary<string, DateTime> LastPhoneImports()
    {
        using var cmd = Command("SELECT device_id, MAX(imported_at) FROM phone_imports GROUP BY device_id");
        using var reader = cmd.ExecuteReader();
        var phones = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        while (reader.Read())
        {
            phones[reader.GetString(0)] = DateTime.SpecifyKind(ParseDate(reader.GetString(1)), DateTimeKind.Utc);
        }

        return phones;
    }

    /// <summary>Makes many changes at once, which is far quicker than one by one.</summary>
    public void InTransaction(Action changes)
    {
        using var transaction = _connection.BeginTransaction();
        _transaction = transaction;
        try
        {
            changes();
            transaction.Commit();
        }
        finally
        {
            _transaction = null;
        }
    }

    public long FileCount()
    {
        using var cmd = Command("SELECT COUNT(*) FROM files");
        return (long)cmd.ExecuteScalar()!;
    }

    /// <summary>The files on this phone that were imported before (PLAN.md 5.2), where they were on the phone at the time.</summary>
    public IReadOnlyList<PhoneFile> ImportedPhoneFiles(string deviceId)
    {
        using var cmd = Command("SELECT object_path, size FROM phone_imports WHERE device_id = $dev", ("$dev", deviceId));
        using var reader = cmd.ExecuteReader();
        var files = new List<PhoneFile>();
        while (reader.Read())
        {
            files.Add(new PhoneFile(reader.GetString(0), reader.GetInt64(1)));
        }

        return files;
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

    /// <summary>Indexed files that were not yet sent to <paramref name="target"/>, oldest date first.</summary>
    /// <param name="includeFound">Also files that are <see cref="FoundInLibrary"/>.</param>
    public IReadOnlyList<IndexedFile> FilesNotUploaded(string target, bool includeFound = false)
    {
        using var cmd = Command(
            """
            SELECT f.fingerprint, f.library_path, f.size, f.date_taken, f.date_source, f.source_name, f.added_at
            FROM files f
            WHERE NOT EXISTS (SELECT 1 FROM uploads u WHERE u.fingerprint = f.fingerprint AND u.target = $target)
              AND ($all OR f.source_name <> $found)
            ORDER BY f.date_taken IS NULL, f.date_taken, f.library_path
            """,
            ("$target", target),
            ("$all", includeFound),
            ("$found", FoundInLibrary));
        using var reader = cmd.ExecuteReader();
        var files = new List<IndexedFile>();
        while (reader.Read())
        {
            files.Add(ReadFile(reader));
        }

        return files;
    }

    public int CountNotUploaded(string target, bool includeFound = false)
    {
        using var cmd = Command(
            """
            SELECT COUNT(*) FROM files f
            WHERE NOT EXISTS (SELECT 1 FROM uploads u WHERE u.fingerprint = f.fingerprint AND u.target = $target)
              AND ($all OR f.source_name <> $found)
            """,
            ("$target", target),
            ("$all", includeFound),
            ("$found", FoundInLibrary));
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Records that a file was sent to <paramref name="target"/> (<see cref="UploadTargets"/>).</summary>
    public void AddUpload(string fingerprint, string target, string? mediaItemId, string? album, DateTime uploadedAtUtc)
    {
        using var cmd = Command(
            """
            INSERT OR REPLACE INTO uploads (fingerprint, target, media_item_id, album, uploaded_at)
            VALUES ($fp, $target, $item, $album, $at)
            """,
            ("$fp", fingerprint),
            ("$target", target),
            ("$item", mediaItemId),
            ("$album", album),
            ("$at", FormatDate(uploadedAtUtc)));
        cmd.ExecuteNonQuery();
    }

    public bool IsUploaded(string fingerprint, string target)
    {
        using var cmd = Command("SELECT 1 FROM uploads WHERE fingerprint = $fp AND target = $target", ("$fp", fingerprint), ("$target", target));
        return cmd.ExecuteScalar() is not null;
    }

    /// <summary>The Google Photos album id Kadri created for this title, if any.</summary>
    public string? FindAlbum(string title)
    {
        using var cmd = Command("SELECT album_id FROM albums WHERE title = $title", ("$title", title));
        return cmd.ExecuteScalar() as string;
    }

    public void AddAlbum(string title, string albumId)
    {
        using var cmd = Command("INSERT OR REPLACE INTO albums (title, album_id) VALUES ($title, $id)", ("$title", title), ("$id", albumId));
        cmd.ExecuteNonQuery();
    }

    private static IndexedFile ReadFile(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetInt64(2),
        reader.IsDBNull(3) ? null : ParseDate(reader.GetString(3)),
        Enum.TryParse<DateSource>(reader.GetString(4), out var source) ? source : DateSource.None,
        reader.GetString(5),
        DateTime.SpecifyKind(ParseDate(reader.GetString(6)), DateTimeKind.Utc));

    /// <summary>Schema steps; step N brings the database from version N-1 to N.</summary>
    private static readonly string[] Migrations =
    [
        """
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
        """,
        """
        CREATE TABLE IF NOT EXISTS albums (
            title    TEXT NOT NULL PRIMARY KEY,
            album_id TEXT NOT NULL
        );
        """,
    ];

    private void Migrate()
    {
        int version;
        using (var check = Command("PRAGMA user_version"))
        {
            version = Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        if (version > SchemaVersion)
        {
            throw new InvalidOperationException($"The library index was made by a newer Kadri (schema {version}). Please update Kadri.");
        }

        for (var step = version; step < SchemaVersion; step++)
        {
            using var tx = _connection.BeginTransaction();
            using (var cmd = _connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Migrations[step] + $"\nPRAGMA user_version = {step + 1};";
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    private SqliteCommand Command(string sql, params (string Name, object? Value)[] parameters)
    {
        var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = _transaction;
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
