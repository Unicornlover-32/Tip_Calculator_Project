using System.IO;
using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;

namespace TipCalculator.App.Services;

/// <summary>Saves tip sheets and staff profiles as Excel or PDF files (brief section 5.7, open question Q8).</summary>
public static class ExportService
{
    private const string EuroFormat = "\"€\"#,##0.00";
    private const string WholeEuroFormat = "\"€\"#,##0";
    private const string HoursFormat = "#,##0.##";

    public static string SafeFileName(string text) =>
        string.Concat(text.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

    public static string SheetFileName(TipSheet sheet, string extension) =>
        $"Tip sheet {sheet.StartDate:yyyy-MM-dd} to {sheet.EndDate:yyyy-MM-dd}{extension}";

    // ===== Excel =====

    /// <summary>
    /// The workbook can be imported again (History → Import from Excel). Hidden document properties record the rules
    /// it was worked out with, so the import can check every figure exactly.
    /// </summary>
    public static void SheetToExcel(TipSheet sheet, string path)
    {
        var r = sheet.Result;
        using var workbook = new XLWorkbook();
        SheetFileProperties.Write(workbook, sheet);
        var ws = workbook.Worksheets.Add("Tip sheet");
        int row = 1;
        ws.Cell(row, 1).Value = "Tip sheet";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 16;
        row += 1;
        Pair(ws, ref row, "Tip period", sheet.PeriodText);
        Pair(ws, ref row, "Saved", Display.DateTime(sheet.SavedAt));
        row++;

        SectionTitle(ws, ref row, "Cash count");
        HeaderRow(ws, row++, "Note or coin", "Quantity", "Value");
        for (int i = 0; i < Denominations.Count; i++)
        {
            int d = Denominations.All[i];
            int q = sheet.Input.Cash.Quantities[i];
            ws.Cell(row, 1).Value = $"{Denominations.Label(d)} {Denominations.KindLabel(d)}";
            ws.Cell(row, 2).Value = q;
            Money(ws.Cell(row, 3), q * d);
            row++;
        }

        ws.Cell(row, 1).Value = "Total";
        ws.Cell(row, 2).Value = sheet.Input.Cash.PieceCount;
        Money(ws.Cell(row, 3), sheet.Input.Cash.Total);
        ws.Row(row).Style.Font.Bold = true;
        row += 2;

        SectionTitle(ws, ref row, "How the tips were shared");
        MoneyPair(ws, ref row, "Total tips (cash count)", r.Total);
        MoneyPair(ws, ref row, "Static amounts", r.StaticTotal);
        MoneyPair(ws, ref row, "Remaining", r.Remaining);
        MoneyPair(ws, ref row, $"Floor pool ({Display.Percent(r.FloorSharePercent)})", r.FloorPool);
        MoneyPair(ws, ref row, $"Chef pool ({Display.Percent(100m - r.FloorSharePercent)})", r.ChefPool);
        Pair(ws, ref row, "Total chef hours", r.TotalChefHours, HoursFormat);
        Pair(ws, ref row, "Chef hourly rate", Math.Round(r.ChefHourlyRate, 4), "\"€\"#,##0.00##");
        MoneyPair(ws, ref row, "General manager", r.GmAmount);
        MoneyPair(ws, ref row, "Floor pool for staff", r.FloorPoolForStaff);
        Pair(ws, ref row, "Total floor hours", r.TotalFloorHours, HoursFormat);
        Pair(ws, ref row, "Floor hourly rate", Math.Round(r.FloorHourlyRate, 4), "\"€\"#,##0.00##");
        row++;

        SectionTitle(ws, ref row, "Tips");
        HeaderRow(ws, row++, "Name", "Section", "Hours", "Tip", "Note");
        foreach (var line in r.Lines)
        {
            ws.Cell(row, 1).Value = line.Name;
            ws.Cell(row, 2).Value = Display.SectionName(line.Section, line.IsGeneralManager);
            if (line.Hours is { } hours)
            {
                ws.Cell(row, 3).Value = hours;
                ws.Cell(row, 3).Style.NumberFormat.Format = HoursFormat;
            }

            Money(ws.Cell(row, 4), line.Amount);
            ws.Cell(row, 5).Value = line.Note ?? "";
            row++;
        }

        ws.Cell(row, 1).Value = "Total";
        Money(ws.Cell(row, 4), r.PaidTotal);
        ws.Row(row).Style.Font.Bold = true;
        ws.Columns(1, 5).AdjustToContents();

        if (!sheet.Payout.IsBlocked)
        {
            PayoutWorksheet(workbook.Worksheets.Add("Payout"), sheet.PeriodText, sheet.Payout);
        }

        workbook.SaveAs(path);
    }

    public static void ProfileToExcel(StaffProfile profile, string rangeText, string path)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Tips");
        int row = 1;
        ws.Cell(row, 1).Value = $"Tips for {profile.Staff.Name}";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 16;
        row += 1;
        Pair(ws, ref row, "Tip periods", rangeText);
        Pair(ws, ref row, "Exported", Display.DateTime(DateTime.Now));
        row++;
        Pair(ws, ref row, "Total hours", profile.TotalHours, HoursFormat);
        MoneyPair(ws, ref row, "Total tips earned", profile.TotalTips);
        Pair(ws, ref row, "Total cash paid", profile.TotalCash, WholeEuroFormat);
        row++;

        HeaderRow(ws, row++, "Start date", "End date", "Section(s)", "Hours", "Tips earned", "Cash paid");
        foreach (var p in profile.Rows)
        {
            ws.Cell(row, 1).Value = p.StartDate.ToDateTime(TimeOnly.MinValue);
            ws.Cell(row, 2).Value = p.EndDate.ToDateTime(TimeOnly.MinValue);
            ws.Range(row, 1, row, 2).Style.DateFormat.Format = "d mmm yyyy";
            ws.Cell(row, 3).Value = p.Sections;
            ws.Cell(row, 4).Value = p.Hours;
            ws.Cell(row, 4).Style.NumberFormat.Format = HoursFormat;
            Money(ws.Cell(row, 5), p.Tips);
            if (p.CashPaid is { } cash)
            {
                ws.Cell(row, 6).Value = cash;
                ws.Cell(row, 6).Style.NumberFormat.Format = WholeEuroFormat;
            }

            row++;
        }

        ws.Columns(1, 6).AdjustToContents();
        workbook.SaveAs(path);
    }

    private static void PayoutWorksheet(IXLWorksheet ws, string periodText, PayoutBreakdown b)
    {
        int row = 1;
        ws.Cell(row, 1).Value = "Payout breakdown";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 16;
        row += 1;
        Pair(ws, ref row, "Tip period", periodText);
        row++;
        HeaderRow(ws, row++, "Paid", "Person", "Made up of", "Payout", "€50", "€20", "€10", "€5", "€2", "€1", "Pieces", "Short by");
        foreach (var e in b.Envelopes)
        {
            ws.Cell(row, 1).Value = e.IsPaid ? "Yes" : "";
            ws.Cell(row, 2).Value = e.Name;
            ws.Cell(row, 3).Value = e.PartsText;
            ws.Cell(row, 4).Value = e.Payout;
            ws.Cell(row, 4).Style.NumberFormat.Format = WholeEuroFormat;
            for (int i = 0; i < Denominations.Count; i++)
            {
                ws.Cell(row, 5 + i).Value = e.Counts[i];
            }

            ws.Cell(row, 11).Value = e.Pieces;
            if (e.Shortfall > 0)
            {
                ws.Cell(row, 12).Value = e.Shortfall;
                ws.Cell(row, 12).Style.NumberFormat.Format = WholeEuroFormat;
                ws.Row(row).Style.Font.FontColor = XLColor.FromHtml("#B42318");
            }

            row++;
        }

        TotalsRow(ws, ref row, "Used", b.UsedTotal, b.Used);
        TotalsRow(ws, ref row, "In pot", b.PotTotal, b.InPot);
        TotalsRow(ws, ref row, "Left over", b.LeftOverTotal, b.LeftOver);
        ws.Columns(1, 12).AdjustToContents();
    }

    private static void TotalsRow(IXLWorksheet ws, ref int row, string label, int total, int[] counts)
    {
        ws.Cell(row, 2).Value = label;
        ws.Cell(row, 4).Value = total;
        ws.Cell(row, 4).Style.NumberFormat.Format = WholeEuroFormat;
        for (int i = 0; i < counts.Length; i++)
        {
            ws.Cell(row, 5 + i).Value = counts[i];
        }

        ws.Cell(row, 11).Value = counts.Sum();
        ws.Row(row).Style.Font.Bold = true;
        row++;
    }

    private static void SectionTitle(IXLWorksheet ws, ref int row, string title)
    {
        ws.Cell(row, 1).Value = title;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 13;
        row++;
    }

    private static void HeaderRow(IXLWorksheet ws, int row, params string[] headings)
    {
        for (int i = 0; i < headings.Length; i++)
        {
            var cell = ws.Cell(row, i + 1);
            cell.Value = headings[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E3F3F1");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        }
    }

    private static void Pair(IXLWorksheet ws, ref int row, string label, string value)
    {
        ws.Cell(row, 1).Value = label;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 2).Value = value;
        row++;
    }

    private static void Pair(IXLWorksheet ws, ref int row, string label, decimal value, string format)
    {
        ws.Cell(row, 1).Value = label;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 2).Value = value;
        ws.Cell(row, 2).Style.NumberFormat.Format = format;
        row++;
    }

    private static void MoneyPair(IXLWorksheet ws, ref int row, string label, decimal value) =>
        Pair(ws, ref row, label, value, EuroFormat);

    private static void Money(IXLCell cell, decimal value)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = EuroFormat;
    }

    // ===== PDF =====

    public static void SheetToPdf(TipSheet sheet, string path)
    {
        PdfFonts.Register();
        var r = sheet.Result;
        var document = new Document();
        document.Info.Title = $"Tip sheet {sheet.PeriodText}";
        document.Info.Author = "Tip Calculator";
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Segoe UI";
        normal.Font.Size = 9.5;

        var section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.6);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.6);
        var footer = section.Footers.Primary.AddParagraph();
        footer.AddText($"Tip sheet {sheet.PeriodText} · page ");
        footer.AddPageField();
        footer.Format.Font.Size = 8;
        footer.Format.Font.Color = Colors.Gray;

        var title = section.AddParagraph("Tip sheet");
        title.Format.Font.Size = 20;
        title.Format.Font.Bold = true;
        section.AddParagraph($"Tip period: {sheet.PeriodText}").Format.Font.Size = 12;
        var saved = section.AddParagraph($"Saved {Display.DateTime(sheet.SavedAt)}");
        saved.Format.Font.Color = Colors.Gray;
        saved.Format.SpaceAfter = Unit.FromPoint(8);

        PdfHeading(section, "How the tips were shared");
        var summary = PdfTable(section, 11, 5);
        foreach (var (label, value) in PrintService.SummaryRows(r))
        {
            PdfRow(summary, [label, value], [false, true]);
        }

        PdfHeading(section, "Cash count");
        var cash = PdfTable(section, 6, 3, 4);
        PdfRow(cash, ["Note or coin", "Quantity", "Value"], [false, true, true], header: true);
        for (int i = 0; i < Denominations.Count; i++)
        {
            int d = Denominations.All[i];
            int q = sheet.Input.Cash.Quantities[i];
            PdfRow(cash, [$"{Denominations.Label(d)} {Denominations.KindLabel(d)}", q.ToString(Display.Culture), Display.Money(q * d)],
                [false, true, true]);
        }

        PdfRow(cash, ["Total", sheet.Input.Cash.PieceCount.ToString(Display.Culture), Display.Money(sheet.Input.Cash.Total)],
            [false, true, true], bold: true);

        PdfHeading(section, "Tips");
        var tips = PdfTable(section, 6.2, 4.6, 2.4, 3.2);
        PdfRow(tips, ["Name", "Section", "Hours", "Tip"], [false, false, true, true], header: true);
        foreach (var line in r.Lines)
        {
            string sectionName = Display.SectionName(line.Section, line.IsGeneralManager) +
                                 (string.IsNullOrWhiteSpace(line.Note) ? "" : $" ({line.Note})");
            PdfRow(tips, [line.Name, sectionName, line.Hours is { } h ? Display.Hours(h) : "–", Display.Money(line.Amount)],
                [false, false, true, true]);
        }

        PdfRow(tips, ["Total", "", "", Display.Money(r.PaidTotal)], [false, false, true, true], bold: true);
        var check = section.AddParagraph(
            $"Check: {Display.Money(r.StaticTotal)} static + {Display.Money(r.ChefTotal)} chefs + {Display.Money(r.GmAmount)} GM + " +
            $"{Display.Money(r.FloorStaffTotal)} floor = {Display.Money(r.PaidTotal)}" +
            (r.Balances ? " — matches the total tips." : " — does NOT match the total tips."));
        check.Format.SpaceBefore = Unit.FromPoint(4);
        check.Format.Font.Color = r.Balances ? new Color(0x16, 0x65, 0x34) : new Color(0xB4, 0x23, 0x18);

        if (!sheet.Payout.IsBlocked && sheet.Payout.Envelopes.Count > 0)
        {
            section.AddPageBreak();
            PdfHeading(section, "Payout breakdown");
            var b = sheet.Payout;
            var status = section.AddParagraph(b.AllExact
                ? (b.LeftOverTotal == 0
                    ? "Every envelope is exact and every note and coin is used."
                    : $"Every envelope is exact. {Display.Euros(b.LeftOverTotal)} is left over from rounding and stays in the tip box.")
                : $"{Display.Plural(b.Envelopes.Count(e => !e.IsExact), "envelope")} can't be made exact ({Display.Euros(b.ShortfallTotal)} short).");
            status.Format.SpaceAfter = Unit.FromPoint(6);

            var table = PdfTable(section, 1, 3.4, 4.2, 1.7, 1.05, 1.05, 1.05, 1.05, 1.05, 1.05, 1.3);
            table.Format.Font.Size = 8.5;
            bool[] right = [false, false, false, true, true, true, true, true, true, true, true];
            PdfRow(table, ["Paid", "Person", "Made up of", "Payout", "€50", "€20", "€10", "€5", "€2", "€1", "Pieces"], right, header: true);
            foreach (var e in b.Envelopes)
            {
                var cells = new List<string>
                {
                    e.IsPaid ? "Yes" : "",
                    e.IsExact ? e.Name : $"{e.Name} (€{e.Shortfall} short)",
                    e.PartsText,
                    Display.Euros(e.Payout),
                };
                cells.AddRange(e.Counts.Select(c => c == 0 ? "–" : c.ToString(Display.Culture)));
                cells.Add(e.Pieces.ToString(Display.Culture));
                PdfRow(table, cells, right);
            }

            foreach (var (label, total, counts) in new[] { ("Used", b.UsedTotal, b.Used), ("In pot", b.PotTotal, b.InPot), ("Left over", b.LeftOverTotal, b.LeftOver) })
            {
                var cells = new List<string> { "", label, "", Display.Euros(total) };
                cells.AddRange(counts.Select(c => c.ToString(Display.Culture)));
                cells.Add(counts.Sum().ToString(Display.Culture));
                PdfRow(table, cells, right, bold: true);
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(path);
    }

    private static void PdfHeading(Section section, string text)
    {
        var heading = section.AddParagraph(text);
        heading.Format.Font.Size = 13;
        heading.Format.Font.Bold = true;
        heading.Format.SpaceBefore = Unit.FromPoint(10);
        heading.Format.SpaceAfter = Unit.FromPoint(4);
        heading.Format.KeepWithNext = true;
    }

    private static Table PdfTable(Section section, params double[] widthsCm)
    {
        var table = section.AddTable();
        table.Borders.Width = 0;
        table.TopPadding = Unit.FromPoint(2.5);
        table.BottomPadding = Unit.FromPoint(2.5);
        table.LeftPadding = Unit.FromPoint(3);
        table.RightPadding = Unit.FromPoint(3);
        foreach (double width in widthsCm)
        {
            table.AddColumn(Unit.FromCentimeter(width));
        }

        return table;
    }

    private static void PdfRow(Table table, IReadOnlyList<string> cells, IReadOnlyList<bool> alignRight, bool header = false, bool bold = false)
    {
        var row = table.AddRow();
        row.Borders.Bottom.Width = 0.5;
        row.Borders.Bottom.Color = new Color(0xC9, 0xD1, 0xD9);
        if (header)
        {
            row.HeadingFormat = true;
            row.Shading.Color = new Color(0xE3, 0xF3, 0xF1);
        }

        if (header || bold)
        {
            row.Format.Font.Bold = true;
        }

        for (int i = 0; i < cells.Count; i++)
        {
            var paragraph = row.Cells[i].AddParagraph(cells[i]);
            paragraph.Format.Alignment = alignRight[i] ? ParagraphAlignment.Right : ParagraphAlignment.Left;
        }
    }

    /// <summary>Lets the PDF writer use the fonts installed with Windows (Segoe UI, Arial).</summary>
    private static class PdfFonts
    {
        private static readonly object Gate = new();
        private static bool _registered;

        public static void Register()
        {
            lock (Gate)
            {
                if (_registered)
                {
                    return;
                }

                GlobalFontSettings.FontResolver ??= new WindowsFontResolver();
                _registered = true;
            }
        }
    }

    private sealed class WindowsFontResolver : IFontResolver
    {
        private static readonly string FontsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            bool segoe = familyName.Contains("Segoe", StringComparison.OrdinalIgnoreCase);
            string face = segoe
                ? (bold, italic) switch
                {
                    (true, true) => "seguibli.ttf",
                    (true, false) => "segoeuib.ttf",
                    (false, true) => "segoeuii.ttf",
                    _ => "segoeui.ttf",
                }
                : (bold, italic) switch
                {
                    (true, true) => "arialbi.ttf",
                    (true, false) => "arialbd.ttf",
                    (false, true) => "ariali.ttf",
                    _ => "arial.ttf",
                };
            return new FontResolverInfo(face);
        }

        public byte[]? GetFont(string faceName)
        {
            string path = Path.Combine(FontsFolder, faceName);
            if (File.Exists(path))
            {
                return File.ReadAllBytes(path);
            }

            string fallback = Path.Combine(FontsFolder, "arial.ttf");
            return File.Exists(fallback) ? File.ReadAllBytes(fallback) : null;
        }
    }
}
