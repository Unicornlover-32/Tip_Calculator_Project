using Microsoft.Data.Sqlite;

namespace TipCalculator.Data;

/// <summary>
/// All of the app's data, kept in one SQLite file on this PC (brief section 8).
/// Every change is written straight away, so nothing is lost when the app is closed.
/// </summary>
public sealed partial class TipDatabase
{
    public const int SchemaVersion = 1;

    private readonly string _connectionString;

    public TipDatabase(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        DatabasePath = Path.GetFullPath(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            DefaultTimeout = 10,
        }.ToString();
    }

    public string DatabasePath { get; }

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
        }
    }

    internal SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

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
