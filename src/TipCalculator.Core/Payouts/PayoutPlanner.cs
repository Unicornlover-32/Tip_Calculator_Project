namespace TipCalculator.Core.Payouts;

/// <summary>
/// Turns a calculated tip sheet into envelopes: combines double entries into one payout per person,
/// rounds to whole euros and shares out the notes and coins (brief section 5.9).
/// </summary>
public static class PayoutPlanner
{
    public static PayoutBreakdown Plan(TipCalculationResult result, CashCount cash, PayoutRoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(cash);
        int[] inPot = [.. cash.Quantities];

        if (cash.Total != result.Total)
        {
            return PayoutBreakdown.Blocked(
                $"The cash count ({Display.Money(cash.Total)}) doesn't match the total on the tip sheet " +
                $"({Display.Money(result.Total)}). Please recheck the cash count and click Calculate again.",
                inPot,
                rounding);
        }

        var people = GroupByPerson(result.Lines);
        decimal[] exact = people.Select(p => p.Parts.Sum(part => part.Amount)).ToArray();
        StaffSection[] sections = people.Select(p => RoundingSection(p.Parts)).ToArray();
        int[] rounded = RoundPayouts(exact, cash.Total, rounding, sections);
        var (order, allocation) = Allocate(people, exact, rounded, inPot);
        var notes = new List<string>(allocation.Notes);

        // The euros left over from rounding have to stay in the pot as actual coins. If the pot doesn't have the
        // right coins for that (e.g. €1 left over but no €1 coins), share the leftover out instead.
        if (!allocation.IsComplete && rounding != PayoutRoundingMode.ShareEveryEuro)
        {
            // Chefs keep their rounding up; the leftover goes to whoever was paid furthest below what they earned.
            int[] shared = rounding == PayoutRoundingMode.ChefsUpFloorDown
                ? ShareLeftover(exact, rounded, cash.Total)
                : RoundPayouts(exact, cash.Total, PayoutRoundingMode.ShareEveryEuro);
            var (sharedOrder, sharedAllocation) = Allocate(people, exact, shared, inPot);
            if (sharedAllocation.IsComplete)
            {
                var extras = Enumerable.Range(0, people.Count)
                    .Where(i => shared[i] > rounded[i])
                    .Select(i => $"{people[i].Name} (+{Display.Euros(shared[i] - rounded[i])})")
                    .ToList();
                rounded = shared;
                order = sharedOrder;
                allocation = sharedAllocation;
                notes = [.. allocation.Notes];
                notes.Insert(0,
                    "The pot didn't have the right coins to leave the rounding difference behind, so it has been shared out instead: " +
                    string.Join(", ", extras) + ".");
            }
        }

        // Rounding every chef up can, in rare cases, come to more than the floor staff's rounding down leaves spare.
        if (rounding == PayoutRoundingMode.ChefsUpFloorDown)
        {
            var notRoundedUp = Enumerable.Range(0, people.Count)
                .Where(i => sections[i] == StaffSection.Chef && rounded[i] < Math.Ceiling(exact[i]))
                .Select(i => $"{people[i].Name} ({Display.Money(exact[i])} → {Display.Euros(rounded[i])})")
                .ToList();
            if (notRoundedUp.Count > 0)
            {
                notes.Insert(0,
                    "There wasn't enough cash in the pot to round every chef up, so " + string.Join(", ", notRoundedUp) +
                    (notRoundedUp.Count == 1 ? " was" : " were") + " rounded down instead.");
            }
        }

        var envelopes = new List<PayoutEnvelope>(order.Length);
        for (int position = 0; position < order.Length; position++)
        {
            int i = order[position];
            envelopes.Add(new PayoutEnvelope
            {
                StaffId = people[i].StaffId,
                Name = people[i].Name,
                Parts = people[i].Parts,
                ExactAmount = exact[i],
                Payout = rounded[i],
                Counts = allocation.Counts[position],
                Shortfall = allocation.Shortfalls[position],
            });
        }

        return new PayoutBreakdown
        {
            Envelopes = envelopes,
            InPot = inPot,
            Method = allocation.Method,
            Notes = notes,
            Rounding = rounding,
        };
    }

    /// <summary>Orders people largest payout first (as in the brief's example table) and shares out the pot.</summary>
    private static (int[] Order, AllocationResult Allocation) Allocate(
        List<(long StaffId, string Name, List<PayoutPart> Parts)> people, decimal[] exact, int[] rounded, int[] inPot)
    {
        int[] order = Enumerable.Range(0, people.Count)
            .OrderByDescending(i => rounded[i])
            .ThenByDescending(i => exact[i])
            .ThenBy(i => people[i].Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => people[i].StaffId)
            .ToArray();
        return (order, PayoutAllocator.Allocate(order.Select(i => rounded[i]).ToArray(), Denominations.All, inPot));
    }

    /// <summary>
    /// Rounds each person's exact amount to whole euros (open question Q1) and makes sure the total never
    /// comes to more than the cash in the pot.
    /// </summary>
    /// <param name="sections">
    /// Which rule applies to each person (see <see cref="RoundingSection"/>). Only used by
    /// <see cref="PayoutRoundingMode.ChefsUpFloorDown"/>; anyone without one is rounded to the nearest euro.
    /// </param>
    public static int[] RoundPayouts(
        IReadOnlyList<decimal> exact, int available, PayoutRoundingMode mode, IReadOnlyList<StaffSection>? sections = null)
    {
        ArgumentNullException.ThrowIfNull(exact);
        if (sections is not null && sections.Count != exact.Count)
        {
            throw new ArgumentException("There must be one section per person.", nameof(sections));
        }

        int n = exact.Count;
        var rounded = new int[n];
        for (int i = 0; i < n; i++)
        {
            rounded[i] = mode switch
            {
                PayoutRoundingMode.NearestEuro => Nearest(exact[i]),
                PayoutRoundingMode.ChefsUpFloorDown => sections?[i] switch
                {
                    StaffSection.Chef => (int)Math.Ceiling(exact[i]),
                    StaffSection.Floor => (int)Math.Floor(exact[i]),
                    _ => Nearest(exact[i]),
                },
                _ => (int)Math.Floor(exact[i]),
            };
        }

        if (mode == PayoutRoundingMode.ShareEveryEuro && n > 0)
        {
            int target = (int)Math.Min(available, Math.Round(exact.Sum(), 0, MidpointRounding.AwayFromZero));
            int extra = target - rounded.Sum();
            int[] byFraction = Enumerable.Range(0, n)
                .OrderByDescending(i => exact[i] - Math.Floor(exact[i]))
                .ThenByDescending(i => exact[i])
                .ThenBy(i => i)
                .ToArray();
            for (int t = 0; t < extra; t++)
            {
                rounded[byFraction[t % n]]++;
            }
        }

        // Never pay out more than the pot holds: take a euro back from whoever was rounded up the most.
        long sum = rounded.Sum(r => (long)r);
        while (sum > available)
        {
            int pick = -1;
            decimal roundedUpBy = decimal.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (rounded[i] > 0 && rounded[i] - exact[i] > roundedUpBy)
                {
                    roundedUpBy = rounded[i] - exact[i];
                    pick = i;
                }
            }

            if (pick < 0)
            {
                break;
            }

            rounded[pick]--;
            sum--;
        }

        return rounded;
    }

    /// <summary>
    /// The rule a person's envelope follows under <see cref="PayoutRoundingMode.ChefsUpFloorDown"/>: chefs (even with a
    /// static amount as well) are rounded as chefs, floor staff and the general manager as floor, and anyone who
    /// only has a static amount as static.
    /// </summary>
    public static StaffSection RoundingSection(IEnumerable<PayoutPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var list = parts as IReadOnlyCollection<PayoutPart> ?? parts.ToList();
        return list.Any(p => p.Section == StaffSection.Chef) ? StaffSection.Chef
            : list.Any(p => p.Section == StaffSection.Floor) ? StaffSection.Floor
            : StaffSection.Static;
    }

    private static int Nearest(decimal value) => (int)Math.Round(value, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Hands out the euros that <paramref name="rounded"/> leaves in the pot, one at a time, to whoever is paid
    /// furthest below what they earned. Used when the leftover can't physically stay in the pot.
    /// </summary>
    private static int[] ShareLeftover(IReadOnlyList<decimal> exact, int[] rounded, int available)
    {
        int n = exact.Count;
        var shared = (int[])rounded.Clone();
        if (n == 0)
        {
            return shared;
        }

        int target = (int)Math.Min(available, Math.Round(exact.Sum(), 0, MidpointRounding.AwayFromZero));
        int extra = target - shared.Sum();
        int[] byShortfall = Enumerable.Range(0, n)
            .OrderByDescending(i => exact[i] - rounded[i])
            .ThenByDescending(i => exact[i])
            .ThenBy(i => i)
            .ToArray();
        for (int t = 0; t < extra; t++)
        {
            shared[byShortfall[t % n]]++;
        }

        return shared;
    }

    private static List<(long StaffId, string Name, List<PayoutPart> Parts)> GroupByPerson(IEnumerable<TipLine> lines)
    {
        var people = new List<(long StaffId, string Name, List<PayoutPart> Parts)>();
        var positions = new Dictionary<long, int>();
        foreach (var line in lines)
        {
            if (line.Amount <= 0)
            {
                continue;
            }

            if (!positions.TryGetValue(line.StaffId, out int position))
            {
                position = people.Count;
                positions[line.StaffId] = position;
                people.Add((line.StaffId, line.Name, []));
            }

            people[position].Parts.Add(new PayoutPart(line.Section, line.IsGeneralManager, line.Amount));
        }

        return people;
    }
}
