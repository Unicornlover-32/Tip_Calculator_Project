namespace TipCalculator.Core;

/// <summary>Money helpers. Everything uses <see cref="decimal"/>, never floating point (brief section 9).</summary>
public static class Money
{
    /// <summary>Rounds to whole cents; halfway rounds up (away from zero).</summary>
    public static decimal RoundCents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Hours are kept to two decimal places (e.g. 37.5 or 37.25).</summary>
    public static decimal RoundHours(decimal hours) => Math.Round(hours, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Rounds <paramref name="value"/> to a multiple of <paramref name="step"/> (the GM rule, brief section 6.3).
    /// With <see cref="GmRounding.Nearest"/>, halfway rounds up: €52.50 → €55.
    /// </summary>
    public static decimal RoundToStep(decimal value, decimal step, GmRounding mode)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step);
        decimal units = value / step;
        decimal rounded = mode switch
        {
            GmRounding.Up => Math.Ceiling(units),
            GmRounding.Down => Math.Floor(units),
            _ => Math.Round(units, MidpointRounding.AwayFromZero),
        };
        return rounded * step;
    }

    /// <summary>
    /// Splits <paramref name="amount"/> between people in proportion to <paramref name="weights"/> (their hours),
    /// in whole cents, so that the parts always add up to exactly <paramref name="amount"/>.
    /// </summary>
    /// <remarks>
    /// Each person first gets their exact share rounded down to the cent; the few cents left over go one
    /// each to the people whose exact share had the largest fraction of a cent (largest remainder method).
    /// For normal figures this gives the same result as rounding every amount to the nearest cent
    /// (it does for the brief's worked example), but the sheet can never be a cent out.
    /// Integer arithmetic is used, so the result is exact.
    /// </remarks>
    public static decimal[] SplitByWeights(decimal amount, IReadOnlyList<decimal> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        int n = weights.Count;
        var result = new decimal[n];
        long cents = (long)Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
        if (n == 0 || cents <= 0)
        {
            return result;
        }

        var w = new long[n];
        long weightTotal = 0;
        for (int i = 0; i < n; i++)
        {
            if (weights[i] < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(weights), "Weights cannot be negative.");
            }

            w[i] = (long)Math.Round(weights[i] * 100m, 0, MidpointRounding.AwayFromZero);
            weightTotal += w[i];
        }

        if (weightTotal == 0)
        {
            return result;
        }

        var whole = new long[n];
        var remainder = new long[n];
        long given = 0;
        for (int i = 0; i < n; i++)
        {
            Int128 numerator = (Int128)cents * w[i];
            whole[i] = (long)(numerator / weightTotal);
            remainder[i] = (long)(numerator % weightTotal);
            given += whole[i];
        }

        long left = cents - given;
        var order = Enumerable.Range(0, n)
            .Where(i => w[i] > 0)
            .OrderByDescending(i => remainder[i])
            .ThenByDescending(i => w[i])
            .ThenBy(i => i)
            .ToArray();
        for (long t = 0; t < left; t++)
        {
            whole[order[t % order.Length]]++;
        }

        for (int i = 0; i < n; i++)
        {
            result[i] = whole[i] / 100m;
        }

        return result;
    }
}
