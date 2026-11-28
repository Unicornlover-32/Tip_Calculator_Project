namespace TipCalculator.Core.Payouts;

/// <summary>
/// Quick checks of whether amounts can still be paid from the smaller notes and coins left in the pot
/// (the developer note in brief section 5.9). Every check is a <em>necessary</em> condition: if one fails the
/// amounts definitely cannot be paid exactly; if all pass they very probably can.
/// </summary>
internal static class Feasibility
{
    /// <summary>
    /// Can <paramref name="need"/> possibly be paid using only denominations at index
    /// <paramref name="from"/> and smaller, with the quantities in <paramref name="pool"/>?
    /// </summary>
    public static bool NecessaryOk(IReadOnlyList<int> need, IReadOnlyList<int> pool, IReadOnlyList<int> denoms, int from)
    {
        int k = denoms.Count;
        long totalNeed = 0;
        int oddNeeds = 0;
        for (int i = 0; i < need.Count; i++)
        {
            totalNeed += need[i];
            if ((need[i] & 1) == 1)
            {
                oddNeeds++;
            }
        }

        if (totalNeed == 0)
        {
            return true;
        }

        if (from >= k)
        {
            return false;
        }

        Span<long> suffix = stackalloc long[k + 1];
        suffix[k] = 0;
        long oddPieces = 0;
        for (int m = k - 1; m >= from; m--)
        {
            suffix[m] = suffix[m + 1] + (long)pool[m] * denoms[m];
            if ((denoms[m] & 1) == 1)
            {
                oddPieces += pool[m];
            }
        }

        // Enough value left in total?
        if (totalNeed > suffix[from])
        {
            return false;
        }

        // Every odd amount needs at least one odd piece (€5 or €1)…
        if (oddNeeds > oddPieces)
        {
            return false;
        }

        // …and that piece can't be bigger than the amount: an odd amount under €5 needs a €1 coin.
        for (int m = from; m < k; m++)
        {
            if ((denoms[m] & 1) == 0)
            {
                continue;
            }

            int t = denoms[m];
            long needsBelow = 0;
            for (int i = 0; i < need.Count; i++)
            {
                if ((need[i] & 1) == 1 && need[i] < t)
                {
                    needsBelow++;
                }
            }

            long piecesBelow = 0;
            for (int q = from; q < k; q++)
            {
                if ((denoms[q] & 1) == 1 && denoms[q] < t)
                {
                    piecesBelow += pool[q];
                }
            }

            if (needsBelow > piecesBelow)
            {
                return false;
            }
        }

        // If every remaining piece of value e or more is a multiple of e, the part of each amount that
        // isn't a multiple of e (amount mod e) must come from pieces smaller than e.
        for (int m = from; m < k - 1; m++)
        {
            if (!AllMultiplesOf(denoms, from, m))
            {
                continue;
            }

            int e = denoms[m];
            long residues = 0;
            for (int i = 0; i < need.Count; i++)
            {
                residues += need[i] % e;
            }

            if (residues > suffix[m + 1])
            {
                return false;
            }
        }

        if (!TwosAndOnesCoverFives(need, pool, denoms, from))
        {
            return false;
        }

        int last = denoms[k - 1];
        if (from == k - 1)
        {
            long pieces = 0;
            for (int i = 0; i < need.Count; i++)
            {
                if (need[i] % last != 0)
                {
                    return false;
                }

                pieces += need[i] / last;
            }

            return pieces <= pool[k - 1];
        }

        // Exact test when only two denominations are left and the smaller is €1 (e.g. €2 and €1):
        // use as many of the larger as fit, and the €1 coins must cover the rest.
        if (from == k - 2 && last == 1)
        {
            int d = denoms[k - 2];
            long fit = 0;
            for (int i = 0; i < need.Count; i++)
            {
                fit += need[i] / d;
            }

            long larger = Math.Min(fit, pool[k - 2]);
            return totalNeed - larger * d <= pool[k - 1];
        }

        return true;
    }

    // Smallest (€1 coins, €2 coins) combinations whose value has each remainder mod 5.
    private static readonly (int Ones, int Twos)[][] FiveRemainderOptions =
    [
        [(0, 0)],
        [(1, 0), (0, 3)],
        [(0, 1), (2, 0)],
        [(1, 1), (3, 0), (0, 4)],
        [(0, 2), (2, 1), (4, 0)],
    ];

    /// <summary>
    /// When every other remaining piece is a multiple of €5, the part of each amount that isn't a multiple
    /// of €5 can only come from €2 and €1 coins, in particular combinations (€1 short of a multiple of €5
    /// needs one €1 coin or three €2 coins, and so on). Checks the coins can cover everyone at once.
    /// </summary>
    private static bool TwosAndOnesCoverFives(IReadOnlyList<int> need, IReadOnlyList<int> pool, IReadOnlyList<int> denoms, int from)
    {
        int twos = 0;
        int ones = 0;
        for (int m = from; m < denoms.Count; m++)
        {
            switch (denoms[m])
            {
                case 2:
                    twos = pool[m];
                    break;
                case 1:
                    ones = pool[m];
                    break;
                case var d when d % 5 != 0:
                    return true; // a different coin system: this check doesn't apply
            }
        }

        int maxOnes = Math.Min(ones, 4 * need.Count);
        const int Impossible = int.MaxValue;
        var fewestTwos = new int[maxOnes + 1];
        Array.Fill(fewestTwos, Impossible);
        fewestTwos[0] = 0;
        var next = new int[maxOnes + 1];
        for (int i = 0; i < need.Count; i++)
        {
            int remainder = need[i] % 5;
            if (remainder == 0)
            {
                continue;
            }

            Array.Fill(next, Impossible);
            bool any = false;
            foreach (var (o, t) in FiveRemainderOptions[remainder])
            {
                if (o + 2 * t > need[i])
                {
                    continue;
                }

                for (int used = 0; used + o <= maxOnes; used++)
                {
                    if (fewestTwos[used] != Impossible && fewestTwos[used] + t < next[used + o])
                    {
                        next[used + o] = fewestTwos[used] + t;
                        any = true;
                    }
                }
            }

            if (!any)
            {
                return false;
            }

            (fewestTwos, next) = (next, fewestTwos);
        }

        foreach (int t in fewestTwos)
        {
            if (t <= twos)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// For each level j, which amounts from 0 to <paramref name="maxAmount"/> one person could be paid
    /// exactly using only denominations at index j and smaller (ignoring everyone else).
    /// reach[k] contains only 0.
    /// </summary>
    public static bool[][] Reachable(IReadOnlyList<int> pool, IReadOnlyList<int> denoms, int maxAmount)
    {
        int k = denoms.Count;
        maxAmount = Math.Max(0, maxAmount);
        var reach = new bool[k + 1][];
        reach[k] = new bool[maxAmount + 1];
        reach[k][0] = true;
        var used = new int[maxAmount + 1];
        for (int j = k - 1; j >= 0; j--)
        {
            var below = reach[j + 1];
            var here = new bool[maxAmount + 1];
            int d = denoms[j];
            int limit = pool[j];
            for (int x = 0; x <= maxAmount; x++)
            {
                if (below[x])
                {
                    here[x] = true;
                    used[x] = 0;
                }
                else if (x >= d && here[x - d] && used[x - d] < limit)
                {
                    here[x] = true;
                    used[x] = used[x - d] + 1;
                }
            }

            reach[j] = here;
        }

        return reach;
    }

    /// <summary>True when every amount in <paramref name="need"/> is in <paramref name="reach"/>.</summary>
    public static bool EachReachable(IReadOnlyList<int> need, bool[] reach)
    {
        for (int i = 0; i < need.Count; i++)
        {
            if (need[i] >= reach.Length || !reach[need[i]])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Are the denominations from index <paramref name="from"/> to <paramref name="to"/> all multiples of denoms[to]?</summary>
    public static bool AllMultiplesOf(IReadOnlyList<int> denoms, int from, int to)
    {
        int e = denoms[to];
        for (int q = from; q <= to; q++)
        {
            if (denoms[q] % e != 0)
            {
                return false;
            }
        }

        return true;
    }
}
