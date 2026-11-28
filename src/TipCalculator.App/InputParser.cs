using System.Globalization;
using System.Text.RegularExpressions;

namespace TipCalculator.App;

/// <summary>
/// Reads what the user types. Blank boxes count as zero (brief section 5.1). Messages are written for
/// non-technical users (brief section 7.2).
/// </summary>
public static partial class InputParser
{
    private const int MaxQuantity = 100_000;
    private const decimal MaxHours = 10_000m;
    private const decimal MaxMoney = 1_000_000m;

    /// <summary>A count of notes or coins: a whole number, zero or more.</summary>
    public static bool TryParseQuantity(string? text, out int value, out string? error)
    {
        value = 0;
        error = null;
        string t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            return true;
        }

        if (!WholeNumber().IsMatch(t))
        {
            error = "Please enter a whole number, such as 0, 12 or 40.";
            return false;
        }

        if (t.Length > 6 || !int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value > MaxQuantity)
        {
            value = 0;
            error = "That number is too big. Please check the count.";
            return false;
        }

        return true;
    }

    /// <summary>Hours worked: zero or more, up to two decimal places (37.5 or 37,5).</summary>
    public static bool TryParseHours(string? text, out decimal value, out string? error)
    {
        value = 0m;
        error = null;
        string t = (text ?? "").Trim().Replace(',', '.');
        if (t.Length == 0)
        {
            return true;
        }

        if (!DecimalNumber().IsMatch(t) || !decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            value = 0m;
            error = "Please enter hours as a number, such as 40 or 37.5.";
            return false;
        }

        if (value > MaxHours)
        {
            value = 0m;
            error = "That's more hours than seems possible. Please check it.";
            return false;
        }

        if (decimal.Round(value, 2) != value)
        {
            value = 0m;
            error = "Please use no more than two decimal places, such as 37.25.";
            return false;
        }

        return true;
    }

    /// <summary>A euro amount: "50", "12.50", "€1,250.00" or "12,50".</summary>
    public static bool TryParseMoney(string? text, out decimal value, out string? error)
    {
        value = 0m;
        error = null;
        string t = (text ?? "").Trim().Replace("€", "").Replace(" ", "");
        if (t.Length == 0)
        {
            return true;
        }

        // A comma followed by one or two digits at the end is a decimal comma (12,50); otherwise commas group thousands.
        t = DecimalComma().IsMatch(t) && !t.Contains('.') ? t.Replace(',', '.') : t.Replace(",", "");

        if (!MoneyNumber().IsMatch(t) || !decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            value = 0m;
            error = "Please enter an amount in euros, such as 50 or 12.50.";
            return false;
        }

        if (value > MaxMoney)
        {
            value = 0m;
            error = "That amount is too big. Please check it.";
            return false;
        }

        return true;
    }

    /// <summary>Shows a number in a box without trailing zeros: 37.5, 40.</summary>
    public static string FormatHours(decimal hours) => hours.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Shows an amount in a box: 50 or 12.50.</summary>
    public static string FormatMoney(decimal amount) =>
        amount == decimal.Truncate(amount)
            ? amount.ToString("0", CultureInfo.InvariantCulture)
            : amount.ToString("0.00", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex WholeNumber();

    [GeneratedRegex(@"^\d+(\.\d*)?$|^\.\d+$")]
    private static partial Regex DecimalNumber();

    [GeneratedRegex(@"^\d+,\d{1,2}$")]
    private static partial Regex DecimalComma();

    [GeneratedRegex(@"^\d+(\.\d{1,2})?$")]
    private static partial Regex MoneyNumber();
}
