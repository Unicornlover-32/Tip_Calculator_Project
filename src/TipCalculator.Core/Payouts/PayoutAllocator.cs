namespace TipCalculator.Core.Payouts;

/// <summary>The notes and coins chosen for each envelope.</summary>
public sealed class AllocationResult
{
    /// <summary>Counts[person][denomination], in the order the payouts and denominations were given.</summary>
    public required int[][] Counts { get; init; }

    /// <summary>Euros still missing from each envelope (all zero when every envelope is exact).</summary>
    public required int[] Shortfalls { get; init; }

    /// <summary>Pieces of each denomination left in the pot.</summary>
    public required int[] PotLeft { get; init; }

    public required AllocationMethod Method { get; init; }

    public required IReadOnlyList<string> Notes { get; init; }

    public bool IsComplete => Shortfalls.All(s => s == 0);
}

/// <summary>
/// Shares the notes and coins in the pot out between the envelopes (brief section 5.9, F10).
/// </summary>
/// <remarks>
/// <para><b>Fair share</b> — for each denomination, largest first:</para>
/// <list type="number">
/// <item>Hand out as many as possible: no more than are in the pot and no more than fit into what people
/// are still owed.</item>
/// <item>Each person's fair share = number handed out × (their amount still to pay ÷ everyone's amount
/// still to pay). Everyone gets the whole-number part, as long as it fits.</item>
/// <item>Spare pieces go one at a time to the largest leftover fractions, as long as they fit.</item>
/// <item>Before committing, check the smaller notes and coins can still finish everyone; if not, move or hold
/// back a piece so they can.</item>
/// </list>
/// <para>The €1 coins finish every envelope. If one still cannot be made exact, pieces are swapped between two
/// envelopes; failing that, an exact search rearranges the pieces; only if that fails is the user warned.</para>
/// </remarks>
public static class PayoutAllocator
{
    private const long PairSearchBudget = 60_000;
    private const long TotalRepairBudget = 2_000_000;
    private const long GlobalSearchBudget = 2_000_000;

    /// <param name="payouts">Whole-euro payout for each person.</param>
    /// <param name="denominations">Denominations in euros, strictly largest first.</param>
    /// <param name="potCounts">How many of each denomination are in the pot.</param>
    public static AllocationResult Allocate(IReadOnlyList<int> payouts, IReadOnlyList<int> denominations, IReadOnlyList<int> potCounts)
    {
        ArgumentNullException.ThrowIfNull(payouts);
        ArgumentNullException.ThrowIfNull(denominations);
        ArgumentNullException.ThrowIfNull(potCounts);
        Validate(payouts, denominations, potCounts);

        int n = payouts.Count;
        int k = denominations.Count;
        int[] denoms = [.. denominations];
        int[] pot = [.. potCounts];
        int[] target = [.. payouts];
        int[] need = [.. payouts];
        int[] left = [.. potCounts];
        int[][] counts = Enumerable.Range(0, n).Select(_ => new int[k]).ToArray();

        var reach = Feasibility.Reachable(pot, denoms, target.Length == 0 ? 0 : target.Max());
        FairShare(denoms, need, left, counts, reach);
        if (need.All(v => v == 0))
        {
            return Build(counts, need, left, AllocationMethod.FairShare, []);
        }

        // If a quick check already proves it impossible, don't spend time searching.
        if (!Feasibility.EachReachable(target, reach[0]) || !Feasibility.NecessaryOk(target, pot, denoms, 0))
        {
            return Build(counts, need, left, AllocationMethod.Incomplete, Explain(denoms, target, pot, need, left, reach[0]));
        }

        long repairBudget = TotalRepairBudget;
        if (RepairBySwaps(denoms, target, need, left, counts, ref repairBudget))
        {
            return Build(counts, need, left, AllocationMethod.FairShareWithSwaps,
                ["A few notes and coins were swapped between envelopes so that every envelope is exact."]);
        }

        var solution = ExactSearch.Solve(target, pot, denoms, counts, GlobalSearchBudget, out _, out _);
        if (solution is not null)
        {
            var potLeft = (int[])pot.Clone();
            foreach (var envelope in solution)
            {
                for (int j = 0; j < k; j++)
                {
                    potLeft[j] -= envelope[j];
                }
            }

            return Build(solution, new int[n], potLeft, AllocationMethod.Rearranged,
                ["The notes and coins in the pot only make every envelope exact if they are rearranged, " +
                 "so the mix in each envelope is less evenly matched to the pot than usual."]);
        }

        return Build(counts, need, left, AllocationMethod.Incomplete, Explain(denoms, target, pot, need, left, reach[0]));
    }

    /// <summary>The fair-share method, denomination by denomination (largest first).</summary>
    /// <param name="reach">Amounts payable from each level down, worked out from the untouched pot.</param>
    private static void FairShare(int[] denoms, int[] need, int[] pot, int[][] counts, bool[][] reach)
    {
        int k = denoms.Length;
        for (int j = 0; j < k; j++)
        {
            int d = denoms[j];
            int[] give = FairDistribute(need, d, pot[j]);

            // Developer note in 5.9: make sure the smaller notes and coins can still finish everyone.
            if (j < k - 1 && give.Any(g => g > 0) && !CanStillFinish(After(need, give, d), pot, denoms, j + 1, reach))
            {
                give = AdjustForLookahead(need, give, d, pot, denoms, j, reach) ?? give;
            }

            for (int i = 0; i < need.Length; i++)
            {
                counts[i][j] += give[i];
                need[i] -= give[i] * d;
                pot[j] -= give[i];
            }
        }
    }

    /// <summary>Shares out one denomination fairly (steps 2 to 4 of "How the breakdown is worked out").</summary>
    internal static int[] FairDistribute(int[] need, int d, int available)
    {
        int n = need.Length;
        var give = new int[n];
        var capacity = new int[n];
        long totalCapacity = 0;
        long totalNeed = 0;
        for (int i = 0; i < n; i++)
        {
            capacity[i] = need[i] / d;
            totalCapacity += capacity[i];
            totalNeed += need[i];
        }

        long handedOut = Math.Min(available, totalCapacity);
        if (handedOut <= 0)
        {
            return give;
        }

        // Whole-number part of each fair share (never more than fits).
        long given = 0;
        for (int i = 0; i < n; i++)
        {
            long share = handedOut * need[i] / totalNeed;
            give[i] = (int)Math.Min(share, capacity[i]);
            given += give[i];
        }

        // Spare pieces: one at a time to the largest leftover fraction that still fits.
        // Score = totalNeed × (fair share − pieces given), kept as an exact integer.
        for (long spare = handedOut - given; spare > 0; spare--)
        {
            int best = -1;
            long bestScore = 0;
            for (int i = 0; i < n; i++)
            {
                if (give[i] >= capacity[i])
                {
                    continue;
                }

                long score = handedOut * need[i] - (long)give[i] * totalNeed;
                if (best < 0 || score > bestScore || (score == bestScore && need[i] > need[best]))
                {
                    best = i;
                    bestScore = score;
                }
            }

            if (best < 0)
            {
                break;
            }

            give[best]++;
        }

        return give;
    }

    /// <summary>
    /// The fair allocation of one denomination would leave amounts the smaller pieces cannot finish.
    /// Tries moving one piece to someone else, or holding one back, and keeps the fairest option that passes.
    /// </summary>
    private static int[]? AdjustForLookahead(int[] need, int[] give, int d, int[] pot, int[] denoms, int j, bool[][] reach)
    {
        int n = need.Length;
        long handedOut = give.Sum();
        long totalNeed = need.Sum(v => (long)v);
        int[]? best = null;
        long bestCost = long.MaxValue;
        var trial = new int[n];
        var after = new int[n];

        for (int a = 0; a < n; a++)
        {
            if (give[a] == 0)
            {
                continue;
            }

            Consider(a, -1, 2 * totalNeed);
            for (int b = 0; b < n; b++)
            {
                if (b != a && (give[b] + 1) * d <= need[b])
                {
                    Consider(a, b, 0);
                }
            }
        }

        return best;

        void Consider(int from, int to, long penalty)
        {
            Array.Copy(give, trial, n);
            trial[from]--;
            if (to >= 0)
            {
                trial[to]++;
            }

            for (int i = 0; i < n; i++)
            {
                after[i] = need[i] - trial[i] * d;
            }

            if (!CanStillFinish(after, pot, denoms, j + 1, reach))
            {
                return;
            }

            long cost = penalty;
            for (int i = 0; i < n; i++)
            {
                cost += Math.Abs(trial[i] * totalNeed - handedOut * need[i]);
            }

            if (cost < bestCost)
            {
                bestCost = cost;
                best = (int[])trial.Clone();
            }
        }
    }

    /// <summary>
    /// Completes unfinished envelopes by re-packing one envelope with the pot, or two envelopes together
    /// (swapping pieces between them), keeping as close to the fair share as possible.
    /// </summary>
    private static bool RepairBySwaps(int[] denoms, int[] target, int[] need, int[] pot, int[][] counts, ref long budget)
    {
        int n = target.Length;
        for (int round = 0; round <= 2 * n; round++)
        {
            var unfinished = Enumerable.Range(0, n)
                .Where(i => need[i] > 0)
                .OrderByDescending(i => need[i])
                .ThenBy(i => i)
                .ToList();
            if (unfinished.Count == 0)
            {
                return true;
            }

            bool progress = false;
            foreach (int x in unfinished)
            {
                var partners = new List<int> { -1 };
                partners.AddRange(Enumerable.Range(0, n)
                    .Where(i => i != x)
                    .OrderByDescending(i => SmallPieces(counts[i], denoms))
                    .ThenBy(i => i));

                foreach (int y in partners)
                {
                    if (budget <= 0)
                    {
                        return false;
                    }

                    int[] group = y < 0 ? [x] : [x, y];
                    if (TrySolveGroup(group, denoms, target, need, pot, counts, ref budget))
                    {
                        progress = true;
                        break;
                    }
                }

                if (progress)
                {
                    break;
                }
            }

            if (!progress)
            {
                return false;
            }
        }

        return need.All(v => v == 0);
    }

    private static bool TrySolveGroup(int[] group, int[] denoms, int[] target, int[] need, int[] pot, int[][] counts, ref long budget)
    {
        int k = denoms.Length;
        var pool = (int[])pot.Clone();
        foreach (int p in group)
        {
            for (int j = 0; j < k; j++)
            {
                pool[j] += counts[p][j];
            }
        }

        var targets = group.Select(p => target[p]).ToArray();
        var preferred = group.Select(p => counts[p]).ToArray();
        var solution = ExactSearch.Solve(targets, pool, denoms, preferred, Math.Min(PairSearchBudget, budget), out _, out long used);
        budget -= used;
        if (solution is null)
        {
            return false;
        }

        for (int g = 0; g < group.Length; g++)
        {
            counts[group[g]] = solution[g];
            need[group[g]] = 0;
        }

        for (int j = 0; j < k; j++)
        {
            pot[j] = pool[j] - solution.Sum(s => s[j]);
        }

        return true;
    }

    private static int SmallPieces(int[] counts, int[] denoms)
    {
        int small = 0;
        for (int j = 0; j < counts.Length; j++)
        {
            if (denoms[j] <= 5)
            {
                small += counts[j];
            }
        }

        return small;
    }

    private static bool CanStillFinish(int[] need, int[] pot, int[] denoms, int from, bool[][] reach) =>
        Feasibility.EachReachable(need, reach[from]) && Feasibility.NecessaryOk(need, pot, denoms, from);

    /// <summary>
    /// Explains, in plain words, why some envelopes could not be made exact: the single most useful reason,
    /// what is short, and what to do about it.
    /// </summary>
    private static List<string> Explain(int[] denoms, int[] target, int[] pot, int[] need, int[] left, bool[] reachable)
    {
        var reasons = Reasons(denoms, target, pot, reachable);
        var notes = new List<string>();
        if (reasons.Count > 0)
        {
            notes.Add(reasons[0]);
        }

        int shortPeople = need.Count(v => v > 0);
        long shortTotal = need.Sum(v => (long)v);
        notes.Add($"{(shortPeople == 1 ? "1 envelope is" : $"{shortPeople} envelopes are")} short by " +
                  $"{Euros(shortTotal)} in total. Still in the pot: {PiecesText(left, denoms)}.");
        notes.Add("Please recheck the cash count. If it is right, swapping some notes for smaller coins " +
                  "would let every envelope be made exact.");
        return notes;
    }

    /// <summary>Every reason found, most specific first.</summary>
    private static List<string> Reasons(int[] denoms, int[] target, int[] pot, bool[] reachable)
    {
        var notes = new List<string>();
        var impossible = target.Where(t => t >= reachable.Length || !reachable[t]).Distinct().Order().ToList();
        if (impossible.Count > 0)
        {
            notes.Add(impossible.Count == 1
                ? $"A payout of {Euros(impossible[0])} can't be made from the notes and coins in the pot."
                : $"Payouts of {string.Join(", ", impossible.Take(8).Select(t => Euros(t)))}{(impossible.Count > 8 ? " and more" : "")} " +
                  "can't be made from the notes and coins in the pot.");
        }

        long potValue = 0;
        long oddPieces = 0;
        for (int j = 0; j < denoms.Length; j++)
        {
            potValue += (long)pot[j] * denoms[j];
            if ((denoms[j] & 1) == 1)
            {
                oddPieces += pot[j];
            }
        }

        long totalPayout = target.Sum(t => (long)t);
        if (totalPayout > potValue)
        {
            notes.Add($"The payouts add up to {Euros(totalPayout)}, but the pot only holds {Euros(potValue)}.");
        }

        int oddPeople = target.Count(t => (t & 1) == 1);
        if (oddPeople > oddPieces)
        {
            notes.Add($"{People(oddPeople)} owed an odd number of euros, but the pot only has {oddPieces} odd " +
                      "pieces (€5 notes and €1 coins). Each odd amount needs at least one.");
        }

        // Smallest denomination first: "not enough small coins" is the easiest problem to act on.
        for (int m = denoms.Length - 2; m >= 0; m--)
        {
            if (!Feasibility.AllMultiplesOf(denoms, 0, m))
            {
                continue;
            }

            int e = denoms[m];
            long residues = target.Sum(t => (long)(t % e));
            long smaller = 0;
            for (int q = m + 1; q < denoms.Length; q++)
            {
                smaller += (long)pot[q] * denoms[q];
            }

            if (residues > smaller)
            {
                notes.Add($"The payouts need at least {Euros(residues)} in notes and coins smaller than €{e}, " +
                          $"but the pot only has {Euros(smaller)} in those.");
            }
        }

        return notes;
    }

    private static string People(int count) => count == 1 ? "1 person is" : $"{count} people are";

    private static string Euros(long value) => "€" + value.ToString("#,##0", Display.Culture);

    private static string PiecesText(int[] counts, int[] denoms)
    {
        var parts = new List<string>();
        for (int j = 0; j < counts.Length; j++)
        {
            if (counts[j] > 0)
            {
                parts.Add($"{counts[j]} × €{denoms[j]}");
            }
        }

        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }

    private static int[] After(int[] need, int[] give, int d)
    {
        var after = new int[need.Length];
        for (int i = 0; i < need.Length; i++)
        {
            after[i] = need[i] - give[i] * d;
        }

        return after;
    }

    private static AllocationResult Build(int[][] counts, int[] need, int[] left, AllocationMethod method, IReadOnlyList<string> notes) =>
        new()
        {
            Counts = counts.Select(c => c.ToArray()).ToArray(),
            Shortfalls = [.. need],
            PotLeft = [.. left],
            Method = method,
            Notes = notes,
        };

    private static void Validate(IReadOnlyList<int> payouts, IReadOnlyList<int> denominations, IReadOnlyList<int> potCounts)
    {
        if (denominations.Count == 0)
        {
            throw new ArgumentException("At least one denomination is needed.", nameof(denominations));
        }

        if (potCounts.Count != denominations.Count)
        {
            throw new ArgumentException("There must be one pot count per denomination.", nameof(potCounts));
        }

        for (int j = 0; j < denominations.Count; j++)
        {
            if (denominations[j] <= 0 || (j > 0 && denominations[j] >= denominations[j - 1]))
            {
                throw new ArgumentException("Denominations must be positive and strictly largest first.", nameof(denominations));
            }

            if (potCounts[j] < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(potCounts), "Pot counts cannot be negative.");
            }
        }

        if (payouts.Any(p => p < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(payouts), "Payouts cannot be negative.");
        }
    }
}
