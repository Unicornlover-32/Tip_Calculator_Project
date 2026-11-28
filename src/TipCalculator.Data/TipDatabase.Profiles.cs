using TipCalculator.Core;

namespace TipCalculator.Data;

public sealed partial class TipDatabase
{
    /// <summary>
    /// A staff member's tip history: one row per tip period, newest first (brief section 5.8).
    /// The optional dates select periods that <em>end</em> between them (inclusive), e.g. a tax year.
    /// </summary>
    public StaffProfile? GetStaffProfile(long staffId, DateOnly? from = null, DateOnly? to = null)
    {
        var staff = GetStaffMember(staffId);
        if (staff is null)
        {
            return null;
        }

        using var connection = Open();
        var periods = new List<(long Id, DateOnly Start, DateOnly End)>();
        var sections = new Dictionary<long, List<string>>();
        var hours = new Dictionary<long, decimal>();
        var tips = new Dictionary<long, decimal>();
        using (var command = Sql.Command(connection,
                   """
                   SELECT p.Id, p.StartDate, p.EndDate, e.Section, e.IsGM, e.Hours, e.TipAmount
                   FROM TipEntry e JOIN TipPeriod p ON p.Id = e.PeriodId
                   WHERE e.StaffId = $staff
                     AND ($from IS NULL OR p.EndDate >= $from)
                     AND ($to IS NULL OR p.EndDate <= $to)
                   ORDER BY p.StartDate DESC, p.Id DESC, e.SortOrder;
                   """).With("$staff", staffId).With("$from", from).With("$to", to))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                long id = reader.Long("Id");
                if (!sections.ContainsKey(id))
                {
                    periods.Add((id, reader.Date("StartDate"), reader.Date("EndDate")));
                    sections[id] = [];
                    hours[id] = 0m;
                    tips[id] = 0m;
                }

                string section = Display.SectionName((StaffSection)reader.Int("Section"), reader.Bool("IsGM"));
                if (!sections[id].Contains(section))
                {
                    sections[id].Add(section);
                }

                hours[id] += reader.NullableDecimal("Hours") ?? 0m;
                tips[id] += reader.Decimal("TipAmount");
            }
        }

        var cash = new Dictionary<long, int>();
        using (var command = Sql.Command(connection, "SELECT PeriodId, RoundedPayout, Shortfall FROM Payout WHERE StaffId = $staff;")
                   .With("$staff", staffId))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                cash[reader.Long("PeriodId")] = reader.Int("RoundedPayout") - reader.Int("Shortfall");
            }
        }

        var rows = periods
            .Select(p => new StaffProfileRow(
                p.Id,
                p.Start,
                p.End,
                string.Join(" + ", sections[p.Id]),
                hours[p.Id],
                tips[p.Id],
                cash.TryGetValue(p.Id, out int paid) ? paid : null))
            .ToList();

        return new StaffProfile { Staff = staff, Rows = rows };
    }
}
