using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;

namespace TipCalculator.App.Services;

/// <summary>A problem with a file being imported, written for the user.</summary>
public sealed class ImportException(string message) : Exception(message);

/// <summary>One row of the Tips table in an exported tip sheet.</summary>
public sealed record ExportedLine(int Row, string Name, StaffSection Section, bool IsGeneralManager, decimal? Hours, decimal Amount, string? Note);

/// <summary>The "How the tips were shared" figures.</summary>
public sealed record ExportedSummary(
    decimal Total, decimal StaticTotal, decimal? FloorSharePercent, decimal FloorPool, decimal ChefPool, decimal GmAmount, decimal FloorPoolForStaff);

/// <summary>One row of the Payout table.</summary>
public sealed record ExportedEnvelope(int Row, string Name, bool IsPaid, int Payout, int[] Counts, int Shortfall);

/// <summary>The rules a sheet was worked out with. Exports from version 1.1 on keep these in the file's properties.</summary>
public sealed record ExportedRules(
    decimal FloorSharePercent, bool NoChefs, GmMode GmMode, GmRounding GmRounding, decimal GmRoundingStep, PayoutRoundingMode PayoutRounding);

/// <summary>Everything read from one tip sheet workbook exported by Tip Calculator.</summary>
public sealed class ExportedSheet
{
    public required string FileName { get; init; }

    public required DateOnly StartDate { get; init; }

    public required DateOnly EndDate { get; init; }

    public DateTime? SavedAt { get; init; }

    /// <summary>Quantities in the order of <see cref="Denominations.All"/>.</summary>
    public required int[] Cash { get; init; }

    public required ExportedSummary Summary { get; init; }

    public required IReadOnlyList<ExportedLine> Lines { get; init; }

    /// <summary>Null when the workbook has no Payout page.</summary>
    public IReadOnlyList<ExportedEnvelope>? Envelopes { get; init; }

    public ExportedRules? Rules { get; init; }
}

/// <summary>The hidden properties an export carries so it can be imported exactly (see <see cref="ExportService"/>).</summary>
public static class SheetFileProperties
{
    public const string Format = "TipCalculatorFormat";
    public const string StartDate = "TipCalculatorStartDate";
    public const string EndDate = "TipCalculatorEndDate";
    public const string Saved = "TipCalculatorSaved";
    public const string FloorShare = "TipCalculatorFloorSharePercent";
    public const string NoChefs = "TipCalculatorNoChefs";
    public const string GmMode = "TipCalculatorGmMode";
    public const string GmRounding = "TipCalculatorGmRounding";
    public const string GmStep = "TipCalculatorGmRoundingStep";
    public const string PayoutRounding = "TipCalculatorPayoutRounding";
    public const string CurrentFormat = "2";

    public static void Write(XLWorkbook workbook, TipSheet sheet)
    {
        var properties = workbook.CustomProperties;
        var input = sheet.Input;
        var invariant = CultureInfo.InvariantCulture;
        properties.Add(Format, CurrentFormat);
        properties.Add(StartDate, sheet.StartDate.ToString("yyyy-MM-dd", invariant));
        properties.Add(EndDate, sheet.EndDate.ToString("yyyy-MM-dd", invariant));
        properties.Add(Saved, sheet.SavedAt.ToString("yyyy-MM-ddTHH:mm:ss", invariant));
        properties.Add(FloorShare, input.Rules.FloorSharePercent.ToString(invariant));
        properties.Add(NoChefs, input.NoChefsThisPeriod ? "true" : "false");
        properties.Add(GmMode, (input.GeneralManager?.Mode ?? Core.GmMode.None).ToString());
        properties.Add(GmRounding, input.Rules.GmRounding.ToString());
        properties.Add(GmStep, input.Rules.GmRoundingStep.ToString(invariant));
        properties.Add(PayoutRounding, input.PayoutRounding.ToString());
    }
}

/// <summary>Reads tip sheets that Tip Calculator exported to Excel (History → Export to Excel), from any version.</summary>
public static partial class ExcelSheetReader
{
    private const string TipsPage = "Tip sheet";
    private const string PayoutPage = "Payout";

    /// <exception cref="ImportException">The file can't be read as an exported tip sheet.</exception>
    public static ExportedSheet Read(string path)
    {
        using var memory = new MemoryStream();
        try
        {
            // Read a copy, so a file that's open in Excel can still be imported.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.CopyTo(memory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImportException("The file couldn't be opened. If it's open in another program, close it and try again.");
        }

        memory.Position = 0;
        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(memory);
        }
        catch (Exception)
        {
            throw new ImportException("This isn't an Excel workbook (.xlsx) that Tip Calculator can read.");
        }

        using (workbook)
        {
            return Read(workbook, Path.GetFileName(path));
        }
    }

    public static ExportedSheet Read(XLWorkbook workbook, string fileName)
    {
        var ws = workbook.Worksheets.FirstOrDefault(w => w.Name.Equals(TipsPage, StringComparison.OrdinalIgnoreCase));
        if (ws is null || !Text(ws.Cell(1, 1)).Equals(TipsPage, StringComparison.OrdinalIgnoreCase))
        {
            throw new ImportException("This workbook isn't a tip sheet exported by Tip Calculator (it has no “Tip sheet” page). " +
                                      "Export tip sheets from the History tab, then import those files.");
        }

        var properties = ReadProperties(workbook);
        int last = ws.LastRowUsed()?.RowNumber() ?? 0;
        int cashTitle = FindRow(ws, 2, last, "Cash count");
        int sharedTitle = FindRow(ws, cashTitle + 1, last, "How the tips were shared");
        int tipsTitle = FindRow(ws, sharedTitle + 1, last, "Tips");
        if (cashTitle == 0 || sharedTitle == 0 || tipsTitle == 0)
        {
            throw new ImportException("Part of the tip sheet is missing (the cash count, the summary or the tips), so it can't be imported.");
        }

        var (start, end) = ReadPeriod(ws, cashTitle, properties);
        DateTime? saved = properties.TryGetValue(SheetFileProperties.Saved, out string? savedText) &&
                          DateTime.TryParseExact(savedText, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact)
            ? exact
            : LabelRow(ws, 2, cashTitle - 1, "Saved") is int savedRow ? ParseSaved(Text(ws.Cell(savedRow, 2))) : null;

        return new ExportedSheet
        {
            FileName = fileName,
            StartDate = start,
            EndDate = end,
            SavedAt = saved,
            Cash = ReadCash(ws, cashTitle + 1, sharedTitle - 1),
            Summary = ReadSummary(ws, sharedTitle + 1, tipsTitle - 1),
            Lines = ReadLines(ws, tipsTitle + 1, last),
            Envelopes = workbook.Worksheets.FirstOrDefault(w => w.Name.Equals(PayoutPage, StringComparison.OrdinalIgnoreCase)) is { } payout
                ? ReadEnvelopes(payout)
                : null,
            Rules = ReadRules(properties),
        };
    }

    // ===== Parts of the Tip sheet page =====

    private static (DateOnly Start, DateOnly End) ReadPeriod(IXLWorksheet ws, int before, IReadOnlyDictionary<string, string> properties)
    {
        if (properties.TryGetValue(SheetFileProperties.StartDate, out string? s) && properties.TryGetValue(SheetFileProperties.EndDate, out string? e) &&
            DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
            DateOnly.TryParseExact(e, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            return Checked(start, end);
        }

        if (LabelRow(ws, 2, before - 1, "Tip period") is int row && TryParsePeriod(Text(ws.Cell(row, 2)), out start, out end))
        {
            return Checked(start, end);
        }

        throw new ImportException("The tip period (its start and end dates) couldn't be read from the sheet.");

        static (DateOnly, DateOnly) Checked(DateOnly start, DateOnly end) => end >= start
            ? (start, end)
            : throw new ImportException("The tip period ends before it starts.");
    }

    private static int[] ReadCash(IXLWorksheet ws, int first, int last)
    {
        var cash = new int[Denominations.Count];
        var seen = new bool[Denominations.Count];
        for (int row = first; row <= last; row++)
        {
            var match = CashLabel().Match(Text(ws.Cell(row, 1)));
            if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int denomination) ||
                !Denominations.All.Contains(denomination))
            {
                continue;
            }

            int index = Denominations.IndexOf(denomination);
            cash[index] = WholeNumber(ws.Cell(row, 2), row, $"the number of {Denominations.Label(denomination)} {Denominations.KindLabel(denomination)}s");
            seen[index] = true;
        }

        if (seen.Any(s => !s))
        {
            throw new ImportException("The cash count on the sheet is incomplete: every note and coin from €50 to €1 should be listed.");
        }

        return cash;
    }

    private static ExportedSummary ReadSummary(IXLWorksheet ws, int first, int last)
    {
        decimal Value(string label)
        {
            int row = LabelRow(ws, first, last, label) ?? throw new ImportException($"The summary on the sheet has no “{label}” line.");
            return Money.RoundCents(Number(ws.Cell(row, 2), row, label) ?? 0m);
        }

        (decimal? Percent, decimal Amount) Pool(string name)
        {
            for (int row = first; row <= last; row++)
            {
                var match = PoolLabel().Match(Text(ws.Cell(row, 1)));
                if (match.Success && match.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    decimal? percent = decimal.TryParse(match.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal p) ? p : null;
                    return (percent, Money.RoundCents(Number(ws.Cell(row, 2), row, $"the {name.ToLowerInvariant()} pool") ?? 0m));
                }
            }

            throw new ImportException($"The summary on the sheet has no {name.ToLowerInvariant()} pool line.");
        }

        var floor = Pool("Floor");
        var chef = Pool("Chef");
        return new ExportedSummary(
            Value("Total tips (cash count)"), Value("Static amounts"), floor.Percent, floor.Amount, chef.Amount,
            Value("General manager"), Value("Floor pool for staff"));
    }

    private static List<ExportedLine> ReadLines(IXLWorksheet ws, int first, int last)
    {
        int header = 0;
        for (int row = first; row <= last && header == 0; row++)
        {
            if (Text(ws.Cell(row, 1)).Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                Text(ws.Cell(row, 2)).Equals("Section", StringComparison.OrdinalIgnoreCase))
            {
                header = row;
            }
        }

        if (header == 0)
        {
            throw new ImportException("The table of tips couldn't be found on the sheet.");
        }

        var lines = new List<ExportedLine>();
        for (int row = header + 1; row <= last; row++)
        {
            string name = Text(ws.Cell(row, 1));
            string section = Text(ws.Cell(row, 2));
            if (name.Length == 0 && section.Length == 0)
            {
                break;
            }

            if (section.Length == 0 && name.Equals("Total", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (name.Length == 0)
            {
                throw new ImportException($"Row {row} of the tips table has no name.");
            }

            var (staffSection, isGm) = section.ToUpperInvariant() switch
            {
                "FLOOR (GM)" => (StaffSection.Floor, true),
                "FLOOR" => (StaffSection.Floor, false),
                "CHEF" => (StaffSection.Chef, false),
                "STATIC" => (StaffSection.Static, false),
                _ => throw new ImportException($"Row {row} of the tips table ({name}) has a section Tip Calculator doesn't know: “{section}”."),
            };

            decimal? hours = Number(ws.Cell(row, 3), row, $"{name}'s hours") is { } h ? Money.RoundHours(h) : null;
            decimal amount = Money.RoundCents(Number(ws.Cell(row, 4), row, $"{name}'s tip") ??
                                              throw new ImportException($"Row {row} of the tips table ({name}) has no tip amount."));
            if (amount < 0 || hours < 0)
            {
                throw new ImportException($"Row {row} of the tips table ({name}) has a negative number.");
            }

            string note = Text(ws.Cell(row, 5));
            lines.Add(new ExportedLine(row, name, staffSection, isGm, hours, amount, note.Length == 0 ? null : note));
        }

        return lines;
    }

    // ===== The Payout page =====

    private static List<ExportedEnvelope> ReadEnvelopes(IXLWorksheet ws)
    {
        int last = ws.LastRowUsed()?.RowNumber() ?? 0;
        int header = 0;
        for (int row = 1; row <= last && header == 0; row++)
        {
            if (Text(ws.Cell(row, 2)).Equals("Person", StringComparison.OrdinalIgnoreCase) &&
                Text(ws.Cell(row, 4)).Equals("Payout", StringComparison.OrdinalIgnoreCase))
            {
                header = row;
            }
        }

        if (header == 0)
        {
            throw new ImportException("The Payout page doesn't have its table of envelopes.");
        }

        for (int i = 0; i < Denominations.Count; i++)
        {
            if (!Text(ws.Cell(header, 5 + i)).Equals(Denominations.Label(Denominations.All[i]), StringComparison.Ordinal))
            {
                throw new ImportException("The columns of notes and coins on the Payout page aren't in the usual order (€50 down to €1).");
            }
        }

        var envelopes = new List<ExportedEnvelope>();
        for (int row = header + 1; row <= last; row++)
        {
            string name = Text(ws.Cell(row, 2));
            if (name.Length == 0 || (Text(ws.Cell(row, 1)).Length == 0 && Text(ws.Cell(row, 3)).Length == 0 &&
                                     name is "Used" or "In pot" or "Left over"))
            {
                break;
            }

            var counts = new int[Denominations.Count];
            for (int i = 0; i < counts.Length; i++)
            {
                counts[i] = WholeNumber(ws.Cell(row, 5 + i), row, $"{name}'s {Denominations.Label(Denominations.All[i])} pieces");
            }

            envelopes.Add(new ExportedEnvelope(
                row,
                name,
                Text(ws.Cell(row, 1)).Equals("Yes", StringComparison.OrdinalIgnoreCase),
                WholeNumber(ws.Cell(row, 4), row, $"{name}'s payout"),
                counts,
                WholeNumber(ws.Cell(row, 12), row, $"how much {name}'s envelope is short")));
        }

        return envelopes;
    }

    // ===== Hidden properties =====

    private static Dictionary<string, string> ReadProperties(XLWorkbook workbook)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in workbook.CustomProperties)
        {
            if (property.Name.StartsWith("TipCalculator", StringComparison.OrdinalIgnoreCase))
            {
                properties[property.Name] = Convert.ToString(property.Value, CultureInfo.InvariantCulture) ?? "";
            }
        }

        return properties;
    }

    private static ExportedRules? ReadRules(IReadOnlyDictionary<string, string> p)
    {
        var invariant = CultureInfo.InvariantCulture;
        return p.TryGetValue(SheetFileProperties.FloorShare, out string? share) &&
               decimal.TryParse(share, NumberStyles.Number, invariant, out decimal floorShare) && floorShare is >= 0m and <= 100m &&
               p.TryGetValue(SheetFileProperties.NoChefs, out string? noChefs) && bool.TryParse(noChefs, out bool noChefsValue) &&
               p.TryGetValue(SheetFileProperties.GmMode, out string? gmMode) && Enum.TryParse(gmMode, out GmMode mode) && Enum.IsDefined(mode) &&
               p.TryGetValue(SheetFileProperties.GmRounding, out string? gmRounding) && Enum.TryParse(gmRounding, out GmRounding rounding) && Enum.IsDefined(rounding) &&
               p.TryGetValue(SheetFileProperties.GmStep, out string? step) && decimal.TryParse(step, NumberStyles.Number, invariant, out decimal gmStep) && gmStep > 0 &&
               p.TryGetValue(SheetFileProperties.PayoutRounding, out string? payout) && Enum.TryParse(payout, out PayoutRoundingMode payoutMode) && Enum.IsDefined(payoutMode)
            ? new ExportedRules(floorShare, noChefsValue, mode, rounding, gmStep, payoutMode)
            : null;
    }

    // ===== Cells and text =====

    private static string Text(IXLCell cell)
    {
        var value = cell.Value;
        return value.Type switch
        {
            XLDataType.Blank => "",
            XLDataType.Text => value.GetText().Trim(),
            XLDataType.Number => value.GetNumber().ToString(CultureInfo.InvariantCulture),
            XLDataType.Boolean => value.GetBoolean() ? "TRUE" : "FALSE",
            XLDataType.DateTime => value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => cell.GetFormattedString().Trim(),
        };
    }

    private static decimal? Number(IXLCell cell, int row, string what)
    {
        var value = cell.Value;
        switch (value.Type)
        {
            case XLDataType.Blank:
                return null;
            case XLDataType.Number when double.IsFinite(value.GetNumber()) && Math.Abs(value.GetNumber()) < 1e12:
                return (decimal)value.GetNumber();
            case XLDataType.Text:
                string text = value.GetText().Replace("€", "").Replace(",", "").Trim();
                if (text.Length == 0 || text is "–" or "-")
                {
                    return null;
                }

                if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out decimal parsed))
                {
                    return parsed;
                }

                break;
        }

        throw new ImportException($"Row {row}: {what} isn't a number.");
    }

    private static int WholeNumber(IXLCell cell, int row, string what)
    {
        decimal value = Number(cell, row, what) ?? 0m;
        if (value < 0 || value != decimal.Truncate(value) || value > 1_000_000m)
        {
            throw new ImportException($"Row {row}: {what} should be a whole number.");
        }

        return (int)value;
    }

    /// <summary>The first row from <paramref name="from"/> whose first cell is exactly <paramref name="label"/>, or 0.</summary>
    private static int FindRow(IXLWorksheet ws, int from, int to, string label) => LabelRow(ws, from, to, label) ?? 0;

    private static int? LabelRow(IXLWorksheet ws, int from, int to, string label)
    {
        for (int row = Math.Max(1, from); row <= to; row++)
        {
            if (Text(ws.Cell(row, 1)).Equals(label, StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    /// <summary>"1 Mar 2026 – 31 Mar 2026", as written by <see cref="Display.Period"/>.</summary>
    public static bool TryParsePeriod(string text, out DateOnly start, out DateOnly end)
    {
        start = end = default;
        string[] parts = text.Split(['–', '—'], 2);
        if (parts.Length != 2)
        {
            parts = text.Split(" - ", 2);
        }

        return parts.Length == 2 && TryParseDate(parts[0], out start) && TryParseDate(parts[1], out end);
    }

    public static bool TryParseDate(string text, out DateOnly date)
    {
        text = text.Trim();
        string[] formats = ["d MMM yyyy", "d MMMM yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"];
        if (DateOnly.TryParseExact(text, formats, Display.Culture, DateTimeStyles.AllowWhiteSpaces, out date) ||
            DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date))
        {
            return true;
        }

        // Month names however the PC wrote them ("Sep", "Sept", "September").
        var match = DayMonthYear().Match(text);
        if (match.Success)
        {
            string month = match.Groups[2].Value.ToLowerInvariant();
            int index = Array.FindIndex(Months, m => month.StartsWith(m, StringComparison.Ordinal));
            if (index >= 0 && int.TryParse(match.Groups[1].Value, out int day) && int.TryParse(match.Groups[3].Value, out int year) &&
                year is >= 2000 and <= 2100 && day >= 1 && day <= DateTime.DaysInMonth(year, index + 1))
            {
                date = new DateOnly(year, index + 1, day);
                return true;
            }
        }

        date = default;
        return false;
    }

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private static DateTime? ParseSaved(string text)
    {
        string[] parts = text.Split(',', 2);
        if (!TryParseDate(parts[0], out var date))
        {
            return null;
        }

        var time = parts.Length == 2 && TimeOnly.TryParseExact(parts[1].Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t
            : TimeOnly.MinValue;
        return date.ToDateTime(time);
    }

    [GeneratedRegex(@"^€\s?(\d+)\s+(note|coin)s?$", RegexOptions.IgnoreCase)]
    private static partial Regex CashLabel();

    [GeneratedRegex(@"^(Floor|Chef) pool \((\d+(?:\.\d+)?)\s*%\)$", RegexOptions.IgnoreCase)]
    private static partial Regex PoolLabel();

    [GeneratedRegex(@"^(\d{1,2})\s+([A-Za-z]+)\.?\s+(\d{4})$")]
    private static partial Regex DayMonthYear();
}

/// <summary>What importing some files would do: the sheets to save, new staff to add, and files that can't be used.</summary>
public sealed class ImportPlan
{
    public required IReadOnlyList<ImportItem> Items { get; init; }

    /// <summary>New staff, with placeholder ids below zero (see <see cref="TipDatabase.ImportSheets"/>).</summary>
    public required IReadOnlyList<StaffMember> NewStaff { get; init; }

    public IReadOnlyList<TipSheet> Sheets => Items.Where(i => i.Sheet is not null).Select(i => i.Sheet!).ToList();

    public bool HasSheets => Items.Any(i => i.Sheet is not null);

    /// <summary>A summary for the user, to confirm before importing.</summary>
    public string Describe()
    {
        var text = new List<string>();
        var ready = Items.Where(i => i.Sheet is not null).ToList();
        if (ready.Count > 0)
        {
            text.Add(ready.Count == 1 ? "This tip sheet is ready to import:" : $"These {ready.Count} tip sheets are ready to import:");
            foreach (var item in ready)
            {
                var sheet = item.Sheet!;
                int people = sheet.Result.Lines.Select(l => l.StaffId).Distinct().Count();
                text.Add($"•  {sheet.PeriodText}: {Display.Money(sheet.Result.Total)} shared between {Display.Plural(people, "person", "people")}");
                text.AddRange(item.Notes.Select(n => "     " + n));
            }
        }

        if (NewStaff.Count > 0)
        {
            text.Add("");
            text.Add(NewStaff.Count == 1
                ? "This person isn't on the Staff tab yet, so they'll be added:"
                : "These people aren't on the Staff tab yet, so they'll be added:");
            foreach (var person in NewStaff.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                string role = person.IsGeneralManager ? "general manager" : person.Section switch
                {
                    StaffSection.Floor => "floor staff",
                    StaffSection.Chef => "chef",
                    _ => "static amount",
                };
                text.Add($"•  {person.Name} ({role}{(person.IsActive ? "" : ", inactive: only on older tip sheets")})");
            }
        }

        var problems = Items.Where(i => i.Problem is not null).ToList();
        if (problems.Count > 0)
        {
            text.Add("");
            text.Add(problems.Count == 1 ? "This file can't be imported:" : "These files can't be imported:");
            text.AddRange(problems.Select(p => $"•  {p.FileName}: {p.Problem}"));
        }

        return string.Join("\n", text);
    }
}

public sealed record ImportItem(string FileName, TipSheet? Sheet, string? Problem, IReadOnlyList<string> Notes);

/// <summary>
/// Turns exported tip sheets back into History entries. Each sheet is worked out again from its cash count and hours and
/// must come to exactly the same figures as the file, so a file changed by hand can't put wrong amounts into anyone's
/// profile. The payout (who got which notes and coins, and the ticks) is kept as it was in the file.
/// </summary>
public static class ImportPlanner
{
    public static ImportPlan Plan(IReadOnlyList<string> paths, TipDatabase database, AppSettings settings, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(database);
        var read = new List<ExportedSheet>();
        var items = new List<ImportItem>();
        foreach (string path in paths)
        {
            try
            {
                read.Add(ExcelSheetReader.Read(path));
            }
            catch (ImportException ex)
            {
                items.Add(new ImportItem(Path.GetFileName(path), null, ex.Message, []));
            }
        }

        return Plan(read, items, database.GetStaff(), database.GetPeriods(), settings, now);
    }

    internal static ImportPlan Plan(
        IReadOnlyList<ExportedSheet> sheets,
        List<ImportItem> items,
        IReadOnlyList<StaffMember> staff,
        IReadOnlyList<TipPeriodSummary> saved,
        AppSettings settings,
        DateTime now)
    {
        var newPeople = new Dictionary<string, NewPerson>(StringComparer.Ordinal);
        long nextPlaceholder = -1;

        long IdFor(string name, StaffSection section)
        {
            string key = NameKey(name);
            var existing = staff
                .Where(s => NameKey(s.Name) == key)
                .OrderByDescending(s => s.Section == section)
                .ThenByDescending(s => s.IsActive)
                .ThenBy(s => s.Id)
                .FirstOrDefault();
            if (existing is not null)
            {
                return existing.Id;
            }

            if (!newPeople.TryGetValue(key, out var person))
            {
                person = new NewPerson(nextPlaceholder--, string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
                newPeople[key] = person;
            }

            return person.Id;
        }

        var accepted = new List<(TipSheet Sheet, string File)>();
        foreach (var x in sheets.OrderBy(s => s.StartDate).ThenBy(s => s.EndDate))
        {
            string period = Display.Period(x.StartDate, x.EndDate);
            if (saved.Any(p => p.StartDate == x.StartDate && p.EndDate == x.EndDate))
            {
                items.Add(new ImportItem(x.FileName, null,
                    $"A tip sheet for {period} is already in History. To replace it, delete that one first.", []));
                continue;
            }

            if (accepted.FirstOrDefault(a => a.Sheet.StartDate == x.StartDate && a.Sheet.EndDate == x.EndDate) is { File: { } other })
            {
                items.Add(new ImportItem(x.FileName, null, $"It's for the same tip period as “{other}”.", []));
                continue;
            }

            TipSheet sheet;
            try
            {
                sheet = Build(x, IdFor, settings, now);
            }
            catch (ImportException ex)
            {
                items.Add(new ImportItem(x.FileName, null, ex.Message, []));
                continue;
            }

            var notes = saved
                .Where(p => p.StartDate <= x.EndDate && p.EndDate >= x.StartDate)
                .Select(p => $"Overlaps the saved tip sheet for {p.PeriodText}.")
                .Concat(accepted
                    .Where(a => a.Sheet.StartDate <= x.EndDate && a.Sheet.EndDate >= x.StartDate)
                    .Select(a => $"Overlaps the tip sheet in “{a.File}”."))
                .ToList();
            items.Add(new ImportItem(x.FileName, sheet, null, notes));
            accepted.Add((sheet, x.FileName));
            foreach (var line in sheet.Result.Lines)
            {
                if (newPeople.Values.FirstOrDefault(p => p.Id == line.StaffId) is { } person)
                {
                    person.Seen(sheet.EndDate, line.Section, line.IsGeneralManager);
                }
            }
        }

        // People on the most recent tip sheet are current staff; anyone only on older sheets has probably left.
        var latest = saved.Select(p => p.EndDate).Concat(accepted.Select(a => a.Sheet.EndDate)).DefaultIfEmpty().Max();
        bool needsGm = !staff.Any(s => s.IsActive && s.IsGeneralManager);
        var newStaff = new List<StaffMember>();
        foreach (var person in newPeople.Values.Where(p => p.LastEnd is not null).OrderByDescending(p => p.Id))
        {
            bool active = person.LastEnd == latest;
            bool gm = needsGm && active && person.LastWasGm;
            needsGm &= !gm;
            newStaff.Add(new StaffMember
            {
                Id = person.Id,
                Name = person.Name,
                Section = person.LastWasGm ? StaffSection.Floor : person.LastSection,
                IsGeneralManager = gm,
                IsActive = active,
            });
        }

        return new ImportPlan { Items = items, NewStaff = newStaff };
    }

    /// <summary>Works one sheet out again and checks it matches the file.</summary>
    internal static TipSheet Build(ExportedSheet x, Func<string, StaffSection, long> idFor, AppSettings settings, DateTime now)
    {
        var cash = CashCount.FromQuantities(x.Cash);
        if (cash.Total != x.Summary.Total)
        {
            throw new ImportException($"The cash count adds up to {Display.Money(cash.Total)}, but the sheet says the total tips were {Display.Money(x.Summary.Total)}.");
        }

        // One hours section per person (open question Q5), plus at most one static amount.
        var mainSection = new Dictionary<string, StaffSection>(StringComparer.Ordinal);
        foreach (var person in x.Lines.GroupBy(l => NameKey(l.Name)))
        {
            var withHours = person.Where(l => l.Section != StaffSection.Static).ToList();
            if (withHours.Count > 1 || person.Count(l => l.Section == StaffSection.Static) > 1)
            {
                throw new ImportException(
                    $"{person.First().Name} is on the sheet more than once. If two different people have the same name, give one of " +
                    "them a different name in the file (and on the Staff tab), then try again.");
            }

            mainSection[person.Key] = withHours.Count == 1 ? withHours[0].Section : StaffSection.Static;
        }

        long Id(ExportedLine line) => idFor(line.Name, mainSection[NameKey(line.Name)]);

        var gmLines = x.Lines.Where(l => l.IsGeneralManager).ToList();
        if (gmLines.Count > 1)
        {
            throw new ImportException("The sheet has more than one general manager.");
        }

        var gmLine = gmLines.SingleOrDefault();
        var fixedAmounts = x.Lines.Where(l => l.Section == StaffSection.Static)
            .Select(l => new FixedAmountEntry(Id(l), l.Name, l.Amount, l.Note)).ToList();
        var floor = x.Lines.Where(l => l.Section == StaffSection.Floor && !l.IsGeneralManager)
            .Select(l => new HoursEntry(Id(l), l.Name, l.Hours ?? 0m)).ToList();
        var chefs = x.Lines.Where(l => l.Section == StaffSection.Chef)
            .Select(l => new HoursEntry(Id(l), l.Name, l.Hours ?? 0m)).ToList();

        bool noChefs = x.Rules?.NoChefs ?? (chefs.Count == 0 && x.Summary.FloorSharePercent == 100m);
        decimal floorShare = x.Rules?.FloorSharePercent ??
                             (noChefs ? settings.FloorSharePercent : x.Summary.FloorSharePercent ?? settings.FloorSharePercent);
        var rules = new CalculationRules
        {
            FloorSharePercent = floorShare,
            GmRounding = x.Rules?.GmRounding ?? settings.GmRounding,
            GmRoundingStep = x.Rules?.GmRoundingStep ?? CalculationRules.Default.GmRoundingStep,
        };

        TipSheetInput Input(GeneralManagerEntry? gm, CalculationRules r, PayoutRoundingMode rounding) => new()
        {
            Cash = cash,
            FixedAmounts = fixedAmounts,
            FloorStaff = floor,
            Chefs = chefs,
            GeneralManager = gm,
            NoChefsThisPeriod = noChefs,
            Rules = r,
            PayoutRounding = rounding,
        };

        // The general manager: worked out from the top chef (and how it was rounded), or an amount typed in.
        GeneralManagerEntry? gmEntry = null;
        if (gmLine is not null)
        {
            long gmId = Id(gmLine);
            if (x.Rules is { } known)
            {
                gmEntry = new GeneralManagerEntry(gmId, gmLine.Name, known.GmMode, known.GmMode == GmMode.Manual ? gmLine.Amount : null);
            }
            else
            {
                gmEntry = new GeneralManagerEntry(gmId, gmLine.Name, GmMode.Manual, gmLine.Amount);
                var trial = TipShareCalculator.Calculate(Input(gmEntry, rules, settings.PayoutRounding));
                if (trial is { Succeeded: true, Result.TotalChefHours: > 0 })
                {
                    foreach (var mode in new[] { rules.GmRounding, GmRounding.Nearest, GmRounding.Up, GmRounding.Down }.Distinct())
                    {
                        if (Money.RoundToStep(trial.Result!.TopChefAmount, rules.GmRoundingStep, mode) == gmLine.Amount)
                        {
                            gmEntry = gmEntry with { Mode = GmMode.Automatic, ManualAmount = null };
                            rules = rules with { GmRounding = mode };
                            break;
                        }
                    }
                }
            }
        }

        var outcome = TipShareCalculator.Calculate(Input(gmEntry, rules, settings.PayoutRounding));
        if (!outcome.Succeeded)
        {
            throw new ImportException("Tip Calculator couldn't work the sheet out again: " + string.Join(" ", outcome.Errors));
        }

        var result = outcome.Result!;
        CheckFigures(x, result);
        var (payout, rounding) = BuildPayout(x, result, cash, settings);
        return new TipSheet
        {
            StartDate = x.StartDate,
            EndDate = x.EndDate,
            Input = Input(gmEntry, rules, rounding),
            Result = result,
            Payout = payout,
            SavedAt = x.SavedAt ?? now,
            UpdatedAt = x.SavedAt ?? now,
            ImportedFrom = x.FileName,
            ImportedAt = now,
        };
    }

    /// <summary>Every figure worked out again must be exactly what the file says.</summary>
    private static void CheckFigures(ExportedSheet x, TipCalculationResult result)
    {
        var differences = new List<string>();
        void Compare(string what, decimal inFile, decimal workedOut)
        {
            if (inFile != workedOut)
            {
                differences.Add($"{what}: {Display.Money(inFile)} in the file, {Display.Money(workedOut)} worked out");
            }
        }

        Compare("static amounts", x.Summary.StaticTotal, result.StaticTotal);
        Compare("floor pool", x.Summary.FloorPool, result.FloorPool);
        Compare("chef pool", x.Summary.ChefPool, result.ChefPool);
        Compare("general manager", x.Summary.GmAmount, result.GmAmount);
        Compare("floor pool for staff", x.Summary.FloorPoolForStaff, result.FloorPoolForStaff);

        var fileLines = x.Lines.ToDictionary(l => (NameKey(l.Name), l.Section, l.IsGeneralManager));
        foreach (var line in result.Lines)
        {
            if (!fileLines.Remove((NameKey(line.Name), line.Section, line.IsGeneralManager), out var inFile))
            {
                differences.Add($"{line.Name} isn't in the file's tips table");
                continue;
            }

            Compare($"{line.Name} ({Display.SectionName(line.Section, line.IsGeneralManager)})", inFile.Amount, line.Amount);
            if ((inFile.Hours ?? 0m) != (line.Hours ?? 0m))
            {
                differences.Add($"{line.Name}'s hours");
            }
        }

        differences.AddRange(fileLines.Values.Select(l => $"{l.Name} (row {l.Row}) wouldn't get a share"));
        if (differences.Count > 0)
        {
            throw new ImportException(
                "The figures on the sheet don't match what Tip Calculator works out from its cash count and hours (" +
                string.Join("; ", differences.Take(3)) + (differences.Count > 3 ? "; …" : "") +
                "). It may have been changed after it was exported, so it hasn't been imported.");
        }
    }

    /// <summary>The envelopes as they were in the file (with their ticks), or worked out now if the file has none.</summary>
    private static (PayoutBreakdown Payout, PayoutRoundingMode Rounding) BuildPayout(
        ExportedSheet x, TipCalculationResult result, CashCount cash, AppSettings settings)
    {
        var people = result.Lines
            .Where(l => l.Amount > 0)
            .GroupBy(l => l.StaffId)
            .Select(g => (StaffId: g.Key, g.First().Name, Parts: (IReadOnlyList<PayoutPart>)g.Select(l => new PayoutPart(l.Section, l.IsGeneralManager, l.Amount)).ToList()))
            .ToList();

        if (x.Envelopes is not { } envelopes)
        {
            var rounding = x.Rules?.PayoutRounding ?? settings.PayoutRounding;
            return (PayoutPlanner.Plan(result, cash, rounding), rounding);
        }

        var byName = people.ToDictionary(p => NameKey(p.Name));
        var used = new int[Denominations.Count];
        var list = new List<PayoutEnvelope>();
        var seen = new HashSet<long>();
        foreach (var e in envelopes)
        {
            if (!byName.TryGetValue(NameKey(e.Name), out var person))
            {
                throw new ImportException($"The Payout page has an envelope for {e.Name}, who has no tip on the sheet.");
            }

            if (!seen.Add(person.StaffId))
            {
                throw new ImportException($"The Payout page has two envelopes for {e.Name}.");
            }

            int packed = PayoutBreakdown.ValueOf(e.Counts);
            decimal exact = person.Parts.Sum(p => p.Amount);
            if (packed + e.Shortfall != e.Payout || e.Shortfall > e.Payout || Math.Abs(e.Payout - exact) >= 2m)
            {
                throw new ImportException($"The envelope for {e.Name} on the Payout page doesn't add up.");
            }

            for (int i = 0; i < used.Length; i++)
            {
                used[i] += e.Counts[i];
            }

            list.Add(new PayoutEnvelope
            {
                StaffId = person.StaffId,
                Name = person.Name,
                Parts = person.Parts,
                ExactAmount = exact,
                Payout = e.Payout,
                Counts = e.Counts,
                Shortfall = e.Shortfall,
                IsPaid = e.IsPaid,
            });
        }

        if (people.FirstOrDefault(p => !seen.Contains(p.StaffId)) is { Name: { } missing })
        {
            throw new ImportException($"The Payout page has no envelope for {missing}.");
        }

        for (int i = 0; i < used.Length; i++)
        {
            if (used[i] > cash.Quantities[i])
            {
                int d = Denominations.All[i];
                throw new ImportException($"The envelopes use more {Denominations.Label(d)} {Denominations.KindLabel(d)}s than were counted.");
            }
        }

        var payouts = list.ToDictionary(e => e.StaffId, e => e.Payout);
        var mode = x.Rules?.PayoutRounding ?? InferRounding(result, cash, payouts, settings.PayoutRounding);
        return (new PayoutBreakdown
        {
            Envelopes = list,
            InPot = [.. cash.Quantities],
            Method = list.All(e => e.IsExact) ? AllocationMethod.FairShare : AllocationMethod.Incomplete,
            Notes = [],
            Rounding = mode,
        }, mode);
    }

    /// <summary>The rounding that gives the payouts in the file (older exports don't say which was used).</summary>
    private static PayoutRoundingMode InferRounding(
        TipCalculationResult result, CashCount cash, IReadOnlyDictionary<long, int> payouts, PayoutRoundingMode fallback)
    {
        foreach (var mode in new[] { PayoutRoundingMode.NearestEuro, PayoutRoundingMode.RoundDown, PayoutRoundingMode.ShareEveryEuro, PayoutRoundingMode.ChefsUpFloorDown })
        {
            var plan = PayoutPlanner.Plan(result, cash, mode);
            if (!plan.IsBlocked && plan.Envelopes.Count == payouts.Count &&
                plan.Envelopes.All(e => payouts.TryGetValue(e.StaffId, out int p) && p == e.Payout))
            {
                return mode;
            }
        }

        return fallback;
    }

    /// <summary>Names match ignoring case and extra spaces ("mary  o'brien" is "Mary O'Brien").</summary>
    internal static string NameKey(string name) =>
        string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    private sealed class NewPerson(long id, string name)
    {
        public long Id { get; } = id;

        public string Name { get; } = name;

        public DateOnly? LastEnd { get; private set; }

        public StaffSection LastSection { get; private set; } = StaffSection.Static;

        public bool LastWasGm { get; private set; }

        /// <summary>Called for each line the person has on an imported sheet.</summary>
        public void Seen(DateOnly end, StaffSection section, bool isGm)
        {
            if (LastEnd is { } last && end < last)
            {
                return;
            }

            if (LastEnd != end)
            {
                LastEnd = end;
                LastSection = StaffSection.Static;
                LastWasGm = false;
            }

            // Their hours section counts over a static amount on the same sheet.
            if (section != StaffSection.Static)
            {
                LastSection = section;
            }

            LastWasGm |= isGm;
        }
    }
}
