using Microsoft.Data.Sqlite;
using TipCalculator.Core;

namespace TipCalculator.Data;

public sealed partial class TipDatabase
{
    /// <summary>Every staff member, active and inactive, by name.</summary>
    public IReadOnlyList<StaffMember> GetStaff()
    {
        using var connection = Open();
        using var command = Sql.Command(connection,
            "SELECT Id, Name, Section, IsGM, IsActive FROM Staff ORDER BY Name COLLATE NOCASE, Id;");
        using var reader = command.ExecuteReader();
        var staff = new List<StaffMember>();
        while (reader.Read())
        {
            staff.Add(ReadStaff(reader));
        }

        return staff;
    }

    public StaffMember? GetStaffMember(long id)
    {
        using var connection = Open();
        using var command = Sql.Command(connection, "SELECT Id, Name, Section, IsGM, IsActive FROM Staff WHERE Id = $id;")
            .With("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadStaff(reader) : null;
    }

    /// <summary>Adds a staff member and returns their id.</summary>
    public long AddStaff(StaffMember staff)
    {
        ValidateStaff(staff);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        long id = InsertStaff(connection, transaction, staff, DateTime.UtcNow);
        transaction.Commit();
        staff.Name = staff.Name.Trim();
        staff.Id = id;
        return id;
    }

    /// <summary>Inserts a (validated) staff member and returns the new id. Doesn't change the object.</summary>
    private static long InsertStaff(SqliteConnection connection, SqliteTransaction transaction, StaffMember staff, DateTime now)
    {
        long id = Sql.RunScalar(connection, transaction,
            """
            INSERT INTO Staff (Name, Section, IsGM, IsActive, CreatedAt, UpdatedAt)
            VALUES ($name, $section, $gm, $active, $now, $now);
            SELECT last_insert_rowid();
            """,
            ("$name", staff.Name.Trim()), ("$section", staff.Section), ("$gm", staff.IsGeneralManager),
            ("$active", staff.IsActive), ("$now", now));

        if (staff.IsGeneralManager)
        {
            ClearOtherGeneralManagers(connection, transaction, id);
        }

        return id;
    }

    public void UpdateStaff(StaffMember staff)
    {
        ValidateStaff(staff);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        staff.Name = staff.Name.Trim();
        int changed = Sql.Run(connection, transaction,
            """
            UPDATE Staff SET Name = $name, Section = $section, IsGM = $gm, IsActive = $active, UpdatedAt = $now
            WHERE Id = $id;
            """,
            ("$name", staff.Name), ("$section", staff.Section), ("$gm", staff.IsGeneralManager),
            ("$active", staff.IsActive), ("$now", DateTime.UtcNow), ("$id", staff.Id));
        if (changed == 0)
        {
            throw new InvalidOperationException("That staff member no longer exists.");
        }

        if (staff.IsGeneralManager)
        {
            ClearOtherGeneralManagers(connection, transaction, staff.Id);
        }

        transaction.Commit();
    }

    /// <summary>Deactivates or reactivates a staff member. Their past records are always kept.</summary>
    public void SetStaffActive(long id, bool active)
    {
        using var connection = Open();
        Sql.Run(connection, null, "UPDATE Staff SET IsActive = $active, UpdatedAt = $now WHERE Id = $id;",
            ("$active", active), ("$now", DateTime.UtcNow), ("$id", id));
    }

    /// <summary>True if the person appears on any saved tip sheet.</summary>
    public bool StaffHasRecords(long id)
    {
        using var connection = Open();
        return Sql.RunScalar(connection, null,
            """
            SELECT EXISTS (SELECT 1 FROM TipEntry WHERE StaffId = $id)
                OR EXISTS (SELECT 1 FROM Payout WHERE StaffId = $id)
                OR EXISTS (SELECT 1 FROM TipPeriod WHERE GMStaffId = $id);
            """,
            ("$id", id)) != 0;
    }

    /// <summary>Permanently deletes a staff member who has never been on a saved tip sheet.</summary>
    public void DeleteStaff(long id)
    {
        if (StaffHasRecords(id))
        {
            throw new InvalidOperationException(
                "This person is on saved tip sheets, so they can't be deleted. Deactivate them instead.");
        }

        using var connection = Open();
        Sql.Run(connection, null, "DELETE FROM Staff WHERE Id = $id;", ("$id", id));
    }

    private static void ClearOtherGeneralManagers(SqliteConnection connection, SqliteTransaction transaction, long keepId) =>
        Sql.Run(connection, transaction, "UPDATE Staff SET IsGM = 0, UpdatedAt = $now WHERE IsGM = 1 AND Id <> $id;",
            ("$now", DateTime.UtcNow), ("$id", keepId));

    private static void ValidateStaff(StaffMember staff)
    {
        ArgumentNullException.ThrowIfNull(staff);
        if (string.IsNullOrWhiteSpace(staff.Name))
        {
            throw new ArgumentException("Please enter a name.", nameof(staff));
        }

        if (staff.IsGeneralManager && staff.Section != StaffSection.Floor)
        {
            throw new ArgumentException("The general manager must be in the floor staff section.", nameof(staff));
        }
    }

    private static StaffMember ReadStaff(SqliteDataReader reader) => new()
    {
        Id = reader.Long("Id"),
        Name = reader.String("Name"),
        Section = (StaffSection)reader.Int("Section"),
        IsGeneralManager = reader.Bool("IsGM"),
        IsActive = reader.Bool("IsActive"),
    };
}
