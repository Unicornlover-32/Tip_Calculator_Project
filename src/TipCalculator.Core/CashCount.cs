namespace TipCalculator.Core;

/// <summary>
/// How many of each note and coin went into the tip pot (brief section 5.1).
/// </summary>
public sealed class CashCount
{
    private readonly int[] _quantities = new int[Denominations.Count];

    public CashCount()
    {
    }

    /// <summary>Creates a count from quantities given in the order of <see cref="Denominations.All"/>.</summary>
    public static CashCount FromQuantities(params int[] quantities)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        if (quantities.Length != Denominations.Count)
        {
            throw new ArgumentException($"Expected {Denominations.Count} quantities (€50 down to €1).", nameof(quantities));
        }

        var count = new CashCount();
        for (int i = 0; i < quantities.Length; i++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(quantities[i], nameof(quantities));
            count._quantities[i] = quantities[i];
        }

        return count;
    }

    /// <summary>Quantity of one denomination, e.g. <c>count[50]</c>.</summary>
    public int this[int denomination]
    {
        get => _quantities[Denominations.IndexOf(denomination)];
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _quantities[Denominations.IndexOf(denomination)] = value;
        }
    }

    /// <summary>Quantities in the order of <see cref="Denominations.All"/>.</summary>
    public IReadOnlyList<int> Quantities => _quantities;

    /// <summary>Total value of the pot in whole euros.</summary>
    public int Total
    {
        get
        {
            long total = 0;
            for (int i = 0; i < _quantities.Length; i++)
            {
                total += (long)_quantities[i] * Denominations.All[i];
            }

            return checked((int)total);
        }
    }

    /// <summary>Number of notes and coins in the pot.</summary>
    public int PieceCount => _quantities.Sum();

    public CashCount Clone() => FromQuantities([.. _quantities]);
}
