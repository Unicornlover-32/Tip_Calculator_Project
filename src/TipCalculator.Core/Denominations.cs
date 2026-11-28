using System.Globalization;

namespace TipCalculator.Core;

/// <summary>
/// The euro notes and coins the app works with (brief section 5.1), largest first.
/// All values are whole euros: the smallest piece is the €1 coin.
/// </summary>
public static class Denominations
{
    private static readonly int[] Values = [50, 20, 10, 5, 2, 1];

    /// <summary>€50, €20, €10, €5, €2, €1 — largest first.</summary>
    public static IReadOnlyList<int> All => Values;

    public static int Count => Values.Length;

    public static int IndexOf(int denomination)
    {
        int index = Array.IndexOf(Values, denomination);
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(denomination), denomination, "Not a supported note or coin.");
        }

        return index;
    }

    public static bool IsNote(int denomination) => denomination >= 5;

    /// <summary>"€50", "€2", …</summary>
    public static string Label(int denomination) => "€" + denomination.ToString(CultureInfo.InvariantCulture);

    /// <summary>"note" or "coin".</summary>
    public static string KindLabel(int denomination) => IsNote(denomination) ? "note" : "coin";
}
