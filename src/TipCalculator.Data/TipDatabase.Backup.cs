using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TipCalculator.Data;

public sealed partial class TipDatabase
{
    private static readonly string[] RequiredTables = ["Staff", "TipPeriod", "CashCount", "TipEntry", "Payout", "Setting"];

    /// <summary>
    /// Copies all data to <paramref name="destinationPath"/> (e.g. a USB stick). Safe while the app is in use.
    /// Writes to a temporary file first so a failed backup never leaves a half-written file behind.
    /// </summary>
    public void BackupTo(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string fullPath = Path.GetFullPath(destinationPath);
        if (string.Equals(fullPath, DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Please choose a different file from the app's own data file.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporary = fullPath + ".partial";
        if (File.Exists(temporary))
        {
            File.Delete(temporary);
        }

        using (var source = Open())
        using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = temporary,
                   Mode = SqliteOpenMode.ReadWriteCreate,
                   Pooling = false,
               }.ToString()))
        {
            destination.Open();
            source.BackupDatabase(destination);
        }

        File.Move(temporary, fullPath, overwrite: true);
    }

    /// <summary>
    /// Makes one automatic backup per day in <paramref name="folder"/> and keeps the most recent
    /// <paramref name="keep"/>. Returns the new file, or null if today's backup already exists.
    /// </summary>
    public string? AutoBackup(string folder, int keep = 14)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"TipCalculator-auto-{DateTime.Now:yyyy-MM-dd}.db");
        if (File.Exists(path))
        {
            return null;
        }

        BackupTo(path);
        foreach (string old in Directory.GetFiles(folder, "TipCalculator-auto-*.db").OrderDescending().Skip(keep))
        {
            try
            {
                File.Delete(old);
            }
            catch (IOException)
            {
                // An old backup that can't be deleted right now is harmless.
            }
        }

        return path;
    }

    /// <summary>Checks a backup file is a Tip Calculator data file and says what it contains.</summary>
    /// <exception cref="InvalidDataException">The file isn't a Tip Calculator backup.</exception>
    public static BackupInfo InspectBackup(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidDataException("The backup file couldn't be found.");
        }

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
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
            throw new InvalidDataException("This file isn't a Tip Calculator backup, or it is damaged.", ex);
        }
    }

    /// <summary>
    /// Replaces all current data with the contents of a backup. A safety copy of the current data is saved to
    /// <paramref name="safetyCopyPath"/> first, so a restore can always be undone.
    /// </summary>
    public void RestoreFrom(string backupPath, string safetyCopyPath)
    {
        var info = InspectBackup(backupPath);
        if (info.SchemaVersion > SchemaVersion)
        {
            throw new InvalidDataException(
                "This backup was made by a newer version of Tip Calculator. Please install the latest version first.");
        }

        if (string.Equals(Path.GetFullPath(backupPath), DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("That is the app's own data file, not a backup.");
        }

        BackupTo(safetyCopyPath);
        SqliteConnection.ClearAllPools();
        using (var source = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = backupPath,
                   Mode = SqliteOpenMode.ReadOnly,
                   Pooling = false,
               }.ToString()))
        using (var destination = Open())
        {
            source.Open();
            source.BackupDatabase(destination);
        }

        SqliteConnection.ClearAllPools();
        Initialize();
    }
}
