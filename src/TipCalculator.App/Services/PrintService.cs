using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;

namespace TipCalculator.App.Services;

/// <summary>
/// Builds the printed pages: the payout table and envelope slips (brief section 5.9), and a full tip sheet report.
/// Every document is built for a given page size so it fits whatever paper the printer uses.
/// </summary>
public static class PrintService
{
    private const double PageMargin = 48;

    private static readonly Brush Ink = Frozen(0x1F, 0x29, 0x33);
    private static readonly Brush Muted = Frozen(0x5B, 0x67, 0x75);
    private static readonly Brush Rule = Frozen(0xC9, 0xD1, 0xD9);
    private static readonly Brush Shade = Frozen(0xF0, 0xF4, 0xF6);
    private static readonly Brush ErrorInk = Frozen(0xB4, 0x23, 0x18);
    private static readonly Brush SuccessInk = Frozen(0x16, 0x65, 0x34);

    /// <summary>A4 paper in device-independent pixels (1/96 inch).</summary>
    public static Size A4 { get; } = new(793.7, 1122.5);

    public static void ShowPreview(string title, Func<Size, FlowDocument> build, Window? owner = null)
    {
        owner ??= Application.Current.MainWindow;
        var window = new PrintPreviewWindow(title, build);
        if (owner is { IsVisible: true })
        {
            window.Owner = owner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.ShowDialog();
    }

    /// <summary>One page with the recovery code, to keep somewhere safe.</summary>
    public static FlowDocument RecoveryCodeDocument(Size page, string recoveryCode)
    {
        var doc = NewDocument(page);
        doc.Blocks.Add(Title("Tip Calculator recovery code"));
        doc.Blocks.Add(Line($"Made on {Display.LongDate(DateOnly.FromDateTime(DateTime.Today))}", 10.5, Muted, bottom: 18));
        doc.Blocks.Add(Line(
            "If you forget your Tip Calculator password, this code is the only way back into the tip records. " +
            "Keep this page somewhere safe, away from the PC — for example with the restaurant's other important papers.",
            12, bottom: 18));

        var code = new Paragraph(new Run(recoveryCode))
        {
            FontFamily = new FontFamily("Consolas, Courier New"),
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            Padding = new Thickness(12, 16, 12, 16),
            BorderBrush = Rule,
            BorderThickness = new Thickness(1.5),
            Background = Shade,
            Margin = new Thickness(0, 0, 0, 18),
        };
        doc.Blocks.Add(code);

        doc.Blocks.Add(Heading("How to use it"));
        doc.Blocks.Add(Line("1.  Open Tip Calculator and click “Forgot your password?”.", 12));
        doc.Blocks.Add(Line("2.  Type the code above (capital letters or small letters both work).", 12));
        doc.Blocks.Add(Line("3.  Choose a new password.", 12, bottom: 14));
        doc.Blocks.Add(Line(
            "Anyone who has this code can open the tip records, so don't keep it with the PC or share it. " +
            "If you think someone else has seen it, make a new code in Tip Calculator: Settings → Password → Get a new recovery code.",
            10.5, Muted));
        return doc;
    }

    /// <summary>The full payout table followed by one slip per envelope.</summary>
    public static FlowDocument PayoutDocument(Size page, string periodText, PayoutBreakdown breakdown)
    {
        var doc = NewDocument(page);
        doc.Blocks.Add(Title("Tip payout"));
        doc.Blocks.Add(Line($"Tip period: {periodText}", 13));
        doc.Blocks.Add(Line(
            $"Printed {Display.DateTime(DateTime.Now)} · {Display.Plural(breakdown.Envelopes.Count, "envelope")} · " +
            $"{Display.Euros(breakdown.PayoutTotal)} to pay out", 10.5, Muted, bottom: 10));
        doc.Blocks.Add(PayoutStatus(breakdown));
        doc.Blocks.Add(PayoutTable(breakdown));
        foreach (string note in breakdown.Notes)
        {
            doc.Blocks.Add(Line(note, 10, Muted));
        }

        var slipsHeading = Title("Envelope slips", 18);
        slipsHeading.BreakPageBefore = true;
        doc.Blocks.Add(slipsHeading);
        doc.Blocks.Add(Line("Cut along the dashed lines and attach one slip to each envelope.", 10.5, Muted, bottom: 12));

        double usable = page.Width - 2 * PageMargin;
        const double gap = 16;
        double slipWidth = (usable - gap) / 2;
        for (int i = 0; i < breakdown.Envelopes.Count; i += 2)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(slipWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(slipWidth) });
            row.Children.Add(Slip(breakdown.Envelopes[i], periodText));
            if (i + 1 < breakdown.Envelopes.Count)
            {
                var second = Slip(breakdown.Envelopes[i + 1], periodText);
                Grid.SetColumn(second, 2);
                row.Children.Add(second);
            }

            doc.Blocks.Add(new BlockUIContainer(row) { Margin = new Thickness(0, 0, 0, 12) });
        }

        return doc;
    }

    /// <summary>A saved tip sheet: summary, cash count, everyone's tips and the payout table.</summary>
    public static FlowDocument SheetDocument(Size page, TipSheet sheet)
    {
        var r = sheet.Result;
        var doc = NewDocument(page);
        doc.Blocks.Add(Title("Tip sheet"));
        doc.Blocks.Add(Line($"Tip period: {sheet.PeriodText}", 13));
        doc.Blocks.Add(Line(Display.SavedLine(sheet), 10.5, Muted, bottom: 12));

        doc.Blocks.Add(Heading("How the tips were shared"));
        var summary = NewTable(3, 1.3);
        foreach (var (label, value) in SummaryRows(r))
        {
            AddRow(summary, [label, value], [TextAlignment.Left, TextAlignment.Right]);
        }

        doc.Blocks.Add(summary);

        doc.Blocks.Add(Heading("Cash count"));
        var cash = NewTable(2, 1, 1.2);
        AddRow(cash, ["Note or coin", "Quantity", "Value"], [TextAlignment.Left, TextAlignment.Right, TextAlignment.Right], bold: true, background: Shade);
        for (int i = 0; i < Denominations.Count; i++)
        {
            int d = Denominations.All[i];
            int q = sheet.Input.Cash.Quantities[i];
            AddRow(cash, [$"{Denominations.Label(d)} {Denominations.KindLabel(d)}", q.ToString(Display.Culture), Display.Money(q * d)],
                [TextAlignment.Left, TextAlignment.Right, TextAlignment.Right]);
        }

        AddRow(cash, ["Total", sheet.Input.Cash.PieceCount.ToString(Display.Culture), Display.Money(sheet.Input.Cash.Total)],
            [TextAlignment.Left, TextAlignment.Right, TextAlignment.Right], bold: true);
        doc.Blocks.Add(cash);

        doc.Blocks.Add(Heading("Tips"));
        var tips = NewTable(2.4, 1.6, 0.9, 1.2);
        AddRow(tips, ["Name", "Section", "Hours", "Tip"],
            [TextAlignment.Left, TextAlignment.Left, TextAlignment.Right, TextAlignment.Right], bold: true, background: Shade);
        foreach (var line in r.Lines)
        {
            string section = Display.SectionName(line.Section, line.IsGeneralManager) +
                             (string.IsNullOrWhiteSpace(line.Note) ? "" : $" ({line.Note})");
            AddRow(tips, [line.Name, section, line.Hours is { } h ? Display.Hours(h) : "–", Display.Money(line.Amount)],
                [TextAlignment.Left, TextAlignment.Left, TextAlignment.Right, TextAlignment.Right]);
        }

        AddRow(tips, ["Total", "", "", Display.Money(r.PaidTotal)],
            [TextAlignment.Left, TextAlignment.Left, TextAlignment.Right, TextAlignment.Right], bold: true);
        doc.Blocks.Add(tips);
        doc.Blocks.Add(Line(
            $"Check: {Display.Money(r.StaticTotal)} static + {Display.Money(r.ChefTotal)} chefs + {Display.Money(r.GmAmount)} GM + " +
            $"{Display.Money(r.FloorStaffTotal)} floor = {Display.Money(r.PaidTotal)}" +
            (r.Balances ? " ✓ matches the total tips." : $" — {Display.Money(r.Total - r.PaidTotal)} different from the total tips."),
            10.5, r.Balances ? SuccessInk : ErrorInk));

        if (!sheet.Payout.IsBlocked && sheet.Payout.Envelopes.Count > 0)
        {
            var payoutHeading = Heading("Payout breakdown");
            payoutHeading.BreakPageBefore = true;
            doc.Blocks.Add(payoutHeading);
            doc.Blocks.Add(PayoutStatus(sheet.Payout));
            doc.Blocks.Add(PayoutTable(sheet.Payout));
        }

        return doc;
    }

    internal static IEnumerable<(string Label, string Value)> SummaryRows(TipCalculationResult r)
    {
        yield return ("Total tips (cash count)", Display.Money(r.Total));
        yield return ("Static amounts", Display.Money(r.StaticTotal));
        yield return ("Remaining", Display.Money(r.Remaining));
        yield return ($"Floor pool ({Display.Percent(r.FloorSharePercent)})", Display.Money(r.FloorPool));
        yield return ($"Chef pool ({Display.Percent(100m - r.FloorSharePercent)})", Display.Money(r.ChefPool));
        if (r.TotalChefHours > 0)
        {
            yield return ($"Chef rate ({Display.Hours(r.TotalChefHours)} hours)", Display.Rate(r.ChefHourlyRate));
        }

        yield return ("General manager", Display.Money(r.GmAmount));
        yield return ("Floor pool for staff", Display.Money(r.FloorPoolForStaff));
        if (r.TotalFloorHours > 0)
        {
            yield return ($"Floor rate ({Display.Hours(r.TotalFloorHours)} hours)", Display.Rate(r.FloorHourlyRate));
        }
    }

    private static Paragraph PayoutStatus(PayoutBreakdown b)
    {
        string text = b.AllExact
            ? b.LeftOverTotal == 0
                ? "✓ Every envelope is exact and every note and coin is used."
                : $"✓ Every envelope is exact. {Display.Euros(b.LeftOverTotal)} is left over from rounding and stays in the tip box."
            : $"⚠ {Display.Plural(b.Envelopes.Count(e => !e.IsExact), "envelope")} can't be made exact from the pot " +
              $"({Display.Euros(b.ShortfallTotal)} short in total).";
        return Line(text, 11, b.AllExact ? SuccessInk : ErrorInk, bottom: 6);
    }

    private static Table PayoutTable(PayoutBreakdown b)
    {
        var table = NewTable(0.45, 1.6, 2.2, 0.85, 0.55, 0.55, 0.55, 0.55, 0.55, 0.55, 0.65);
        table.FontSize = 10;
        TextAlignment[] align =
        [
            TextAlignment.Center, TextAlignment.Left, TextAlignment.Left, TextAlignment.Right,
            TextAlignment.Right, TextAlignment.Right, TextAlignment.Right, TextAlignment.Right,
            TextAlignment.Right, TextAlignment.Right, TextAlignment.Right,
        ];
        AddRow(table, ["Paid", "Person", "Made up of", "Payout", "€50", "€20", "€10", "€5", "€2", "€1", "Pieces"],
            align, bold: true, background: Shade);
        foreach (var e in b.Envelopes)
        {
            var cells = new List<string>
            {
                e.IsPaid ? "☑" : "☐",
                e.IsExact ? e.Name : $"{e.Name} (€{e.Shortfall} short)",
                e.PartsText,
                Display.Euros(e.Payout),
            };
            cells.AddRange(e.Counts.Select(c => c == 0 ? "–" : c.ToString(Display.Culture)));
            cells.Add(e.Pieces.ToString(Display.Culture));
            AddRow(table, cells, align, foreground: e.IsExact ? null : ErrorInk);
        }

        AddTotalsRow(table, "Used", b.UsedTotal, b.Used, align, new Thickness(0, 1.5, 0, 0.75));
        AddTotalsRow(table, "In pot", b.PotTotal, b.InPot, align, new Thickness(0, 0, 0, 0.75));
        AddTotalsRow(table, "Left over", b.LeftOverTotal, b.LeftOver, align, new Thickness(0, 0, 0, 0.75));
        return table;
    }

    private static void AddTotalsRow(Table table, string label, int total, int[] counts, TextAlignment[] align, Thickness border)
    {
        var cells = new List<string> { "", label, "", Display.Euros(total) };
        cells.AddRange(counts.Select(c => c.ToString(Display.Culture)));
        cells.Add(counts.Sum().ToString(Display.Culture));
        AddRow(table, cells, align, bold: true, border: border);
    }

    private static FrameworkElement Slip(PayoutEnvelope e, string periodText)
    {
        var grid = new Grid { Height = 190 };
        grid.Children.Add(new Rectangle
        {
            Stroke = Brushes.Gray,
            StrokeThickness = 1,
            StrokeDashArray = [5, 4],
            RadiusX = 6,
            RadiusY = 6,
        });

        var panel = new StackPanel { Margin = new Thickness(16, 12, 16, 10) };
        panel.Children.Add(Text("TIP ENVELOPE", 9, Muted, FontWeights.SemiBold));
        panel.Children.Add(Text(e.Name, 18, Ink, FontWeights.Bold));
        panel.Children.Add(Text($"Tip period: {periodText}", 10.5, Ink));
        panel.Children.Add(Text(Display.Euros(e.Payout), 26, Ink, FontWeights.Bold, top: 4));
        panel.Children.Add(Text(e.PartsText, 10, Muted));

        var counts = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < Denominations.Count; i++)
        {
            int count = e.Counts[i];
            counts.Children.Add(Text($"{count} × {Denominations.Label(Denominations.All[i])}", 12,
                count > 0 ? Ink : Muted, count > 0 ? FontWeights.SemiBold : FontWeights.Normal, top: 2));
        }

        panel.Children.Add(counts);

        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
        var ticks = Text("Packed ☐     Paid ☐", 10, Muted);
        DockPanel.SetDock(ticks, Dock.Right);
        footer.Children.Add(ticks);
        footer.Children.Add(e.IsExact
            ? Text(Display.Plural(e.Pieces, "piece"), 10, Muted)
            : Text($"{Display.Euros(e.Shortfall)} SHORT — see the payout sheet", 10, ErrorInk, FontWeights.SemiBold));
        panel.Children.Add(footer);

        grid.Children.Add(panel);
        return grid;
    }

    private static FlowDocument NewDocument(Size page) => new()
    {
        PageWidth = page.Width,
        PageHeight = page.Height,
        PagePadding = new Thickness(PageMargin),
        ColumnWidth = page.Width,
        ColumnGap = 0,
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = 11,
        Foreground = Ink,
        Background = Brushes.White,
        TextAlignment = TextAlignment.Left,
        IsHyphenationEnabled = false,
        IsOptimalParagraphEnabled = false,
    };

    private static Paragraph Title(string text, double size = 22) => new(new Run(text))
    {
        FontSize = size,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 0, 0, 2),
    };

    private static Paragraph Heading(string text) => new(new Run(text))
    {
        FontSize = 14,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 12, 0, 4),
    };

    private static Paragraph Line(string text, double size, Brush? color = null, double bottom = 2) => new(new Run(text))
    {
        FontSize = size,
        Foreground = color ?? Ink,
        Margin = new Thickness(0, 0, 0, bottom),
    };

    private static TextBlock Text(string text, double size, Brush color, FontWeight? weight = null, double top = 0) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color,
        FontWeight = weight ?? FontWeights.Normal,
        FontFamily = new FontFamily("Segoe UI"),
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(0, top, 0, 0),
    };

    private static Table NewTable(params double[] stars)
    {
        var table = new Table { CellSpacing = 0, FontSize = 10.5, Margin = new Thickness(0, 2, 0, 8) };
        foreach (double star in stars)
        {
            table.Columns.Add(new TableColumn { Width = new GridLength(star, GridUnitType.Star) });
        }

        table.RowGroups.Add(new TableRowGroup());
        return table;
    }

    private static void AddRow(
        Table table,
        IReadOnlyList<string> cells,
        IReadOnlyList<TextAlignment> align,
        bool bold = false,
        Brush? background = null,
        Brush? foreground = null,
        Thickness? border = null)
    {
        var row = new TableRow();
        if (background is not null)
        {
            row.Background = background;
        }

        for (int i = 0; i < cells.Count; i++)
        {
            var paragraph = new Paragraph(new Run(cells[i])) { Margin = new Thickness(0), TextAlignment = align[i] };
            if (bold)
            {
                paragraph.FontWeight = FontWeights.SemiBold;
            }

            if (foreground is not null)
            {
                paragraph.Foreground = foreground;
            }

            row.Cells.Add(new TableCell(paragraph)
            {
                Padding = new Thickness(4, 3.5, 4, 3.5),
                BorderBrush = Rule,
                BorderThickness = border ?? new Thickness(0, 0, 0, 0.75),
            });
        }

        table.RowGroups[0].Rows.Add(row);
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
