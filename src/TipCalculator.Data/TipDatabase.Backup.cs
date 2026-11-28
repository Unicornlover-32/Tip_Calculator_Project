using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace TipCalculator.Data;

/// <summary>What kind of file a data file or backup is, judged from its first bytes.</summary>
public enum StoredFileKind
{
    Missing,

    /// <summary>An ordinary, unencrypted SQLite file (data files and backups from before passwords were added).</summary>
    PlainDatabase,

    /// <summary>A backup made by this version: an encrypted data file together with its key (a zip archive).</summary>
    BackupArchive,

    /// <summary>Anything else: an encrypted data file looks like random bytes, as does a damaged file.</summary>
    Other,
}

public sealed partial class TipDatabase
{
    private static readonly string[] RequiredTables = ["Staff", "TipPeriod", "CashCount", "TipEntry", "Payout", "Setting"];

    private static readonly byte[] SqliteHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");

    public static StoredFileKind DetectFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0)
        {
            return StoredFileKind.Missing;
        }

        var header = new byte[16];
        int read;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        }

        if (read == header.Length && header.AsSpan().SequenceEqual(SqliteHeader))
        {
            return StoredFileKind.PlainDatabase;
        }

        return read >= 4 && header[0] == 'P' && header[1] == 'K' && header[2] == 3 && header[3] == 4
            ? StoredFileKind.BackupArchive
            : StoredFileKind.Other;
    }

    /// <summary>
    /// Copies all data to a new data file at <paramref name="destinationPath"/>, locked with the same key as this one.
    /// Safe while the app is in use. Writes to a temporary file first so a failed copy never leaves a half-written file.
    /// </summary>
    public void CopyTo(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string fullPath = Path.GetFullPath(destinationPath);
        if (string.Equals(fullPath, DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Please choose a different file from the app's own data file.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporary = fullPath + ".partial";
        DeleteWithJournal(temporary);
        using (var source = Open())
        using (var destination = new SqliteConnection(ConnectionString(temporary, Password, SqliteOpenMode.ReadWriteCreate, pooling: false)))
        {
            destination.Open();
            source.BackupDatabase(destination);
        }

        File.Move(temporary, fullPath, overwrite: true);
    }

    /// <summary>Checks a data file (opened with <paramref name="password"/>) is a Tip Calculator data file and says what it contains.</summary>
    /// <exception cref="InvalidDataException">The file isn't a Tip Calculator data file, or the password doesn't open it.</exception>
    public static BackupInfo InspectFile(string path, string? password)
    {
        if (!File.Exists(path))
        {
            throw new InvalidDataException("The backup file couldn't be found.");
        }

        try
        {
            using var connection = new SqliteConnection(ConnectionString(path, password, SqliteOpenMode.ReadOnly, pooling: false));
            connection.Open();

            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var command = Sql.Command(connection, "SELECT name FROM sqlite_master WHERE type = 'table';"))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    tables.Add(reader.GetString(0));
                }
            }

            if (!RequiredTables.All(tables.Contains))
            {
                throw new InvalidDataException("This file isn't a Tip Calculator backup.");
            }

            int version = (int)Sql.Scalar(connection, "PRAGMA user_version;");
            int staff = (int)Sql.Scalar(connection, "SELECT COUNT(*) FROM Staff;");
            int sheets = (int)Sql.Scalar(connection, "SELECT COUNT(*) FROM TipPeriod;");
            DateOnly? latest = null;
            using (var command = Sql.Command(connection, "SELECT MAX(EndDate) FROM TipPeriod;"))
            {
                if (command.ExecuteScalar() is string text)
                {
                    latest = DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
            }

            return new BackupInfo(version, staff, sheets, latest);
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException(ex.SqliteErrorCode == 26
                ? "This file is locked with a different key, or it isn't a Tip Calculator backup."
                : "This file isn't a Tip Calculator backup, or it is damaged.", ex);
        }
    }

    /// <summary>
    /// Replaces all data in this file with the data in another Tip Calculator data file, which must be locked the same
    /// way as this one (both with a key, or both without). Older files are brought up to date afterwards.
    /// </summary>
    public void ReplaceWith(string sourcePath, string? sourcePassword)
    {
        var info = InspectFile(sourcePath, sourcePassword);
        if (info.SchemaVersion > SchemaVersion)
        {
            throw new InvalidDataException(
                "This backup was made by a newer version of Tip Calculator. Please install the latest version first.");
        }

        if (string.Equals(Path.GetFullPath(sourcePath), DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("That is the app's own data file, not a backup.");
        }

        SqliteConnection.ClearAllPools();
        using (var source = new SqliteConnection(ConnectionString(sourcePath, sourcePassword, SqliteOpenMode.ReadOnly, pooling: false)))
        using (var destination = Open())
        {
            source.Open();
            source.BackupDatabase(destination);
        }

        SqliteConnection.ClearAllPools();
        Initialize();
    }

    /// <summary>The number of rows in every table, used to check a copy is complete.</summary>
    internal static IReadOnlyDictionary<string, long> CountRows(string path, string? password)
    {
        using var connection = new SqliteConnection(ConnectionString(path, password, SqliteOpenMode.ReadOnly, pooling: false));
        connection.Open();
        var tables = new List<string>();
        using (var command = Sql.Command(connection, "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        return tables.ToDictionary(t => t, t => Sql.Scalar(connection, $"SELECT COUNT(*) FROM \"{t.Replace("\"", "\"\"")}\";"));
    }

    /// <summary>Encrypts an unencrypted data file in place (or changes its key). The file must not be in use.</summary>
    internal static void ChangeKey(string path, string? currentPassword, string newPassword)
    {
        if (!IsSafeKey(newPassword))
        {
            throw new ArgumentException("Data keys are hexadecimal.", nameof(newPassword));
        }

        using var connection = new SqliteConnection(ConnectionString(path, currentPassword, SqliteOpenMode.ReadWrite, pooling: false));
        connection.Open();
        Sql.Execute(connection, $"PRAGMA rekey = '{newPassword}';");
    }

    /// <summary>Checks the file opens with the password and isn't damaged.</summary>
    internal static bool IsIntact(string path, string? password)
    {
        try
        {
            using var connection = new SqliteConnection(ConnectionString(path, password, SqliteOpenMode.ReadOnly, pooling: false));
            connection.Open();
            using var command = Sql.Command(connection, "PRAGMA integrity_check;");
            return command.ExecuteScalar() as string == "ok";
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>
    /// Copies a data file with SQLite itself, keeping its key. For the app's own file (<paramref name="readOnlySource"/>
    /// false) an unfinished change is rolled back first; a backup the user picked is only ever read.
    /// </summary>
    internal static void CopyFile(string sourcePath, string? password, string destinationPath, bool readOnlySource)
    {
        DeleteWithJournal(destinationPath);
        using var source = new SqliteConnection(ConnectionString(
            sourcePath, password, readOnlySource ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite, pooling: false));
        using var destination = new SqliteConnection(ConnectionString(destinationPath, password, SqliteOpenMode.ReadWriteCreate, pooling: false));
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
    }

    internal static void DeleteWithJournal(string path)
    {
        foreach (string file in (string[])[path, path + "-journal", path + "-wal", path + "-shm"])
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    private static bool IsSafeKey(string key) => key.Length > 0 && key.All(Uri.IsHexDigit);
}
