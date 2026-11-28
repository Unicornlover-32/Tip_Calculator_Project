using System.IO;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;
using static TipCalculator.Tests.WorkedExampleTests;

namespace TipCalculator.Tests;

/// <summary>Excel files exported from History can be imported back as History entries, updating everyone's profile.</summary>
public sealed class ImportTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 28, 10, 0, 0);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TipCalculatorImportTests", Guid.NewGuid().ToString("N"));
    private readonly TipDatabase _db;

    public ImportTests()
    {
        Directory.CreateDirectory(_folder);
        _db = new TipDatabase(Path.Combine(_folder, "TipCalculator.db"));
        _db.Initialize();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void An_exported_sheet_comes_back_exactly_into_an_empty_app()
    {
        string file = Export(ExampleSheet(PayoutRoundingMode.NearestEuro, paid: ["Sean"]));

        var plan = Plan(file);

        Assert.DoesNotContain(plan.Items, i => i.Problem is not null);
        Assert.Equal(9, plan.NewStaff.Count);
        Assert.All(plan.NewStaff, s => Assert.True(s.IsActive));
        Assert.True(plan.NewStaff.Single(s => s.Name == "General Manager").IsGeneralManager);
        Assert.Equal(StaffSection.Chef, plan.NewStaff.Single(s => s.Name == "Chef A").Section);
        Assert.Equal(StaffSection.Floor, plan.NewStaff.Single(s => s.Name == "Mary").Section); // floor + static: floor
        Assert.Equal(StaffSection.Static, plan.NewStaff.Single(s => s.Name == "Office admin").Section);
        Assert.Contains("9 people", plan.Describe());

        _db.ImportSheets(plan.NewStaff, plan.Sheets);

        var sheet = _db.GetSheet(Assert.Single(_db.GetPeriods()).Id)!;
        Assert.True(sheet.IsImported);
        Assert.Equal(new DateOnly(2026, 3, 1), sheet.StartDate);
        Assert.Equal(new DateOnly(2026, 3, 31), sheet.EndDate);
        Assert.Equal(new DateTime(2026, 4, 1, 10, 0, 0), sheet.SavedAt);
        Assert.Equal(3200m, sheet.Result.Total);
        Assert.Equal(140m, sheet.Result.GmAmount);
        Assert.Equal(889.33m, sheet.Result.Lines.Single(l => l.Name == "Mary" && l.Section == StaffSection.Floor).Amount);
        Assert.Equal(GmMode.Automatic, sheet.Input.GeneralManager!.Mode);
        Assert.Equal(PayoutRoundingMode.NearestEuro, sheet.Input.PayoutRounding);
        Assert.Equal(939, sheet.Payout.Envelopes.Single(e => e.Name == "Mary").Payout);
        Assert.Equal([12, 10, 8, 7, 6, 12], sheet.Payout.Envelopes.Single(e => e.Name == "Mary").Counts);
        Assert.True(sheet.Payout.Envelopes.Single(e => e.Name == "Sean").IsPaid);
        Assert.False(sheet.Payout.Envelopes.Single(e => e.Name == "Mary").IsPaid);
        Assert.Equal(1, sheet.Payout.LeftOverTotal);

        // Everyone's profile now includes the imported sheet.
        var mary = _db.GetStaff().Single(s => s.Name == "Mary");
        var profile = _db.GetStaffProfile(mary.Id)!;
        Assert.Equal(939.33m, profile.TotalTips);
        Assert.Equal(939, profile.TotalCash);
        Assert.Equal(150m, profile.TotalHours);
        Assert.Equal("Floor + Static", Assert.Single(profile.Rows).Sections);
    }

    [Fact]
    public void Staff_already_in_the_app_are_matched_by_name()
    {
        foreach (var (name, section, gm) in new[] { ("mary", StaffSection.Floor, false), ("Sean", StaffSection.Floor, false), ("Chef  A", StaffSection.Chef, false) })
        {
            _db.AddStaff(new StaffMember { Name = name, Section = section, IsGeneralManager = gm });
        }

        var plan = Plan(Export(ExampleSheet()));

        Assert.Equal(["Aoife", "Chef B", "Chef C", "General Manager", "Luke", "Office admin"], plan.NewStaff.Select(s => s.Name).Order());
        _db.ImportSheets(plan.NewStaff, plan.Sheets);
        long maryId = _db.GetStaff().Single(s => s.Name == "mary").Id;
        Assert.Equal(939.33m, _db.GetStaffProfile(maryId)!.TotalTips);
        Assert.Equal(9, _db.GetStaff().Count);
    }

    [Fact]
    public void Files_from_version_1_without_the_hidden_details_still_import()
    {
        string file = Export(ExampleSheet(PayoutRoundingMode.NearestEuro));
        RemoveHiddenProperties(file);

        var plan = Plan(file);

        var sheet = Assert.Single(plan.Sheets);
        Assert.Equal(GmMode.Automatic, sheet.Input.GeneralManager!.Mode);
        Assert.Equal(GmRounding.Nearest, sheet.Input.Rules.GmRounding);
        Assert.Equal(90m, sheet.Input.Rules.FloorSharePercent);
        Assert.False(sheet.Input.NoChefsThisPeriod);
        Assert.Equal(PayoutRoundingMode.NearestEuro, sheet.Input.PayoutRounding);
        Assert.Equal(new DateTime(2026, 4, 1, 10, 0, 0), sheet.SavedAt);
    }

    [Fact]
    public void The_payout_rounding_is_worked_out_from_an_older_file()
    {
        string file = Export(ExampleSheet(PayoutRoundingMode.ChefsUpFloorDown));
        RemoveHiddenProperties(file);

        var sheet = Assert.Single(Plan(file).Sheets);

        Assert.Equal(PayoutRoundingMode.ChefsUpFloorDown, sheet.Input.PayoutRounding);
        Assert.Equal(70, sheet.Payout.Envelopes.Single(e => e.Name == "Chef C").Payout);
        Assert.Equal(592, sheet.Payout.Envelopes.Single(e => e.Name == "Aoife").Payout);
    }

    [Fact]
    public void A_typed_in_general_manager_amount_and_no_chefs_come_back()
    {
        var input = new TipSheetInput
        {
            Cash = CashCount.FromQuantities(2, 5, 3, 1, 2, 1), // €240
            FloorStaff = [new(MaryId, "Mary", 40m), new(SeanId, "Sean", 20m)],
            GeneralManager = new GeneralManagerEntry(GmId, "General Manager", GmMode.Manual, 37.50m),
            NoChefsThisPeriod = true,
            PayoutRounding = PayoutRoundingMode.ChefsUpFloorDown,
        };
        string file = Export(Sheet(input, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)));
        string older = Path.Combine(_folder, "older.xlsx");
        File.Copy(file, older);
        RemoveHiddenProperties(older);

        foreach (string path in new[] { file, older })
        {
            var sheet = Assert.Single(ImportPlanner.Plan([path], _db, new AppSettings(), Now).Sheets);
            Assert.Equal(GmMode.Manual, sheet.Input.GeneralManager!.Mode);
            Assert.Equal(37.50m, sheet.Input.GeneralManager.ManualAmount);
            Assert.True(sheet.Input.NoChefsThisPeriod);
            Assert.Equal(135m, sheet.Result.Lines.Single(l => l.Name == "Mary").Amount);
            Assert.Equal(37, sheet.Payout.Envelopes.Single(e => e.Name == "General Manager").Payout); // floor: rounded down
        }
    }

    [Fact]
    public void A_file_changed_by_hand_is_not_imported()
    {
        string hours = Export(ExampleSheet(), "hours.xlsx");
        EditTipsRow(hours, "Luke", column: 3, 90m); // hours changed, tips left alone
        string tip = Export(ExampleSheet(), "tip.xlsx");
        EditTipsRow(tip, "Sean", column: 4, 750m);

        var plan = ImportPlanner.Plan([hours, tip], _db, new AppSettings(), Now);

        Assert.False(plan.HasSheets);
        Assert.Empty(plan.NewStaff);
        Assert.All(plan.Items, i => Assert.Contains("don't match", i.Problem));
        Assert.Contains("Sean (Floor): €750.00 in the file, €711.47 worked out", plan.Items.Single(i => i.FileName == "tip.xlsx").Problem);
    }

    [Fact]
    public void A_sheet_already_in_history_is_not_imported_twice()
    {
        string file = Export(ExampleSheet());
        var first = Plan(file);
        _db.ImportSheets(first.NewStaff, first.Sheets);

        var again = Plan(file);
        var twice = ImportPlanner.Plan([Export(ExampleSheet(), "copy.xlsx", dates: (new(2026, 4, 1), new(2026, 4, 30))),
                                        Export(ExampleSheet(), "copy2.xlsx", dates: (new(2026, 4, 1), new(2026, 4, 30)))],
            _db, new AppSettings(), Now);

        Assert.False(again.HasSheets);
        Assert.Contains("already in History", Assert.Single(again.Items).Problem);
        Assert.Single(twice.Sheets);
        Assert.Contains("same tip period", twice.Items.Single(i => i.Problem is not null).Problem);
        Assert.Empty(twice.NewStaff);
    }

    [Fact]
    public void Overlapping_periods_are_imported_with_a_note()
    {
        string march = Export(ExampleSheet());
        var plan = Plan(march);
        _db.ImportSheets(plan.NewStaff, plan.Sheets);

        var overlapping = Plan(Export(ExampleSheet(), "mid.xlsx", dates: (new(2026, 3, 15), new(2026, 4, 14))));

        var item = Assert.Single(overlapping.Items);
        Assert.NotNull(item.Sheet);
        Assert.Contains("Overlaps the saved tip sheet for 1 Mar 2026", Assert.Single(item.Notes));
    }

    [Fact]
    public void People_only_on_older_sheets_are_added_as_inactive()
    {
        // April is already in the app; March is imported, with someone who has since left.
        var april = Plan(Export(ExampleSheet(), "april.xlsx", dates: (new(2026, 4, 1), new(2026, 4, 30))));
        _db.ImportSheets(april.NewStaff, april.Sheets);
        var input = new TipSheetInput
        {
            Cash = CashCount.FromQuantities(0, 5, 0, 0, 0, 0),
            FloorStaff = [new(MaryId, "Mary", 30m), new(99, "Former Waiter", 10m)],
            NoChefsThisPeriod = true,
        };

        var march = Plan(Export(Sheet(input, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)), "march.xlsx"));

        var leaver = Assert.Single(march.NewStaff);
        Assert.Equal("Former Waiter", leaver.Name);
        Assert.False(leaver.IsActive);
        Assert.Contains("inactive", march.Describe());
        _db.ImportSheets(march.NewStaff, march.Sheets);
        Assert.False(_db.GetStaff().Single(s => s.Name == "Former Waiter").IsActive);
        Assert.Equal(2, _db.GetStaffProfile(_db.GetStaff().Single(s => s.Name == "Mary").Id)!.Rows.Count);
    }

    [Fact]
    public void Files_that_are_not_tip_sheets_are_explained()
    {
        string profile = Path.Combine(_folder, "Tips for Mary.xlsx");
        ExportService.ProfileToExcel(new StaffProfile { Staff = new StaffMember { Name = "Mary" }, Rows = [] }, "All tip periods", profile);
        string text = Path.Combine(_folder, "notes.xlsx");
        File.WriteAllText(text, "not a workbook");

        var plan = ImportPlanner.Plan([profile, text, Path.Combine(_folder, "missing.xlsx")], _db, new AppSettings(), Now);

        Assert.False(plan.HasSheets);
        Assert.Contains("isn't a tip sheet exported by Tip Calculator", plan.Items.Single(i => i.FileName == "Tips for Mary.xlsx").Problem);
        Assert.Contains("isn't an Excel workbook", plan.Items.Single(i => i.FileName == "notes.xlsx").Problem);
        Assert.Contains("couldn't be opened", plan.Items.Single(i => i.FileName == "missing.xlsx").Problem);
        Assert.Contains("These files can't be imported", plan.Describe());
    }

    [Theory]
    [InlineData("1 Mar 2026 – 31 Mar 2026", 2026, 3, 1, 2026, 3, 31)]
    [InlineData("1 Sept 2026 – 30 Sept 2026", 2026, 9, 1, 2026, 9, 30)]
    [InlineData("1 September 2026 - 30 September 2026", 2026, 9, 1, 2026, 9, 30)]
    [InlineData("28 Dec 2025 – 3 Jan 2026", 2025, 12, 28, 2026, 1, 3)]
    public void Tip_periods_are_read_however_the_month_was_written(string text, int y1, int m1, int d1, int y2, int m2, int d2)
    {
        Assert.True(ExcelSheetReader.TryParsePeriod(text, out var start, out var end));
        Assert.Equal(new DateOnly(y1, m1, d1), start);
        Assert.Equal(new DateOnly(y2, m2, d2), end);
    }

    [Fact]
    public void Exports_carry_hidden_details_for_an_exact_import()
    {
        string file = Export(ExampleSheet(PayoutRoundingMode.ChefsUpFloorDown));

        using var workbook = new XLWorkbook(file);
        var properties = workbook.CustomProperties.ToDictionary(p => p.Name, p => Convert.ToString(p.Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("2", properties[SheetFileProperties.Format]);
        Assert.Equal("2026-03-01", properties[SheetFileProperties.StartDate]);
        Assert.Equal("ChefsUpFloorDown", properties[SheetFileProperties.PayoutRounding]);
        Assert.Equal("Automatic", properties[SheetFileProperties.GmMode]);
    }

    // ===== Helpers =====

    private ImportPlan Plan(string file) => ImportPlanner.Plan([file], _db, new AppSettings(), Now);

    private string Export(TipSheet sheet, string? name = null, (DateOnly Start, DateOnly End)? dates = null)
    {
        if (dates is { } d)
        {
            sheet.StartDate = d.Start;
            sheet.EndDate = d.End;
        }

        string path = Path.Combine(_folder, name ?? $"Tip sheet {sheet.StartDate:yyyy-MM-dd}.xlsx");
        ExportService.SheetToExcel(sheet, path);
        return path;
    }

    private static TipSheet ExampleSheet(PayoutRoundingMode rounding = PayoutRoundingMode.NearestEuro, string[]? paid = null)
    {
        var sheet = Sheet(ExampleInput(rounding), new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31));
        foreach (var envelope in sheet.Payout.Envelopes.Where(e => paid?.Contains(e.Name) == true))
        {
            envelope.IsPaid = true;
        }

        return sheet;
    }

    private static TipSheet Sheet(TipSheetInput input, DateOnly start, DateOnly end)
    {
        var result = TipShareCalculator.Calculate(input).Result!;
        return new TipSheet
        {
            Id = 1,
            StartDate = start,
            EndDate = end,
            Input = input,
            Result = result,
            Payout = PayoutPlanner.Plan(result, input.Cash, input.PayoutRounding),
            SavedAt = new DateTime(2026, 4, 1, 10, 0, 0),
            UpdatedAt = new DateTime(2026, 4, 1, 10, 0, 0),
        };
    }

    /// <summary>Makes the file look like one exported by Tip Calculator 1.0, which had no hidden details.</summary>
    private static void RemoveHiddenProperties(string path)
    {
        using var workbook = new XLWorkbook(path);
        foreach (string name in workbook.CustomProperties.Select(p => p.Name).ToList())
        {
            workbook.CustomProperties.Delete(name);
        }

        workbook.Save();
    }

    private static void EditTipsRow(string path, string name, int column, decimal value)
    {
        using var workbook = new XLWorkbook(path);
        var row = workbook.Worksheet("Tip sheet").RowsUsed().First(r => r.Cell(1).GetString() == name && r.Cell(2).GetString() == "Floor");
        row.Cell(column).Value = value;
        workbook.Save();
    }
}
