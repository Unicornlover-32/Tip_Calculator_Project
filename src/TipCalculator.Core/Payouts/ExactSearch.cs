namespace TipCalculator.Core.Payouts;

/// <summary>
/// An exact search for a way to pay every target amount from a pool of notes and coins.
/// Used to repair envelopes the fair share couldn't complete: either for two envelopes at a time
/// ("swapping pieces between two envelopes", brief section 5.9) or, as a last resort, for everyone.
/// </summary>
/// <remarks>
/// Works through the denominations largest first and, for each person, tries the count closest to a
/// preferred allocation first (the fair share), so the answer it finds stays as close to fair as possible.
/// Dead ends are pruned with <see cref="Feasibility"/> checks and remembered. A node budget stops it
/// running for too long on huge or impossible inputs.
/// </remarks>
internal sealed class ExactSearch
{
    private const int MaxRememberedStates = 250_000;

    private readonly int[] _denoms;
    private readonly int[] _pool;
    private readonly int _m;
    private readonly int _k;
    private readonly int[] _remaining;
    private readonly int[][] _chosen;
    private readonly int[][]? _preferred;
    private readonly bool[][] _reach;
    private readonly HashSet<StateKey> _deadEnds = [];
    private long _budget;

    private ExactSearch(int[] targets, int[] pool, int[] denoms, int[][]? preferred, long budget)
    {
        _denoms = denoms;
        _pool = pool;
        _m = targets.Length;
        _k = denoms.Length;
        _remaining = targets;
        _chosen = Enumerable.Range(0, _m).Select(_ => new int[_k]).ToArray();
        _preferred = preferred;
        _budget = budget;
        _reach = Feasibility.Reachable(pool, denoms, targets.Length == 0 ? 0 : targets.Max());
    }

    /// <summary>True if the search gave up because it ran out of budget (so "not found" isn't proof).</summary>
    public bool Aborted { get; private set; }

    /// <summary>
    /// Finds counts[person][denomination] so that each person's pieces add up to their target and no
    /// denomination is used more than <paramref name="pool"/> allows. Returns null if none was found.
    /// </summary>
    public static int[][]? Solve(
        IReadOnlyList<int> targets,
        IReadOnlyList<int> pool,
        IReadOnlyList<int> denoms,
        int[][]? preferred,
        long budget,
        out bool aborted,
        out long nodesUsed)
    {
        var search = new ExactSearch([.. targets], [.. pool], [.. denoms], preferred, budget);
        bool found = search.Level(0);
        aborted = search.Aborted;
        nodesUsed = budget - Math.Max(0, search._budget);
        return found ? search._chosen.Select(c => c.ToArray()).ToArray() : null;
    }

    private bool Level(int j)
    {
        if (AllPaid())
        {
            for (int p = 0; p < _m; p++)
            {
                for (int q = j; q < _k; q++)
                {
                    _chosen[p][q] = 0;
                }
            }

            return true;
        }

        if (j >= _k ||
            !Feasibility.EachReachable(_remaining, _reach[j]) ||
            !Feasibility.NecessaryOk(_remaining, _pool, _denoms, j))
        {
            return false;
        }

        var key = new StateKey(j, _remaining);
        if (_deadEnds.Contains(key))
        {
            return false;
        }

        bool found = Person(j, 0, _pool[j]);
        if (!found && !Aborted && _deadEnds.Count < MaxRememberedStates)
        {
            _deadEnds.Add(key);
        }

        return found;
    }

    private bool Person(int j, int p, int available)
    {
        if (p == _m)
        {
            return Level(j + 1);
        }

        int d = _denoms[j];
        int need = _remaining[p];

        if (j == _k - 1)
        {
            // Smallest denomination: the count is forced.
            if (need % d != 0 || need / d > available)
            {
                return false;
            }

            int forced = need / d;
            _chosen[p][j] = forced;
            _remaining[p] = 0;
            if (Person(j, p + 1, available - forced))
            {
                return true;
            }

            _remaining[p] = need;
            _chosen[p][j] = 0;
            return false;
        }

        int max = Math.Min(need / d, available);
        int start = _preferred is null ? max : Math.Clamp(_preferred[p][j], 0, max);
        int span = Math.Max(start, max - start);

        // Try the preferred count first, then step away from it: start, start−1, start+1, start−2, …
        for (int offset = 0; offset <= span; offset++)
        {
            for (int side = 0; side < 2; side++)
            {
                if (offset == 0 && side == 1)
                {
                    break;
                }

                int count = side == 0 ? start - offset : start + offset;
                if (count < 0 || count > max)
                {
                    continue;
                }

                if (--_budget < 0)
                {
                    Aborted = true;
                    return false;
                }

                int rest = need - count * d;
                if (!PersonCanFinish(rest, j + 1))
                {
                    continue;
                }

                _chosen[p][j] = count;
                _remaining[p] = rest;
                if (Person(j, p + 1, available - count))
                {
                    return true;
                }

                _remaining[p] = need;
                _chosen[p][j] = 0;
                if (Aborted)
                {
                    return false;
                }
            }
        }

        return false;
    }

    /// <summary>Could this person's remaining amount be paid from the smaller pieces at all (ignoring everyone else)?</summary>
    private bool PersonCanFinish(int rest, int from) => rest < _reach[from].Length && _reach[from][rest];

    private bool AllPaid()
    {
        foreach (int r in _remaining)
        {
            if (r != 0)
            {
                return false;
            }
        }

        return true;
    }

    private readonly struct StateKey : IEquatable<StateKey>
    {
        private readonly int _level;
        private readonly int[] _remaining;
        private readonly int _hash;

        public StateKey(int level, int[] remaining)
        {
            _level = level;
            _remaining = (int[])remaining.Clone();
            var hash = new HashCode();
            hash.Add(level);
            foreach (int r in _remaining)
            {
                hash.Add(r);
            }

            _hash = hash.ToHashCode();
        }

        public bool Equals(StateKey other) =>
            _level == other._level && _remaining.AsSpan().SequenceEqual(other._remaining);

        public override bool Equals(object? obj) => obj is StateKey other && Equals(other);

        public override int GetHashCode() => _hash;
    }
}
