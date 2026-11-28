using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Documents;
using ClosedXML.Excel;
using TipCalculator.App;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;
using static TipCalculator.Tests.WorkedExampleTests;

namespace TipCalculator.Tests;

/// <summary>Printing, exports and input parsing from the app itself.</summary>
public sealed class AppTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TipCalculatorAppTests", Guid.NewGuid().ToString("N"));

    public AppTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Excel_export_contains_the_results_and_the_payout_table()
    {
        var sheet = ExampleSheet();
        string path = Path.Combine(_folder, "sheet.xlsx");

        ExportService.SheetToExcel(sheet, path);

        using var workbook = new XLWorkbook(path);
        var tips = workbook.Worksheet("Tip sheet");
        Assert.Equal("Tip sheet", tips.Cell(1, 1).GetString());
        var maryFloor = tips.RowsUsed().First(r => r.Cell(1).GetString() == "Mary" && r.Cell(2).GetString() == "Floor");
        Assert.Equal(889.33m, maryFloor.Cell(4).GetValue<decimal>());

        var payout = workbook.Worksheet("Payout");
        var mary = payout.RowsUsed().First(r => r.Cell(2).GetString() == "Mary");
        Assert.Equal(939, mary.Cell(4).GetValue<int>());
        Assert.Equal([12, 10, 8, 7, 6, 12], Enumerable.Range(5, 6).Select(c => mary.Cell(c).GetValue<int>()));
        var leftOver = payout.RowsUsed().First(r => r.Cell(2).GetString() == "Left over");
        Assert.Equal(1, leftOver.Cell(4).GetValue<int>());
    }

    [Fact]
    public void Pdf_export_writes_a_pdf_file()
    {
        string path = Path.Combine(_folder, "sheet.pdf");

        ExportService.SheetToPdf(ExampleSheet(), path);

        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 5_000, $"PDF is only {bytes.Length} bytes");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        KeepSample(path);
    }

    /// <summary>Set TIPCALC_SAMPLE_DIR to keep a copy of generated files for looking at by eye.</summary>
    private static void KeepSample(string path)
    {
        string? folder = Environment.GetEnvironmentVariable("TIPCALC_SAMPLE_DIR");
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
            File.Copy(path, Path.Combine(folder, "sample-" + Path.GetFileName(path)), overwrite: true);
        }
    }

    [Fact]
    public void Staff_profile_exports_to_excel()
    {
        var profile = new StaffProfile
        {
            Staff = new StaffMember { Id = MaryId, Name = "Mary", Section = StaffSection.Floor },
            Rows =
            [
                new StaffProfileRow(1, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), "Floor + Static", 150m, 939.33m, 939),
            ],
        };
        string path = Path.Combine(_folder, "mary.xlsx");

        ExportService.ProfileToExcel(profile, "All tip periods", path);

        using var workbook = new XLWorkbook(path);
        var ws = workbook.Worksheet("Tips");
        Assert.Equal("Tips for Mary", ws.Cell(1, 1).GetString());
        Assert.Contains(ws.RowsUsed(), r => r.Cell(3).GetString() == "Floor + Static" && r.Cell(5).GetValue<decimal>() == 939.33m);
    }

    [Fact]
    public void Payout_printout_has_the_table_and_envelope_slips()
    {
        RunOnStaThread(() =>
        {
            var sheet = ExampleSheet();
            var document = PrintService.PayoutDocument(PrintService.A4, sheet.PeriodText, sheet.Payout);
            var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.ComputePageCount();

            // Page 1: the table. Then 9 slips at two per row, at least one more page.
            Assert.True(paginator.PageCount >= 2, $"Only {paginator.PageCount} page(s)");
            Assert.Equal(1 + 5, document.Blocks.OfType<BlockUIContainer>().Count() + 1);
        });
    }

    [Fact]
    public void Tip_sheet_printout_builds()
    {
        RunOnStaThread(() =>
        {
            var document = PrintService.SheetDocument(PrintService.A4, ExampleSheet());
            var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.ComputePageCount();
            Assert.True(paginator.PageCount >= 2);
        });
    }

    [Theory]
    [InlineData("", true, 0)]
    [InlineData(" 40 ", true, 40)]
    [InlineData("4o", false, 0)]
    [InlineData("-3", false, 0)]
    [InlineData("2.5", false, 0)]
    [InlineData("9999999", false, 0)]
    public void Quantities_must_be_whole_numbers(string text, bool ok, int expected)
    {
        Assert.Equal(ok, InputParser.TryParseQuantity(text, out int value, out string? error));
        Assert.Equal(expected, value);
        Assert.Equal(ok, error is null);
    }

    [Theory]
    [InlineData("37.5", true, "37.5")]
    [InlineData("37,5", true, "37.5")]
    [InlineData("", true, "0")]
    [InlineData("12.345", false, "0")]
    [InlineData("abc", false, "0")]
    [InlineData("-2", false, "0")]
    public void Hours_allow_two_decimal_places(string text, bool ok, string expected)
    {
        Assert.Equal(ok, InputParser.TryParseHours(text, out decimal value, out _));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("50", true, "50")]
    [InlineData("€12.50", true, "12.50")]
    [InlineData("12,50", true, "12.50")]
    [InlineData("1,250.00", true, "1250.00")]
    [InlineData("1,250", true, "1250")]
    [InlineData("12.505", false, "0")]
    [InlineData("fifty", false, "0")]
    public void Money_is_read_the_way_people_type_it(string text, bool ok, string expected)
    {
        Assert.Equal(ok, InputParser.TryParseMoney(text, out decimal value, out _));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    private static TipSheet ExampleSheet()
    {
        var input = ExampleInput();
        var result = TipShareCalculator.Calculate(input).Result!;
        return new TipSheet
        {
            Id = 1,
            StartDate = new DateOnly(2026, 3, 1),
            EndDate = new DateOnly(2026, 3, 31),
            Input = input,
            Result = result,
            Payout = PayoutPlanner.Plan(result, input.Cash, input.PayoutRounding),
            SavedAt = new DateTime(2026, 4, 1, 10, 0, 0),
            UpdatedAt = new DateTime(2026, 4, 1, 10, 0, 0),
        };
    }

    /// <summary>WPF objects must be created on a single-threaded apartment thread.</summary>
    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
