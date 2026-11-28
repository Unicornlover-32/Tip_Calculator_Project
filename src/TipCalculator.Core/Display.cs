using System.Globalization;
using TipCalculator.Core.Payouts;

namespace TipCalculator.Core;

/// <summary>Consistent wording and number formats used on screen, in print and in exports.</summary>
public static class Display
{
    /// <summary>Irish English with the euro: €1,234.56 and 1 Mar 2026.</summary>
    public static CultureInfo Culture { get; } = CreateCulture();

    private static CultureInfo CreateCulture()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-IE").Clone();
        var numbers = culture.NumberFormat;
        numbers.CurrencySymbol = "€";
        numbers.CurrencyPositivePattern = 0; // €n
        numbers.CurrencyNegativePattern = 1; // -€n
        numbers.CurrencyDecimalSeparator = ".";
        numbers.CurrencyGroupSeparator = ",";
        numbers.NumberDecimalSeparator = ".";
        numbers.NumberGroupSeparator = ",";
        culture.DateTimeFormat.LongDatePattern = "d MMMM yyyy"; // "1 April 2026" (fits the date boxes)
        culture.DateTimeFormat.ShortDatePattern = "dd/MM/yyyy";
        return CultureInfo.ReadOnly(culture);
    }

    /// <summary>€1,234.56 — all money is shown with two decimal places (brief section 7.2).</summary>
    public static string Money(decimal value) => value.ToString("C2", Culture);

    /// <summary>€939 — whole-euro cash payouts.</summary>
    public static string Euros(int value) => value.ToString("C0", Culture);

    public static string Hours(decimal hours) => hours.ToString("#,##0.##", Culture);

    public static string Rate(decimal ratePerHour) => Money(Math.Round(ratePerHour, 2, MidpointRounding.AwayFromZero)) + " per hour";

    public static string Percent(decimal percent) => percent.ToString("0.##", Culture) + "%";

    public static string Date(DateOnly date) => date.ToString("d MMM yyyy", Culture);

    public static string LongDate(DateOnly date) => date.ToString("d MMMM yyyy", Culture);

    public static string Period(DateOnly start, DateOnly end) => $"{Date(start)} – {Date(end)}";

    public static string DateTime(System.DateTime value) => value.ToString("d MMM yyyy, HH:mm", Culture);

    /// <summary>"Saved 1 Apr 2026, 10:00", plus when the sheet was imported from Excel and when it was last changed.</summary>
    public static string SavedLine(TipSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var parts = new List<string> { $"Saved {DateTime(sheet.SavedAt)}" };
        System.DateTime changedAfter = sheet.SavedAt;
        if (sheet.ImportedAt is { } imported)
        {
            parts.Add($"imported from Excel {DateTime(imported)}");
            changedAfter = imported;
        }

        if (sheet.UpdatedAt > changedAfter.AddMinutes(1))
        {
            parts.Add($"last changed {DateTime(sheet.UpdatedAt)}");
        }

        return string.Join(" · ", parts);
    }

    public static string SectionName(StaffSection section, bool isGeneralManager = false) =>
        isGeneralManager
            ? "Floor (GM)"
            : section switch
            {
                StaffSection.Floor => "Floor",
                StaffSection.Chef => "Chef",
                _ => "Static",
            };

    /// <summary>Plural section names used as headings.</summary>
    public static string SectionHeading(StaffSection section) => section switch
    {
        StaffSection.Floor => "Floor staff",
        StaffSection.Chef => "Chefs",
        _ => "Static amounts",
    };

    /// <summary>
    /// "Floor" for one part, or "Floor €889.33 + Static €50.00" when a person appears in more than one
    /// section (double entry, brief section 5.9).
    /// </summary>
    public static string PartsText(IReadOnlyList<PayoutPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 1)
        {
            return parts[0].Label;
        }

        return string.Join(" + ", parts.Select(p => $"{p.Label} {Money(p.Amount)}"));
    }

    /// <summary>"9 × €50, 8 × €20, 6 × €10" — skips denominations with none.</summary>
    public static string PiecesList(IReadOnlyList<int> counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        var parts = new List<string>();
        for (int i = 0; i < counts.Count && i < Denominations.Count; i++)
        {
            if (counts[i] > 0)
            {
                parts.Add($"{counts[i]} × {Denominations.Label(Denominations.All[i])}");
            }
        }

        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }

    public static string Plural(int count, string singular, string? plural = null) =>
        count == 1 ? $"{count} {singular}" : $"{count} {plural ?? singular + "s"}";
}
