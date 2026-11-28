using Microsoft.Data.Sqlite;

namespace TipCalculator.Data;

/// <summary>
/// All of the app's data, kept in one SQLite file on this PC (brief section 8).
/// Every change is written straight away, so nothing is lost when the app is closed.
/// </summary>
/// <remarks>
/// When a <c>password</c> is given the whole file is encrypted (SQLite3 Multiple Ciphers, ChaCha20-Poly1305), so it
/// can't be read without it. The app passes the random data key held by <see cref="Security.DataVault"/>.
/// </remarks>
public sealed partial class TipDatabase
{
    /// <summary>2: imported sheets are marked, and chefs-up / floor-down became the default payout rounding.</summary>
    public const int SchemaVersion = 2;

    private readonly string _connectionString;

    public TipDatabase(string databasePath, string? password = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        DatabasePath = Path.GetFullPath(databasePath);
        Password = string.IsNullOrEmpty(password) ? null : password;
        _connectionString = ConnectionString(DatabasePath, Password, SqliteOpenMode.ReadWriteCreate, pooling: true);
    }

    public string DatabasePath { get; }

    /// <summary>The key the file is encrypted with, or null for an unencrypted file.</summary>
    internal string? Password { get; }

    public bool IsEncrypted => Password is not null;

    /// <summary>Creates the data file and tables if needed, and upgrades older files.</summary>
    public void Initialize()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        using var connection = Open();
        long version = Sql.Scalar(connection, "PRAGMA user_version;");
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException(
                "This data file was made by a newer version of Tip Calculator. Please install the latest version.");
        }

        if (version < 1)
        {
            using var transaction = connection.BeginTransaction();
            Sql.Execute(connection, SchemaV1, transaction);
            Sql.Execute(connection, "PRAGMA user_version = 1;", transaction);
            transaction.Commit();
            version = 1;
        }

        if (version < 2)
        {
            using var transaction = connection.BeginTransaction();
            Sql.Execute(connection, UpgradeToV2, transaction);
            Sql.Execute(connection, "PRAGMA user_version = 2;", transaction);
            transaction.Commit();
        }
    }

    internal SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    internal static string ConnectionString(string path, string? password, SqliteOpenMode mode, bool pooling) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            ForeignKeys = true,
            DefaultTimeout = 10,
            Pooling = pooling,
            Password = password,
        }.ToString();

    /// <summary>
    /// Version 2: tip sheets brought in from an Excel export remember where they came from, and anyone still on the
    /// old default payout rounding (nearest euro) moves to the new default: chefs rounded up, floor rounded down.
    /// </summary>
    private const string UpgradeToV2 = """
        ALTER TABLE TipPeriod ADD COLUMN ImportedFrom TEXT NULL;
        ALTER TABLE TipPeriod ADD COLUMN ImportedAt   TEXT NULL;
        UPDATE Setting SET Value = 'ChefsUpFloorDown' WHERE Key = 'Payout.Rounding' AND Value = 'NearestEuro';
        """;

    private const string SchemaV1 = """
        CREATE TABLE Staff (
            Id          INTEGER PRIMARY KEY AUTOINCREMENT,
            Name        TEXT    NOT NULL,
            Section     INTEGER NOT NULL,            -- 0 Floor, 1 Chef, 2 Static
            IsGM        INTEGER NOT NULL DEFAULT 0,
            IsActive    INTEGER NOT NULL DEFAULT 1,
            CreatedAt   TEXT    NOT NULL,
            UpdatedAt   TEXT    NOT NULL
        );

        CREATE TABLE TipPeriod (
            Id                  INTEGER PRIMARY KEY AUTOINCREMENT,
            StartDate           TEXT    NOT NULL,    -- yyyy-MM-dd
            EndDate             TEXT    NOT NULL,
            Total               TEXT    NOT NULL,    -- money and hours are exact decimal text
            StaticTotal         TEXT    NOT NULL,
            Remaining           TEXT    NOT NULL,
            FloorSharePercent   TEXT    NOT NULL,
            FloorPool           TEXT    NOT NULL,
            ChefPool            TEXT    NOT NULL,
            TotalChefHours      TEXT    NOT NULL,
            ChefHourlyRate      TEXT    NOT NULL,
            TopChefAmount       TEXT    NOT NULL,
            GMStaffId           INTEGER NULL REFERENCES Staff(Id),
            GMMode              INTEGER NOT NULL,
            GMManualAmount      TEXT    NULL,
            GMRounding          INTEGER NOT NULL,
            GMRoundingStep      TEXT    NOT NULL,
            GMAmount            TEXT    NOT NULL,
            FloorPoolForStaff   TEXT    NOT NULL,
            TotalFloorHours     TEXT    NOT NULL,
            FloorHourlyRate     TEXT    NOT NULL,
            NoChefs             INTEGER NOT NULL DEFAULT 0,
            PayoutRounding      INTEGER NOT NULL,
            PayoutMethod        INTEGER NOT NULL,
            PayoutNotes         TEXT    NULL,
            PayoutBlocked       TEXT    NULL,
            LeftOver            INTEGER NOT NULL DEFAULT 0,
            SavedAt             TEXT    NOT NULL,
            UpdatedAt           TEXT    NOT NULL
        );

        CREATE TABLE CashCount (
            PeriodId        INTEGER NOT NULL REFERENCES TipPeriod(Id) ON DELETE CASCADE,
            Denomination    INTEGER NOT NULL,
            Quantity        INTEGER NOT NULL,
            PRIMARY KEY (PeriodId, Denomination)
        );

        CREATE TABLE TipEntry (
            Id          INTEGER PRIMARY KEY AUTOINCREMENT,
            PeriodId    INTEGER NOT NULL REFERENCES TipPeriod(Id) ON DELETE CASCADE,
            StaffId     INTEGER NOT NULL REFERENCES Staff(Id),
            Section     INTEGER NOT NULL,
            IsGM        INTEGER NOT NULL DEFAULT 0,
            Hours       TEXT    NULL,
            FixedAmount TEXT    NULL,
            TipAmount   TEXT    NOT NULL,
            Note        TEXT    NULL,
            SortOrder   INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IX_TipEntry_Period ON TipEntry(PeriodId);
        CREATE INDEX IX_TipEntry_Staff ON TipEntry(StaffId);

        CREATE TABLE Payout (
            PeriodId        INTEGER NOT NULL REFERENCES TipPeriod(Id) ON DELETE CASCADE,
            StaffId         INTEGER NOT NULL REFERENCES Staff(Id),
            ExactAmount     TEXT    NOT NULL,
            RoundedPayout   INTEGER NOT NULL,
            N50             INTEGER NOT NULL DEFAULT 0,
            N20             INTEGER NOT NULL DEFAULT 0,
            N10             INTEGER NOT NULL DEFAULT 0,
            N5              INTEGER NOT NULL DEFAULT 0,
            N2              INTEGER NOT NULL DEFAULT 0,
            N1              INTEGER NOT NULL DEFAULT 0,
            Shortfall       INTEGER NOT NULL DEFAULT 0,
            PaidOut         INTEGER NOT NULL DEFAULT 0,
            SortOrder       INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (PeriodId, StaffId)
        );
        CREATE INDEX IX_Payout_Staff ON Payout(StaffId);

        CREATE TABLE Setting (
            Key     TEXT PRIMARY KEY,
            Value   TEXT NOT NULL
        );
        """;
}
