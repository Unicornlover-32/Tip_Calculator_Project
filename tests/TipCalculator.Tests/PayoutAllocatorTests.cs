using System.Diagnostics;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using Xunit.Abstractions;

namespace TipCalculator.Tests;

public class PayoutAllocatorTests(ITestOutputHelper output)
{
    private static readonly int[] Euro = [50, 20, 10, 5, 2, 1];

    [Fact]
    public void Holds_back_a_note_when_taking_it_would_leave_an_amount_the_coins_cannot_finish()
    {
        // €6 from one €5 and three €2: taking the €5 would leave €1 with no €1 coins.
        var result = PayoutAllocator.Allocate([6], Euro, [0, 0, 0, 1, 3, 0]);

        AssertValid(result, [6], Euro, [0, 0, 0, 1, 3, 0]);
        Assert.True(result.IsComplete);
        Assert.Equal([0, 0, 0, 0, 3, 0], result.Counts[0]);
    }

    [Fact]
    public void Gives_a_large_note_to_the_person_who_can_use_it()
    {
        // €60 and €50 from one €50 and three €20: the €50 must go to the €50 person.
        int[] pot = [1, 3, 0, 0, 0, 0];

        var result = PayoutAllocator.Allocate([60, 50], Euro, pot);

        AssertValid(result, [60, 50], Euro, pot);
        Assert.True(result.IsComplete);
        Assert.Equal([0, 3, 0, 0, 0, 0], result.Counts[0]);
        Assert.Equal([1, 0, 0, 0, 0, 0], result.Counts[1]);
    }

    [Fact]
    public void Odd_amounts_with_no_odd_coins_are_reported_not_hidden()
    {
        int[] pot = [0, 0, 0, 0, 5, 0];

        var result = PayoutAllocator.Allocate([3, 4], Euro, pot);

        AssertValid(result, [3, 4], Euro, pot);
        Assert.False(result.IsComplete);
        Assert.Equal(AllocationMethod.Incomplete, result.Method);
        Assert.True(result.Shortfalls[0] > 0);
        Assert.Contains(result.Notes, n => n.Contains("A payout of €3 can't be made"));
        Assert.Contains(result.Notes, n => n.Contains("short by €"));
        Assert.True(result.Notes.Count <= 3, "The explanation should stay short.");
    }

    [Fact]
    public void Never_uses_more_of_a_denomination_than_was_counted_and_every_finished_envelope_is_exact()
    {
        var random = new Random(42);
        var methods = new Dictionary<AllocationMethod, int>();
        double slowestMs = 0;
        for (int run = 0; run < 3000; run++)
        {
            int[] pot = Euro.Select(_ => random.Next(0, 25)).ToArray();
            int potValue = pot.Select((c, j) => c * Euro[j]).Sum();
            int people = random.Next(1, 12);
            int[] payouts = RandomSplit(random, (int)(potValue * random.NextDouble()), people);

            var watch = Stopwatch.StartNew();
            var result = PayoutAllocator.Allocate(payouts, Euro, pot);
            slowestMs = Math.Max(slowestMs, watch.Elapsed.TotalMilliseconds);

            AssertValid(result, payouts, Euro, pot);
            methods[result.Method] = methods.GetValueOrDefault(result.Method) + 1;
        }

        foreach (var (method, count) in methods.OrderBy(m => m.Key))
        {
            output.WriteLine($"{method}: {count}");
        }

        // The app must never appear to freeze, even for awkward or impossible pots.
        output.WriteLine($"Slowest: {slowestMs:F1} ms");
        Assert.True(slowestMs < 1000, $"Slowest allocation took {slowestMs:F0} ms");
    }

    [Fact]
    public void Finds_an_exact_payout_whenever_one_exists_on_small_pots()
    {
        var random = new Random(7);
        int checkedFeasible = 0;
        var methods = new Dictionary<AllocationMethod, int>();
        for (int run = 0; run < 4000; run++)
        {
            int[] pot = Euro.Select(_ => random.Next(0, 4)).ToArray();
            int potValue = pot.Select((c, j) => c * Euro[j]).Sum();
            int people = random.Next(1, 5);
            int[] payouts = RandomSplit(random, (int)(potValue * (0.5 + random.NextDouble() / 2)), people);

            var result = PayoutAllocator.Allocate(payouts, Euro, pot);
            AssertValid(result, payouts, Euro, pot);
            methods[result.Method] = methods.GetValueOrDefault(result.Method) + 1;

            if (BruteForceFeasible(payouts, Euro, pot))
            {
                checkedFeasible++;
                Assert.True(result.IsComplete,
                    $"Run {run}: payouts [{string.Join(", ", payouts)}] pot [{string.Join(", ", pot)}] is payable but was not paid exactly.");
            }
            else
            {
                Assert.False(result.IsComplete);
            }
        }

        output.WriteLine($"Payable cases checked: {checkedFeasible}");
        foreach (var (method, count) in methods.OrderBy(m => m.Key))
        {
            output.WriteLine($"{method}: {count}");
        }

        Assert.True(checkedFeasible > 1000);
    }

    [Fact]
    public void Repairs_envelopes_by_swapping_pieces_between_two_envelopes()
    {
        // Found by the random test below: the fair share leaves one envelope unfinished,
        // and swapping pieces between two envelopes fixes it.
        var (payouts, pot) = FindCase(AllocationMethod.FairShareWithSwaps);

        var result = PayoutAllocator.Allocate(payouts, Euro, pot);

        AssertValid(result, payouts, Euro, pot);
        Assert.True(result.IsComplete);
        Assert.Equal(AllocationMethod.FairShareWithSwaps, result.Method);
        Assert.Contains(result.Notes, n => n.Contains("swapped"));
    }

    [Fact]
    public void A_large_restaurant_is_shared_out_quickly()
    {
        var random = new Random(99);
        int[] pot = [120, 150, 160, 140, 120, 160];
        int potValue = pot.Select((c, j) => c * Euro[j]).Sum();
        int[] payouts = RandomSplit(random, potValue - 3, 40);

        var watch = Stopwatch.StartNew();
        var result = PayoutAllocator.Allocate(payouts, Euro, pot);
        watch.Stop();

        AssertValid(result, payouts, Euro, pot);
        Assert.True(result.IsComplete);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"Took {watch.ElapsedMilliseconds} ms");
        output.WriteLine($"40 people: {result.Method} in {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Fair_share_gives_bigger_earners_proportionally_more_of_each_denomination()
    {
        int[] pot = [40, 35, 30, 24, 20, 40];

        var result = PayoutAllocator.Allocate([1000, 500], Euro, pot);

        Assert.True(result.IsComplete);
        Assert.True(result.Counts[0][0] >= result.Counts[1][0] * 2 - 1);
    }

    [Fact]
    public void Rounding_never_pays_out_more_than_the_pot()
    {
        // Every amount ends in .50, so rounding all of them up would need €3 more than the pot holds.
        decimal[] exact = [10.5m, 10.5m, 10.5m, 10.5m, 10.5m, 10.5m];

        int[] rounded = PayoutPlanner.RoundPayouts(exact, 63, PayoutRoundingMode.NearestEuro);

        Assert.Equal(63, rounded.Sum());
        Assert.All(rounded, r => Assert.InRange(r, 10, 11));
    }

    /// <summary>Checks an allocation never over-allocates and that its bookkeeping adds up.</summary>
    internal static void AssertValid(AllocationResult result, int[] payouts, int[] denoms, int[] pot)
    {
        int k = denoms.Length;
        var used = new int[k];
        for (int i = 0; i < payouts.Length; i++)
        {
            int value = 0;
            for (int j = 0; j < k; j++)
            {
                Assert.True(result.Counts[i][j] >= 0);
                value += result.Counts[i][j] * denoms[j];
                used[j] += result.Counts[i][j];
            }

            Assert.True(result.Shortfalls[i] >= 0);
            Assert.Equal(payouts[i], value + result.Shortfalls[i]);
        }

        for (int j = 0; j < k; j++)
        {
            Assert.True(used[j] <= pot[j], $"Used {used[j]} × €{denoms[j]} but only {pot[j]} in the pot.");
            Assert.Equal(pot[j] - used[j], result.PotLeft[j]);
        }

        Assert.Equal(result.IsComplete, result.Method != AllocationMethod.Incomplete);
    }

    private static int[] RandomSplit(Random random, int total, int people)
    {
        if (people == 1)
        {
            return [total];
        }

        var cuts = Enumerable.Range(0, people - 1).Select(_ => random.Next(0, total + 1)).Order().ToList();
        var parts = new int[people];
        int previous = 0;
        for (int i = 0; i < people - 1; i++)
        {
            parts[i] = cuts[i] - previous;
            previous = cuts[i];
        }

        parts[^1] = total - previous;
        return parts;
    }

    private static (int[] Payouts, int[] Pot) FindCase(AllocationMethod wanted)
    {
        var random = new Random(2024);
        for (int run = 0; run < 200_000; run++)
        {
            int[] pot = Euro.Select(_ => random.Next(0, 5)).ToArray();
            int potValue = pot.Select((c, j) => c * Euro[j]).Sum();
            int[] payouts = RandomSplit(random, (int)(potValue * (0.6 + random.NextDouble() * 0.4)), random.Next(2, 6));
            if (PayoutAllocator.Allocate(payouts, Euro, pot).Method == wanted)
            {
                return (payouts, pot);
            }
        }

        throw new InvalidOperationException($"No {wanted} case found.");
    }

    /// <summary>Exhaustive check: can every payout be made exactly from the pot?</summary>
    internal static bool BruteForceFeasible(int[] payouts, int[] denoms, int[] pot)
    {
        var memo = new Dictionary<string, bool>();
        var p = (int[])pot.Clone();
        return Person(0);

        bool Person(int i)
        {
            if (i == payouts.Length)
            {
                return true;
            }

            string key = i + ":" + string.Join(",", p);
            if (memo.TryGetValue(key, out bool known))
            {
                return known;
            }

            bool ok = Combination(i, payouts[i], 0);
            memo[key] = ok;
            return ok;
        }

        bool Combination(int i, int amount, int j)
        {
            if (amount == 0)
            {
                return Person(i + 1);
            }

            if (j == denoms.Length)
            {
                return false;
            }

            for (int c = Math.Min(p[j], amount / denoms[j]); c >= 0; c--)
            {
                p[j] -= c;
                bool ok = Combination(i, amount - c * denoms[j], j + 1);
                p[j] += c;
                if (ok)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
