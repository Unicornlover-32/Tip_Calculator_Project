namespace TipCalculator.Core.Payouts;

/// <summary>One part of a person's payout, e.g. their floor share or their static amount.</summary>
public sealed record PayoutPart(StaffSection Section, bool IsGeneralManager, decimal Amount)
{
    public string Label => Display.SectionName(Section, IsGeneralManager);
}

/// <summary>How the notes and coins were shared out.</summary>
public enum AllocationMethod
{
    /// <summary>The fair-share method in brief section 5.9 worked first time.</summary>
    FairShare = 0,

    /// <summary>The fair share needed a few pieces swapping between envelopes to make every envelope exact.</summary>
    FairShareWithSwaps = 1,

    /// <summary>The pieces had to be rearranged more widely to make every envelope exact.</summary>
    Rearranged = 2,

    /// <summary>Not every envelope could be made exact from the notes and coins in the pot.</summary>
    Incomplete = 3,
}

/// <summary>One person's envelope: what they are owed and which notes and coins go in it.</summary>
public sealed class PayoutEnvelope
{
    public required long StaffId { get; init; }

    public required string Name { get; init; }

    /// <summary>The sections the payout comes from (more than one for a double entry).</summary>
    public required IReadOnlyList<PayoutPart> Parts { get; init; }

    /// <summary>The exact amount earned, to the cent.</summary>
    public required decimal ExactAmount { get; init; }

    /// <summary>The cash payout in whole euros.</summary>
    public required int Payout { get; init; }

    /// <summary>How many of each denomination go in the envelope, in the order of <see cref="Denominations.All"/>.</summary>
    public required int[] Counts { get; init; }

    /// <summary>Euros still missing from this envelope (0 when the envelope is exact).</summary>
    public int Shortfall { get; init; }

    /// <summary>Ticked by the user once the envelope is packed or paid out.</summary>
    public bool IsPaid { get; set; }

    public int Pieces => Counts.Sum();

    public int PackedValue
    {
        get
        {
            int value = 0;
            for (int i = 0; i < Counts.Length; i++)
            {
                value += Counts[i] * Denominations.All[i];
            }

            return value;
        }
    }

    public bool IsExact => Shortfall == 0;

    public string PartsText => Display.PartsText(Parts);

    public string PiecesText => Display.PiecesList(Counts);
}

/// <summary>The payout breakdown for a tip sheet (brief section 5.9).</summary>
public sealed class PayoutBreakdown
{
    public required IReadOnlyList<PayoutEnvelope> Envelopes { get; init; }

    /// <summary>The notes and coins in the pot (from the cash count), in the order of <see cref="Denominations.All"/>.</summary>
    public required int[] InPot { get; init; }

    public required AllocationMethod Method { get; init; }

    /// <summary>Explanations for the user (swaps made, what is missing, …).</summary>
    public required IReadOnlyList<string> Notes { get; init; }

    public PayoutRoundingMode Rounding { get; init; }

    /// <summary>Set when no breakdown could be made at all (for example the cash count doesn't match).</summary>
    public string? BlockingError { get; init; }

    public bool IsBlocked => BlockingError is not null;

    public bool AllExact => !IsBlocked && Envelopes.All(e => e.IsExact);

    public int[] Used
    {
        get
        {
            var used = new int[Denominations.Count];
            foreach (var envelope in Envelopes)
            {
                for (int i = 0; i < used.Length; i++)
                {
                    used[i] += envelope.Counts[i];
                }
            }

            return used;
        }
    }

    public int[] LeftOver
    {
        get
        {
            var used = Used;
            return InPot.Select((count, i) => count - used[i]).ToArray();
        }
    }

    public int PotTotal => ValueOf(InPot);

    public int UsedTotal => ValueOf(Used);

    public int LeftOverTotal => ValueOf(LeftOver);

    /// <summary>Sum of everyone's whole-euro payouts.</summary>
    public int PayoutTotal => Envelopes.Sum(e => e.Payout);

    public int ShortfallTotal => Envelopes.Sum(e => e.Shortfall);

    public static int ValueOf(IReadOnlyList<int> counts)
    {
        int value = 0;
        for (int i = 0; i < counts.Count; i++)
        {
            value += counts[i] * Denominations.All[i];
        }

        return value;
    }

    public static PayoutBreakdown Blocked(string message, int[] inPot, PayoutRoundingMode rounding) => new()
    {
        Envelopes = [],
        InPot = inPot,
        Method = AllocationMethod.Incomplete,
        Notes = [],
        Rounding = rounding,
        BlockingError = message,
    };
}
