using System.Globalization;
using Microsoft.Data.Sqlite;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;

namespace TipCalculator.Data;

public sealed partial class TipDatabase
{
    /// <summary>All saved tip sheets, newest first (History tab).</summary>
    public IReadOnlyList<TipPeriodSummary> GetPeriods()
    {
        using var connection = Open();
        using var command = Sql.Command(connection,
            """
            SELECT p.Id, p.StartDate, p.EndDate, p.Total, p.LeftOver, p.PayoutMethod, p.SavedAt, p.UpdatedAt,
                   (SELECT COUNT(DISTINCT e.StaffId) FROM TipEntry e WHERE e.PeriodId = p.Id) AS People,
                   (SELECT COUNT(*) FROM Payout o WHERE o.PeriodId = p.Id) AS Envelopes,
                   (SELECT COUNT(*) FROM Payout o WHERE o.PeriodId = p.Id AND o.PaidOut = 1) AS Paid
            FROM TipPeriod p
            ORDER BY p.StartDate DESC, p.Id DESC;
            """);
        using var reader = command.ExecuteReader();
        var periods = new List<TipPeriodSummary>();
        while (reader.Read())
        {
            periods.Add(new TipPeriodSummary(
                reader.Long("Id"),
                reader.Date("StartDate"),
                reader.Date("EndDate"),
                reader.Decimal("Total"),
                reader.Int("People"),
                reader.Int("Envelopes"),
                reader.Int("Paid"),
                reader.Int("LeftOver"),
                (AllocationMethod)reader.Int("PayoutMethod"),
                reader.Time("SavedAt"),
                reader.Time("UpdatedAt")));
        }

        return periods;
    }

    /// <summary>The latest end date of any saved period, used to auto-fill the next start date (brief section 5.2).</summary>
    public DateOnly? GetLatestEndDate(long? excludePeriodId = null)
    {
        using var connection = Open();
        using var command = Sql.Command(connection, "SELECT MAX(EndDate) FROM TipPeriod WHERE ($exclude IS NULL OR Id <> $exclude);")
            .With("$exclude", excludePeriodId);
        return command.ExecuteScalar() is string text
            ? DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>Saved periods that overlap the given dates.</summary>
    public IReadOnlyList<TipPeriodSummary> FindOverlaps(DateOnly start, DateOnly end, long? excludePeriodId = null) =>
        GetPeriods().Where(p => p.Id != excludePeriodId && p.StartDate <= end && p.EndDate >= start).ToList();

    /// <summary>The id of the period that ended most recently, if any.</summary>
    public long? GetLatestPeriodId()
    {
        using var connection = Open();
        long id = Sql.RunScalar(connection, null, "SELECT Id FROM TipPeriod ORDER BY EndDate DESC, Id DESC LIMIT 1;");
        return id == 0 ? null : id;
    }

    /// <summary>Loads a saved tip sheet with its inputs, results and payout breakdown.</summary>
    public TipSheet? GetSheet(long id)
    {
        using var connection = Open();
        PeriodRow period;
        using (var command = Sql.Command(connection, "SELECT * FROM TipPeriod WHERE Id = $id;").With("$id", id))
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read())
            {
                return null;
            }

            period = PeriodRow.Read(reader);
        }

        var cash = new CashCount();
        using (var command = Sql.Command(connection, "SELECT Denomination, Quantity FROM CashCount WHERE PeriodId = $id;").With("$id", id))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                int denomination = reader.Int("Denomination");
                if (Denominations.All.Contains(denomination))
                {
                    cash[denomination] = reader.Int("Quantity");
                }
            }
        }

        var lines = new List<TipLine>();
        using (var command = Sql.Command(connection,
                   """
                   SELECT e.StaffId, s.Name, e.Section, e.IsGM, e.Hours, e.TipAmount, e.Note
                   FROM TipEntry e JOIN Staff s ON s.Id = e.StaffId
                   WHERE e.PeriodId = $id
                   ORDER BY e.SortOrder, e.Id;
                   """).With("$id", id))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                lines.Add(new TipLine(
                    reader.Long("StaffId"),
                    reader.String("Name"),
                    (StaffSection)reader.Int("Section"),
                    reader.Bool("IsGM"),
                    reader.NullableDecimal("Hours"),
                    reader.Decimal("TipAmount"),
                    reader.NullableString("Note")));
            }
        }

        var envelopes = new List<PayoutEnvelope>();
        var partsByStaff = lines
            .GroupBy(l => l.StaffId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PayoutPart>)g.Select(l => new PayoutPart(l.Section, l.IsGeneralManager, l.Amount)).ToList());
        using (var command = Sql.Command(connection,
                   """
                   SELECT o.*, s.Name FROM Payout o JOIN Staff s ON s.Id = o.StaffId
                   WHERE o.PeriodId = $id
                   ORDER BY o.SortOrder;
                   """).With("$id", id))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                long staffId = reader.Long("StaffId");
                envelopes.Add(new PayoutEnvelope
                {
                    StaffId = staffId,
                    Name = reader.String("Name"),
                    Parts = partsByStaff.GetValueOrDefault(staffId) ?? [],
                    ExactAmount = reader.Decimal("ExactAmount"),
                    Payout = reader.Int("RoundedPayout"),
                    Counts = [reader.Int("N50"), reader.Int("N20"), reader.Int("N10"), reader.Int("N5"), reader.Int("N2"), reader.Int("N1")],
                    Shortfall = reader.Int("Shortfall"),
                    IsPaid = reader.Bool("PaidOut"),
                });
            }
        }

        string? gmName = null;
        if (period.GmStaffId is long gmId)
        {
            gmName = lines.FirstOrDefault(l => l.StaffId == gmId)?.Name;
            if (gmName is null)
            {
                using var command = Sql.Command(connection, "SELECT Name FROM Staff WHERE Id = $id;").With("$id", gmId);
                gmName = command.ExecuteScalar() as string;
            }
        }

        var input = new TipSheetInput
        {
            Cash = cash,
            FixedAmounts = lines.Where(l => l.Section == StaffSection.Static)
                .Select(l => new FixedAmountEntry(l.StaffId, l.Name, l.Amount, l.Note)).ToList(),
            FloorStaff = lines.Where(l => l.Section == StaffSection.Floor && !l.IsGeneralManager)
                .Select(l => new HoursEntry(l.StaffId, l.Name, l.Hours ?? 0m)).ToList(),
            Chefs = lines.Where(l => l.Section == StaffSection.Chef)
                .Select(l => new HoursEntry(l.StaffId, l.Name, l.Hours ?? 0m)).ToList(),
            GeneralManager = period.GmStaffId is long gm
                ? new GeneralManagerEntry(gm, gmName ?? "General manager", period.GmMode, period.GmManualAmount)
                : null,
            NoChefsThisPeriod = period.NoChefs,
            Rules = new CalculationRules
            {
                FloorSharePercent = period.FloorSharePercent,
                GmRounding = period.GmRounding,
                GmRoundingStep = period.GmRoundingStep,
            },
            PayoutRounding = period.PayoutRounding,
        };

        var result = new TipCalculationResult
        {
            Total = period.Total,
            StaticTotal = period.StaticTotal,
            Remaining = period.Remaining,
            FloorSharePercent = period.NoChefs ? 100m : period.FloorSharePercent,
            FloorPool = period.FloorPool,
            ChefPool = period.ChefPool,
            TotalChefHours = period.TotalChefHours,
            ChefHourlyRate = period.ChefHourlyRate,
            TopChefAmount = period.TopChefAmount,
            GmMode = period.GmMode,
            GmRounding = period.GmRounding,
            GmAmount = period.GmAmount,
            FloorPoolForStaff = period.FloorPoolForStaff,
            TotalFloorHours = period.TotalFloorHours,
            FloorHourlyRate = period.FloorHourlyRate,
            NoChefs = period.NoChefs,
            Lines = lines,
        };

        var payout = period.PayoutBlocked is { } blocked
            ? PayoutBreakdown.Blocked(blocked, [.. cash.Quantities], period.PayoutRounding)
            : new PayoutBreakdown
            {
                Envelopes = envelopes,
                InPot = [.. cash.Quantities],
                Method = period.PayoutMethod,
                Notes = string.IsNullOrEmpty(period.PayoutNotes) ? [] : period.PayoutNotes.Split('\n'),
                Rounding = period.PayoutRounding,
            };

        return new TipSheet
        {
            Id = id,
            StartDate = period.StartDate,
            EndDate = period.EndDate,
            Input = input,
            Result = result,
            Payout = payout,
            SavedAt = period.SavedAt,
            UpdatedAt = period.UpdatedAt,
            ImportedFrom = period.ImportedFrom,
            ImportedAt = period.ImportedAt,
        };
    }

    /// <summary>Saves a new tip sheet, or replaces a saved one (when <see cref="TipSheet.Id"/> is set). Returns its id.</summary>
    public long SaveSheet(TipSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var now = DateTime.UtcNow;
        var saved = SaveSheetCore(connection, transaction, sheet, staffId => staffId, now);
        transaction.Commit();
        saved.Apply(sheet);
        return sheet.Id;
    }

    /// <summary>
    /// Adds tip sheets imported from Excel, and any new staff they need, in one go: either everything is saved or
    /// nothing is. New staff must have placeholder ids below zero (-1, -2, …), which the sheets use to refer to them;
    /// they are given their real ids once saved.
    /// </summary>
    public void ImportSheets(IReadOnlyList<StaffMember> newStaff, IReadOnlyList<TipSheet> sheets)
    {
        ArgumentNullException.ThrowIfNull(newStaff);
        ArgumentNullException.ThrowIfNull(sheets);
        if (newStaff.Any(s => s.Id >= 0) || newStaff.Select(s => s.Id).Distinct().Count() != newStaff.Count)
        {
            throw new ArgumentException("New staff need different placeholder ids below zero.", nameof(newStaff));
        }

        if (sheets.Any(s => s.Id != 0))
        {
            throw new ArgumentException("Imported tip sheets must be new sheets.", nameof(sheets));
        }

        foreach (var staff in newStaff)
        {
            ValidateStaff(staff);
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var now = DateTime.UtcNow;
        var realIds = new Dictionary<long, long>();
        foreach (var staff in newStaff)
        {
            realIds[staff.Id] = InsertStaff(connection, transaction, staff, now);
        }

        long MapStaff(long id) => id >= 0
            ? id
            : realIds.TryGetValue(id, out long real) ? real : throw new ArgumentException($"Unknown new staff member {id}.", nameof(sheets));

        var saved = sheets.Select(sheet => SaveSheetCore(connection, transaction, sheet, MapStaff, now)).ToList();
        transaction.Commit();

        foreach (var staff in newStaff)
        {
            staff.Name = staff.Name.Trim();
            staff.Id = realIds[staff.Id];
        }

        for (int i = 0; i < sheets.Count; i++)
        {
            saved[i].Apply(sheets[i]);
        }
    }

    /// <summary>What saving changed about a sheet, applied to the object only once the transaction has committed.</summary>
    private sealed record SavedSheet(long Id, DateTime SavedAtUtc, DateTime UpdatedAtUtc, bool IsNew)
    {
        public void Apply(TipSheet sheet)
        {
            sheet.Id = Id;
            if (IsNew)
            {
                sheet.SavedAt = SavedAtUtc.ToLocalTime();
            }

            sheet.UpdatedAt = UpdatedAtUtc.ToLocalTime();
        }
    }

    /// <param name="mapStaff">Turns the staff ids on the sheet into the ids stored (used for new staff on imports).</param>
    private static SavedSheet SaveSheetCore(
        SqliteConnection connection, SqliteTransaction transaction, TipSheet sheet, Func<long, long> mapStaff, DateTime now)
    {
        if (sheet.EndDate < sheet.StartDate)
        {
            throw new ArgumentException("The end date must be on or after the start date.", nameof(sheet));
        }

        var r = sheet.Result;
        var input = sheet.Input;
        var payout = sheet.Payout;

        // An imported sheet keeps the date it was first saved on, as shown in the Excel file.
        bool isNew = sheet.Id == 0;
        DateTime savedAt = isNew && sheet.IsImported && sheet.SavedAt != default ? sheet.SavedAt.ToUniversalTime() : now;
        DateTime updatedAt = isNew && sheet.IsImported ? savedAt : now;
        (string, object?)[] values =
        [
            ("$start", sheet.StartDate), ("$end", sheet.EndDate), ("$total", r.Total), ("$staticTotal", r.StaticTotal),
            ("$remaining", r.Remaining), ("$floorShare", input.Rules.FloorSharePercent), ("$floorPool", r.FloorPool),
            ("$chefPool", r.ChefPool), ("$chefHours", r.TotalChefHours), ("$chefRate", r.ChefHourlyRate),
            ("$topChef", r.TopChefAmount), ("$gmStaff", input.GeneralManager is { } gm ? mapStaff(gm.StaffId) : null),
            ("$gmMode", input.GeneralManager?.Mode ?? GmMode.None), ("$gmManual", input.GeneralManager?.ManualAmount),
            ("$gmRounding", input.Rules.GmRounding), ("$gmStep", input.Rules.GmRoundingStep), ("$gmAmount", r.GmAmount),
            ("$floorForStaff", r.FloorPoolForStaff), ("$floorHours", r.TotalFloorHours), ("$floorRate", r.FloorHourlyRate),
            ("$noChefs", r.NoChefs), ("$payoutRounding", input.PayoutRounding), ("$payoutMethod", payout.Method),
            ("$payoutNotes", payout.Notes.Count == 0 ? null : string.Join("\n", payout.Notes)),
            ("$payoutBlocked", payout.BlockingError), ("$leftOver", payout.IsBlocked ? 0 : payout.LeftOverTotal),
            ("$savedAt", savedAt), ("$now", updatedAt), ("$importedFrom", sheet.ImportedFrom),
            ("$importedAt", sheet.ImportedAt), ("$id", sheet.Id),
        ];

        long id = sheet.Id;
        if (isNew)
        {
            id = Sql.RunScalar(connection, transaction,
                """
                INSERT INTO TipPeriod (StartDate, EndDate, Total, StaticTotal, Remaining, FloorSharePercent, FloorPool, ChefPool,
                    TotalChefHours, ChefHourlyRate, TopChefAmount, GMStaffId, GMMode, GMManualAmount, GMRounding, GMRoundingStep,
                    GMAmount, FloorPoolForStaff, TotalFloorHours, FloorHourlyRate, NoChefs, PayoutRounding, PayoutMethod,
                    PayoutNotes, PayoutBlocked, LeftOver, SavedAt, UpdatedAt, ImportedFrom, ImportedAt)
                VALUES ($start, $end, $total, $staticTotal, $remaining, $floorShare, $floorPool, $chefPool,
                    $chefHours, $chefRate, $topChef, $gmStaff, $gmMode, $gmManual, $gmRounding, $gmStep,
                    $gmAmount, $floorForStaff, $floorHours, $floorRate, $noChefs, $payoutRounding, $payoutMethod,
                    $payoutNotes, $payoutBlocked, $leftOver, $savedAt, $now, $importedFrom, $importedAt);
                SELECT last_insert_rowid();
                """, values);
        }
        else
        {
            int changed = Sql.Run(connection, transaction,
                """
                UPDATE TipPeriod SET StartDate = $start, EndDate = $end, Total = $total, StaticTotal = $staticTotal,
                    Remaining = $remaining, FloorSharePercent = $floorShare, FloorPool = $floorPool, ChefPool = $chefPool,
                    TotalChefHours = $chefHours, ChefHourlyRate = $chefRate, TopChefAmount = $topChef, GMStaffId = $gmStaff,
                    GMMode = $gmMode, GMManualAmount = $gmManual, GMRounding = $gmRounding, GMRoundingStep = $gmStep,
                    GMAmount = $gmAmount, FloorPoolForStaff = $floorForStaff, TotalFloorHours = $floorHours,
                    FloorHourlyRate = $floorRate, NoChefs = $noChefs, PayoutRounding = $payoutRounding,
                    PayoutMethod = $payoutMethod, PayoutNotes = $payoutNotes, PayoutBlocked = $payoutBlocked,
                    LeftOver = $leftOver, UpdatedAt = $now
                WHERE Id = $id;
                """, values);
            if (changed == 0)
            {
                throw new InvalidOperationException("That tip sheet no longer exists.");
            }

            foreach (string table in (string[])["CashCount", "TipEntry", "Payout"])
            {
                Sql.Run(connection, transaction, $"DELETE FROM {table} WHERE PeriodId = $id;", ("$id", id));
            }
        }

        for (int i = 0; i < Denominations.Count; i++)
        {
            Sql.Run(connection, transaction, "INSERT INTO CashCount (PeriodId, Denomination, Quantity) VALUES ($id, $d, $q);",
                ("$id", id), ("$d", Denominations.All[i]), ("$q", input.Cash.Quantities[i]));
        }

        int order = 0;
        foreach (var line in r.Lines)
        {
            Sql.Run(connection, transaction,
                """
                INSERT INTO TipEntry (PeriodId, StaffId, Section, IsGM, Hours, FixedAmount, TipAmount, Note, SortOrder)
                VALUES ($id, $staff, $section, $gm, $hours, $fixed, $tip, $note, $order);
                """,
                ("$id", id), ("$staff", mapStaff(line.StaffId)), ("$section", line.Section), ("$gm", line.IsGeneralManager),
                ("$hours", line.Hours), ("$fixed", line.Section == StaffSection.Static ? (decimal?)line.Amount : null),
                ("$tip", line.Amount), ("$note", line.Note), ("$order", order++));
        }

        order = 0;
        foreach (var envelope in payout.Envelopes)
        {
            Sql.Run(connection, transaction,
                """
                INSERT INTO Payout (PeriodId, StaffId, ExactAmount, RoundedPayout, N50, N20, N10, N5, N2, N1, Shortfall, PaidOut, SortOrder)
                VALUES ($id, $staff, $exact, $payout, $n50, $n20, $n10, $n5, $n2, $n1, $short, $paid, $order);
                """,
                ("$id", id), ("$staff", mapStaff(envelope.StaffId)), ("$exact", envelope.ExactAmount), ("$payout", envelope.Payout),
                ("$n50", envelope.Counts[0]), ("$n20", envelope.Counts[1]), ("$n10", envelope.Counts[2]),
                ("$n5", envelope.Counts[3]), ("$n2", envelope.Counts[4]), ("$n1", envelope.Counts[5]),
                ("$short", envelope.Shortfall), ("$paid", envelope.IsPaid), ("$order", order++));
        }

        return new SavedSheet(id, savedAt, updatedAt, isNew);
    }

    /// <summary>Permanently deletes a saved tip sheet (and its cash count, entries and payouts).</summary>
    public void DeleteSheet(long id)
    {
        using var connection = Open();
        Sql.Run(connection, null, "DELETE FROM TipPeriod WHERE Id = $id;", ("$id", id));
    }

    /// <summary>Records that an envelope has been packed or paid out (the tick box on the payout screen).</summary>
    public void SetPaidOut(long periodId, long staffId, bool paid)
    {
        using var connection = Open();
        Sql.Run(connection, null, "UPDATE Payout SET PaidOut = $paid WHERE PeriodId = $period AND StaffId = $staff;",
            ("$paid", paid), ("$period", periodId), ("$staff", staffId));
    }

    private sealed record PeriodRow(
        DateOnly StartDate,
        DateOnly EndDate,
        decimal Total,
        decimal StaticTotal,
        decimal Remaining,
        decimal FloorSharePercent,
        decimal FloorPool,
        decimal ChefPool,
        decimal TotalChefHours,
        decimal ChefHourlyRate,
        decimal TopChefAmount,
        long? GmStaffId,
        GmMode GmMode,
        decimal? GmManualAmount,
        GmRounding GmRounding,
        decimal GmRoundingStep,
        decimal GmAmount,
        decimal FloorPoolForStaff,
        decimal TotalFloorHours,
        decimal FloorHourlyRate,
        bool NoChefs,
        PayoutRoundingMode PayoutRounding,
        AllocationMethod PayoutMethod,
        string? PayoutNotes,
        string? PayoutBlocked,
        DateTime SavedAt,
        DateTime UpdatedAt,
        string? ImportedFrom,
        DateTime? ImportedAt)
    {
        public static PeriodRow Read(SqliteDataReader r) => new(
            r.Date("StartDate"), r.Date("EndDate"), r.Decimal("Total"), r.Decimal("StaticTotal"), r.Decimal("Remaining"),
            r.Decimal("FloorSharePercent"), r.Decimal("FloorPool"), r.Decimal("ChefPool"), r.Decimal("TotalChefHours"),
            r.Decimal("ChefHourlyRate"), r.Decimal("TopChefAmount"), r.NullableLong("GMStaffId"), (GmMode)r.Int("GMMode"),
            r.NullableDecimal("GMManualAmount"), (GmRounding)r.Int("GMRounding"), r.Decimal("GMRoundingStep"),
            r.Decimal("GMAmount"), r.Decimal("FloorPoolForStaff"), r.Decimal("TotalFloorHours"), r.Decimal("FloorHourlyRate"),
            r.Bool("NoChefs"), (PayoutRoundingMode)r.Int("PayoutRounding"), (AllocationMethod)r.Int("PayoutMethod"),
            r.NullableString("PayoutNotes"), r.NullableString("PayoutBlocked"), r.Time("SavedAt"), r.Time("UpdatedAt"),
            r.NullableString("ImportedFrom"), r.NullableTime("ImportedAt"));
    }
}
