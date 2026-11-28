using System.IO;
using Microsoft.Data.Sqlite;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;

namespace TipCalculator.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TipCalculatorTests", Guid.NewGuid().ToString("N"));
    private readonly TipDatabase _db;

    public DatabaseTests()
    {
        _db = new TipDatabase(Path.Combine(_folder, "data", "TipCalculator.db"));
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
    public void Initialize_can_run_again_on_an_existing_file()
    {
        _db.AddStaff(new StaffMember { Name = "Mary", Section = StaffSection.Floor });

        _db.Initialize();

        Assert.Single(_db.GetStaff());
    }

    [Fact]
    public void Staff_can_be_added_edited_and_deactivated()
    {
        long id = _db.AddStaff(new StaffMember { Name = "  Sean ", Section = StaffSection.Floor });

        var sean = _db.GetStaffMember(id)!;
        Assert.Equal("Sean", sean.Name);
        Assert.True(sean.IsActive);

        sean.Name = "Seán";
        sean.Section = StaffSection.Chef;
        _db.UpdateStaff(sean);
        _db.SetStaffActive(id, false);

        var updated = _db.GetStaffMember(id)!;
        Assert.Equal("Seán", updated.Name);
        Assert.Equal(StaffSection.Chef, updated.Section);
        Assert.False(updated.IsActive);
    }

    [Fact]
    public void Only_one_person_is_general_manager_at_a_time()
    {
        long first = _db.AddStaff(new StaffMember { Name = "Anne", Section = StaffSection.Floor, IsGeneralManager = true });
        long second = _db.AddStaff(new StaffMember { Name = "Brian", Section = StaffSection.Floor, IsGeneralManager = true });

        Assert.False(_db.GetStaffMember(first)!.IsGeneralManager);
        Assert.True(_db.GetStaffMember(second)!.IsGeneralManager);
    }

    [Fact]
    public void General_manager_must_be_floor_staff()
    {
        Assert.Throws<ArgumentException>(() =>
            _db.AddStaff(new StaffMember { Name = "Chef", Section = StaffSection.Chef, IsGeneralManager = true }));
    }

    [Fact]
    public void Worked_example_sheet_round_trips_exactly()
    {
        var sheet = SaveWorkedExample(out var ids);

        var loaded = _db.GetSheet(sheet.Id)!;

        Assert.Equal(new DateOnly(2026, 3, 1), loaded.StartDate);
        Assert.Equal(new DateOnly(2026, 3, 31), loaded.EndDate);
        Assert.Equal(sheet.Input.Cash.Quantities, loaded.Input.Cash.Quantities);
        Assert.Equal(3200m, loaded.Result.Total);
        Assert.Equal(140m, loaded.Result.GmAmount);
        Assert.Equal(2808m, loaded.Result.FloorPool);
        Assert.True(loaded.Result.Balances);
        Assert.Equal(sheet.Result.Lines.Select(l => (l.StaffId, l.Section, l.Hours, l.Amount)),
            loaded.Result.Lines.Select(l => (l.StaffId, l.Section, l.Hours, l.Amount)));
        Assert.Equal(889.33m, loaded.Result.Lines.Single(l => l.StaffId == ids["Mary"] && l.Section == StaffSection.Floor).Amount);
        Assert.Equal("Tip counter", loaded.Result.Lines.Single(l => l.Section == StaffSection.Static && l.StaffId == ids["Mary"]).Note);

        // Inputs come back so the sheet can be edited.
        Assert.Equal(4, loaded.Input.FloorStaff.Count);
        Assert.Equal(3, loaded.Input.Chefs.Count);
        Assert.Equal(2, loaded.Input.FixedAmounts.Count);
        Assert.Equal(GmMode.Automatic, loaded.Input.GeneralManager!.Mode);

        // Payout breakdown comes back exactly.
        Assert.Equal(AllocationMethod.FairShare, loaded.Payout.Method);
        Assert.Equal(sheet.Payout.Envelopes.Select(e => (e.StaffId, e.Payout, string.Join(",", e.Counts))),
            loaded.Payout.Envelopes.Select(e => (e.StaffId, e.Payout, string.Join(",", e.Counts))));
        Assert.Equal("Floor €889.33 + Static €50.00", loaded.Payout.Envelopes.Single(e => e.StaffId == ids["Mary"]).PartsText);
        Assert.Equal(1, loaded.Payout.LeftOverTotal);
    }

    [Fact]
    public void Deactivated_staff_still_appear_on_old_sheets_and_cannot_be_deleted()
    {
        var sheet = SaveWorkedExample(out var ids);

        _db.SetStaffActive(ids["Luke"], false);

        var loaded = _db.GetSheet(sheet.Id)!;
        Assert.Contains(loaded.Result.Lines, l => l.StaffId == ids["Luke"] && l.Name == "Luke");
        Assert.True(_db.StaffHasRecords(ids["Luke"]));
        Assert.Throws<InvalidOperationException>(() => _db.DeleteStaff(ids["Luke"]));
    }

    [Fact]
    public void Staff_without_records_can_be_deleted()
    {
        long id = _db.AddStaff(new StaffMember { Name = "Typo", Section = StaffSection.Floor });

        _db.DeleteStaff(id);

        Assert.Null(_db.GetStaffMember(id));
    }

    [Fact]
    public void Editing_a_saved_sheet_replaces_it()
    {
        var sheet = SaveWorkedExample(out var ids);
        var input = sheet.Input;
        var edited = new TipSheetInput
        {
            Cash = input.Cash,
            FixedAmounts = input.FixedAmounts,
            FloorStaff = input.FloorStaff.Select(f => f.StaffId == ids["Luke"] ? f with { Hours = 90m } : f).ToList(),
            Chefs = input.Chefs,
            GeneralManager = input.GeneralManager,
            Rules = input.Rules,
        };
        var result = TipShareCalculator.Calculate(edited).Result!;
        sheet.Input = edited;
        sheet.Result = result;
        sheet.Payout = PayoutPlanner.Plan(result, edited.Cash, edited.PayoutRounding);

        _db.SaveSheet(sheet);

        Assert.Single(_db.GetPeriods());
        var loaded = _db.GetSheet(sheet.Id)!;
        Assert.Equal(90m, loaded.Result.Lines.Single(l => l.StaffId == ids["Luke"]).Hours);
        Assert.Equal(460m, loaded.Result.TotalFloorHours);
        Assert.Equal(result.Lines.Count, loaded.Result.Lines.Count);
    }

    [Fact]
    public void Latest_end_date_and_overlaps_are_found()
    {
        var march = SaveWorkedExample(out _);
        var april = SaveWorkedExample(out _, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));

        Assert.Equal(new DateOnly(2026, 4, 30), _db.GetLatestEndDate());
        Assert.Equal(new DateOnly(2026, 3, 31), _db.GetLatestEndDate(excludePeriodId: april.Id));
        Assert.Equal([april.Id, march.Id], _db.GetPeriods().Select(p => p.Id)); // newest first

        var overlaps = _db.FindOverlaps(new DateOnly(2026, 3, 15), new DateOnly(2026, 4, 14));
        Assert.Equal(2, overlaps.Count);
        Assert.Empty(_db.FindOverlaps(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)));
        Assert.Single(_db.FindOverlaps(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30)));
        Assert.Empty(_db.FindOverlaps(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30), excludePeriodId: april.Id));
    }

    [Fact]
    public void Staff_profile_totals_hours_tips_and_cash()
    {
        SaveWorkedExample(out var ids);
        SaveWorkedExample(out _, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));

        var mary = _db.GetStaffProfile(ids["Mary"])!;

        Assert.Equal(2, mary.Rows.Count);
        Assert.Equal(300m, mary.TotalHours);
        Assert.Equal(2 * 939.33m, mary.TotalTips);
        Assert.Equal(2 * 939, mary.TotalCash);
        Assert.Equal("Floor + Static", mary.Rows[0].Sections);
        Assert.Equal(new DateOnly(2026, 4, 1), mary.Rows[0].StartDate); // newest first

        var marchOnly = _db.GetStaffProfile(ids["Mary"], new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31))!;
        Assert.Single(marchOnly.Rows);

        var gm = _db.GetStaffProfile(ids["General Manager"])!;
        Assert.Equal("Floor (GM)", gm.Rows[0].Sections);
        Assert.Equal(0m, gm.TotalHours);
        Assert.Equal(280m, gm.TotalTips);
    }

    [Fact]
    public void Paid_out_ticks_are_saved()
    {
        var sheet = SaveWorkedExample(out var ids);

        _db.SetPaidOut(sheet.Id, ids["Sean"], true);

        var loaded = _db.GetSheet(sheet.Id)!;
        Assert.True(loaded.Payout.Envelopes.Single(e => e.StaffId == ids["Sean"]).IsPaid);
        Assert.False(loaded.Payout.Envelopes.Single(e => e.StaffId == ids["Mary"]).IsPaid);
        Assert.Equal(1, _db.GetPeriods().Single().PaidCount);
    }

    [Fact]
    public void Deleting_a_sheet_removes_its_records()
    {
        var sheet = SaveWorkedExample(out var ids);

        _db.DeleteSheet(sheet.Id);

        Assert.Empty(_db.GetPeriods());
        Assert.Null(_db.GetSheet(sheet.Id));
        Assert.False(_db.StaffHasRecords(ids["Mary"]));
    }

    [Fact]
    public void A_copy_can_replace_the_data_again()
    {
        SaveWorkedExample(out _);
        string copy = Path.Combine(_folder, "usb", "copy.db");
        _db.CopyTo(copy);

        _db.AddStaff(new StaffMember { Name = "Added after the copy", Section = StaffSection.Floor });
        Assert.Equal(10, _db.GetStaff().Count);

        var info = TipDatabase.InspectFile(copy, null);
        Assert.Equal(TipDatabase.SchemaVersion, info.SchemaVersion);
        Assert.Equal(9, info.StaffCount);
        Assert.Equal(1, info.SheetCount);
        Assert.Equal(new DateOnly(2026, 3, 31), info.LatestEndDate);

        _db.ReplaceWith(copy, null);

        Assert.Equal(9, _db.GetStaff().Count);
        Assert.Single(_db.GetPeriods());
    }

    [Fact]
    public void A_file_that_is_not_a_data_file_is_rejected()
    {
        string notABackup = Path.Combine(_folder, "notes.db");
        File.WriteAllText(notABackup, "This is not a database.");

        Assert.Throws<InvalidDataException>(() => TipDatabase.InspectFile(notABackup, null));
        Assert.Throws<InvalidDataException>(() => _db.ReplaceWith(notABackup, null));
        Assert.Equal(StoredFileKind.Other, TipDatabase.DetectFile(notABackup));
        Assert.Equal(StoredFileKind.PlainDatabase, TipDatabase.DetectFile(_db.DatabasePath));
        Assert.Equal(StoredFileKind.Missing, TipDatabase.DetectFile(Path.Combine(_folder, "nothing-here.db")));
    }

    [Fact]
    public void Upgrading_a_version_1_file_keeps_its_sheets_and_moves_to_the_new_payout_rounding()
    {
        var sheet = SaveWorkedExample(out _);
        _db.SaveSettings(new AppSettings { PayoutRounding = PayoutRoundingMode.NearestEuro });
        using (var connection = new SqliteConnection($"Data Source={_db.DatabasePath};Pooling=False"))
        {
            // Turn the file back into a version 1 file, as made by Tip Calculator 1.0.
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE TipPeriod DROP COLUMN ImportedFrom; ALTER TABLE TipPeriod DROP COLUMN ImportedAt; PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        _db.Initialize();

        Assert.Equal(PayoutRoundingMode.ChefsUpFloorDown, _db.LoadSettings().PayoutRounding);
        var loaded = _db.GetSheet(sheet.Id)!;
        Assert.Equal(PayoutRoundingMode.NearestEuro, loaded.Input.PayoutRounding); // saved sheets keep their own rules
        Assert.Equal(939, loaded.Payout.Envelopes.Single(e => e.Name == "Mary").Payout);
        Assert.False(loaded.IsImported);
    }

    [Fact]
    public void A_deliberate_choice_of_rounding_survives_the_upgrade()
    {
        _db.SaveSettings(new AppSettings { PayoutRounding = PayoutRoundingMode.ShareEveryEuro });
        using (var connection = new SqliteConnection($"Data Source={_db.DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE TipPeriod DROP COLUMN ImportedFrom; ALTER TABLE TipPeriod DROP COLUMN ImportedAt; PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        _db.Initialize();

        Assert.Equal(PayoutRoundingMode.ShareEveryEuro, _db.LoadSettings().PayoutRounding);
    }

    [Fact]
    public void Imported_sheets_and_new_staff_are_saved_together()
    {
        var existing = SaveWorkedExample(out var ids);
        var newcomer = new StaffMember { Id = -1, Name = "Niamh", Section = StaffSection.Floor };
        var input = new TipSheetInput
        {
            Cash = CashCount.FromQuantities(1, 2, 0, 1, 2, 1), // €100
            FloorStaff = [new(ids["Mary"], "Mary", 30m), new(-1, "Niamh", 10m)],
            NoChefsThisPeriod = true,
        };
        var result = TipShareCalculator.Calculate(input).Result!;
        var imported = new TipSheet
        {
            StartDate = new DateOnly(2026, 4, 1),
            EndDate = new DateOnly(2026, 4, 30),
            Input = input,
            Result = result,
            Payout = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.ChefsUpFloorDown),
            SavedAt = new DateTime(2026, 5, 2, 9, 30, 0),
            ImportedFrom = "Tip sheet 2026-04-01 to 2026-04-30.xlsx",
            ImportedAt = new DateTime(2026, 11, 28, 10, 0, 0),
        };

        _db.ImportSheets([newcomer], [imported]);

        Assert.True(newcomer.Id > 0);
        Assert.Equal("Niamh", _db.GetStaffMember(newcomer.Id)!.Name);
        var loaded = _db.GetSheet(imported.Id)!;
        Assert.True(loaded.IsImported);
        Assert.Equal("Tip sheet 2026-04-01 to 2026-04-30.xlsx", loaded.ImportedFrom);
        Assert.Equal(new DateTime(2026, 5, 2, 9, 30, 0), loaded.SavedAt);
        Assert.Equal(new DateTime(2026, 11, 28, 10, 0, 0), loaded.ImportedAt);
        Assert.Contains(loaded.Result.Lines, l => l.StaffId == newcomer.Id && l.Amount == 25m);
        Assert.Contains(loaded.Payout.Envelopes, e => e.StaffId == newcomer.Id && e.Payout == 25);
        Assert.Equal(2, _db.GetStaffProfile(ids["Mary"])!.Rows.Count);
        Assert.Equal(25m, _db.GetStaffProfile(newcomer.Id)!.TotalTips);
        Assert.Equal(2, _db.GetPeriods().Count);
        Assert.False(_db.GetSheet(existing.Id)!.IsImported);
    }

    [Fact]
    public void A_failed_import_saves_nothing()
    {
        SaveWorkedExample(out var ids);
        var input = new TipSheetInput
        {
            Cash = CashCount.FromQuantities(0, 1, 0, 0, 0, 0),
            FloorStaff = [new(-2, "Nobody", 10m)], // refers to a new person who isn't in the list
            NoChefsThisPeriod = true,
        };
        var result = TipShareCalculator.Calculate(input).Result!;
        var sheet = new TipSheet
        {
            StartDate = new DateOnly(2026, 4, 1),
            EndDate = new DateOnly(2026, 4, 30),
            Input = input,
            Result = result,
            Payout = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.ChefsUpFloorDown),
            ImportedAt = DateTime.Now,
        };

        Assert.Throws<ArgumentException>(() =>
            _db.ImportSheets([new StaffMember { Id = -1, Name = "Someone else", Section = StaffSection.Floor }], [sheet]));

        Assert.Single(_db.GetPeriods());
        Assert.Equal(ids.Count, _db.GetStaff().Count);
    }

    [Fact]
    public void Settings_round_trip()
    {
        Assert.Equal(new AppSettings(), _db.LoadSettings());

        var settings = new AppSettings { FloorSharePercent = 85.5m, GmRounding = GmRounding.Up, PayoutRounding = PayoutRoundingMode.ShareEveryEuro };
        _db.SaveSettings(settings);

        Assert.Equal(settings, _db.LoadSettings());
        _db.SetSetting("Draft", "{}");
        Assert.Equal("{}", _db.GetSetting("Draft"));
        _db.SetSetting("Draft", null);
        Assert.Null(_db.GetSetting("Draft"));
    }

    private TipSheet SaveWorkedExample(out Dictionary<string, long> ids, DateOnly? start = null, DateOnly? end = null)
    {
        ids = _db.GetStaff().ToDictionary(s => s.Name, s => s.Id);
        if (ids.Count == 0)
        {
            (string Name, StaffSection Section, bool Gm)[] people =
            [
                ("General Manager", StaffSection.Floor, true), ("Mary", StaffSection.Floor, false),
                ("Sean", StaffSection.Floor, false), ("Aoife", StaffSection.Floor, false), ("Luke", StaffSection.Floor, false),
                ("Chef A", StaffSection.Chef, false), ("Chef B", StaffSection.Chef, false), ("Chef C", StaffSection.Chef, false),
                ("Office admin", StaffSection.Static, false),
            ];
            foreach (var p in people)
            {
                ids[p.Name] = _db.AddStaff(new StaffMember { Name = p.Name, Section = p.Section, IsGeneralManager = p.Gm });
            }
        }

        var id = ids;
        var input = new TipSheetInput
        {
            Cash = CashCount.FromQuantities(40, 35, 30, 24, 20, 40),
            FixedAmounts = [new(id["Mary"], "Mary", 50m, "Tip counter"), new(id["Office admin"], "Office admin", 30m)],
            FloorStaff = [new(id["Mary"], "Mary", 150m), new(id["Sean"], "Sean", 120m), new(id["Aoife"], "Aoife", 100m), new(id["Luke"], "Luke", 80m)],
            Chefs = [new(id["Chef A"], "Chef A", 160m), new(id["Chef B"], "Chef B", 120m), new(id["Chef C"], "Chef C", 80m)],
            GeneralManager = new GeneralManagerEntry(id["General Manager"], "General Manager", GmMode.Automatic),
        };
        var result = TipShareCalculator.Calculate(input).Result!;
        var sheet = new TipSheet
        {
            StartDate = start ?? new DateOnly(2026, 3, 1),
            EndDate = end ?? new DateOnly(2026, 3, 31),
            Input = input,
            Result = result,
            Payout = PayoutPlanner.Plan(result, input.Cash, input.PayoutRounding),
        };
        _db.SaveSheet(sheet);
        return sheet;
    }
}
