using System.Globalization;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using static TipCalculator.Tests.WorkedExampleTests;

namespace TipCalculator.Tests;

/// <summary>The default payout rounding: chefs rounded up to the next whole euro, floor staff (and the GM) rounded down.</summary>
public class PayoutRoundingTests
{
    [Theory]
    [InlineData("69.33", StaffSection.Chef, 70)]
    [InlineData("69.50", StaffSection.Chef, 70)]
    [InlineData("69.99", StaffSection.Chef, 70)]
    [InlineData("0.01", StaffSection.Chef, 1)]
    [InlineData("104.00", StaffSection.Chef, 104)] // already whole: nothing to round
    [InlineData("592.89", StaffSection.Floor, 592)]
    [InlineData("711.50", StaffSection.Floor, 711)]
    [InlineData("474.01", StaffSection.Floor, 474)]
    [InlineData("140.00", StaffSection.Floor, 140)]
    [InlineData("30.49", StaffSection.Static, 30)]
    [InlineData("30.50", StaffSection.Static, 31)]
    public void Chefs_round_up_floor_rounds_down_and_static_goes_to_the_nearest_euro(string exact, StaffSection section, int expected)
    {
        int[] rounded = PayoutPlanner.RoundPayouts(
            [decimal.Parse(exact, CultureInfo.InvariantCulture)], 10_000, PayoutRoundingMode.ChefsUpFloorDown, [section]);

        Assert.Equal([expected], rounded);
    }

    [Fact]
    public void A_persons_rounding_follows_their_hours_section()
    {
        Assert.Equal(StaffSection.Chef, PayoutPlanner.RoundingSection([new(StaffSection.Chef, false, 69.33m), new(StaffSection.Static, false, 20m)]));
        Assert.Equal(StaffSection.Floor, PayoutPlanner.RoundingSection([new(StaffSection.Floor, true, 52.50m)]));
        Assert.Equal(StaffSection.Floor, PayoutPlanner.RoundingSection([new(StaffSection.Floor, false, 889.33m), new(StaffSection.Static, false, 50m)]));
        Assert.Equal(StaffSection.Static, PayoutPlanner.RoundingSection([new(StaffSection.Static, false, 30m)]));
    }

    [Fact]
    public void Worked_example_with_chefs_up_and_floor_down()
    {
        var input = ExampleInput(PayoutRoundingMode.ChefsUpFloorDown);
        var result = TipShareCalculator.Calculate(input).Result!;

        var breakdown = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.ChefsUpFloorDown);

        (string Name, int Payout)[] expected =
        [
            ("Mary", 939),            // €889.33 floor + €50.00 static → down
            ("Sean", 711),            // €711.47 → down
            ("Aoife", 592),           // €592.89 → down (€593 with nearest-euro rounding)
            ("Luke", 474),            // €474.31 → down
            ("General Manager", 140), // €140.00, floor
            ("Chef A", 139),          // €138.67 → up
            ("Chef B", 104),          // €104.00, already whole
            ("Chef C", 70),           // €69.33 → up (€69 with nearest-euro rounding)
            ("Office admin", 30),     // static
        ];
        Assert.Equal(expected.OrderBy(e => e.Name), breakdown.Envelopes.Select(e => (e.Name, e.Payout)).OrderBy(e => e.Name));
        Assert.Equal(PayoutRoundingMode.ChefsUpFloorDown, breakdown.Rounding);
        Assert.Equal(3199, breakdown.PayoutTotal);
        Assert.Equal(1, breakdown.LeftOverTotal);
        Assert.True(breakdown.AllExact);
        Assert.DoesNotContain(breakdown.Notes, n => n.Contains("round every chef up") || n.Contains("shared out"));
        Assert.All(breakdown.Envelopes, e => Assert.Equal(e.Payout, e.PackedValue));
    }

    [Fact]
    public void Every_chef_gets_at_least_what_they_earned_and_floor_staff_no_more()
    {
        var input = ExampleInput(PayoutRoundingMode.ChefsUpFloorDown);
        var result = TipShareCalculator.Calculate(input).Result!;

        var breakdown = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.ChefsUpFloorDown);

        foreach (var envelope in breakdown.Envelopes)
        {
            if (PayoutPlanner.RoundingSection(envelope.Parts) == StaffSection.Chef)
            {
                Assert.True(envelope.Payout >= envelope.ExactAmount, $"{envelope.Name}: {envelope.Payout} < {envelope.ExactAmount}");
            }
            else if (PayoutPlanner.RoundingSection(envelope.Parts) == StaffSection.Floor)
            {
                Assert.True(envelope.Payout <= envelope.ExactAmount, $"{envelope.Name}: {envelope.Payout} > {envelope.ExactAmount}");
            }
        }
    }

    [Fact]
    public void When_the_pot_is_too_small_to_round_every_chef_up_the_user_is_told()
    {
        // Floor staff get whole euros (nothing to round down), so rounding three chefs up would need €2 more than the pot.
        var input = new TipSheetInput
        {
            Cash = CashCount.FromQuantities(0, 0, 0, 0, 0, 10),
            FloorStaff = [new(1, "Ann", 10m), new(2, "Bob", 10m)],
            Chefs = [new(3, "Cara", 8m), new(4, "Dan", 8m), new(5, "Eve", 8m)],
            Rules = new CalculationRules { FloorSharePercent = 60m },
        };
        var result = TipShareCalculator.Calculate(input).Result!;
        Assert.Equal([3.00m, 3.00m, 1.34m, 1.33m, 1.33m], result.Lines.Select(l => l.Amount));

        var breakdown = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.ChefsUpFloorDown);

        Assert.Equal(10, breakdown.PayoutTotal);
        Assert.Equal(2, breakdown.Envelopes.Single(e => e.Name == "Cara").Payout);
        Assert.Equal(1, breakdown.Envelopes.Single(e => e.Name == "Dan").Payout);
        Assert.Equal(1, breakdown.Envelopes.Single(e => e.Name == "Eve").Payout);
        Assert.True(breakdown.AllExact);
        string note = Assert.Single(breakdown.Notes, n => n.Contains("round every chef up"));
        Assert.Contains("Dan (€1.33 → €1)", note);
        Assert.Contains("Eve (€1.33 → €1)", note);
        Assert.DoesNotContain("Cara", note);
    }

    [Fact]
    public void Rounding_never_pays_out_more_than_the_pot()
    {
        int[] rounded = PayoutPlanner.RoundPayouts(
            [3.00m, 3.00m, 1.33m, 1.33m, 1.34m], 10, PayoutRoundingMode.ChefsUpFloorDown,
            [StaffSection.Floor, StaffSection.Floor, StaffSection.Chef, StaffSection.Chef, StaffSection.Chef]);

        Assert.Equal(10, rounded.Sum());
        Assert.Equal([3, 3, 1, 1, 2], rounded);
    }

    [Fact]
    public void When_the_leftover_cannot_stay_in_the_pot_chefs_keep_their_rounding_up()
    {
        var result = TipShareCalculator.Calculate(ExampleInput(PayoutRoundingMode.ChefsUpFloorDown)).Result!;
        var noOneEuroCoins = CashCount.FromQuantities(40, 35, 30, 24, 40, 0); // still €3,200, but no €1 coins

        var breakdown = PayoutPlanner.Plan(result, noOneEuroCoins, PayoutRoundingMode.ChefsUpFloorDown);

        Assert.True(breakdown.AllExact);
        Assert.Equal(3200, breakdown.PayoutTotal);
        Assert.Equal(0, breakdown.LeftOverTotal);
        Assert.Equal(593, breakdown.Envelopes.Single(e => e.Name == "Aoife").Payout); // paid furthest below what she earned
        Assert.Equal(711, breakdown.Envelopes.Single(e => e.Name == "Sean").Payout);
        Assert.Equal(70, breakdown.Envelopes.Single(e => e.Name == "Chef C").Payout);
        Assert.Equal(139, breakdown.Envelopes.Single(e => e.Name == "Chef A").Payout);
        Assert.Contains(breakdown.Notes, n => n.Contains("Aoife (+€1)"));
    }

    [Fact]
    public void Random_sheets_round_chefs_up_and_floor_down_within_the_pot()
    {
        var random = new Random(2026);
        int checkedSheets = 0;
        for (int run = 0; run < 400; run++)
        {
            var cash = CashCount.FromQuantities(
                random.Next(0, 40), random.Next(0, 40), random.Next(0, 40), random.Next(0, 40), random.Next(0, 40), random.Next(0, 40));
            var input = new TipSheetInput
            {
                Cash = cash,
                FloorStaff = Enumerable.Range(0, random.Next(1, 10)).Select(i => new HoursEntry(100 + i, $"F{i}", random.Next(1, 4000) / 20m)).ToList(),
                Chefs = Enumerable.Range(0, random.Next(1, 6)).Select(i => new HoursEntry(200 + i, $"C{i}", random.Next(1, 4000) / 20m)).ToList(),
                FixedAmounts = Enumerable.Range(0, random.Next(0, 3)).Select(i => new FixedAmountEntry(300 + i, $"S{i}", random.Next(0, 3000) / 100m)).ToList(),
                GeneralManager = new GeneralManagerEntry(1, "GM", GmMode.Automatic),
                PayoutRounding = PayoutRoundingMode.ChefsUpFloorDown,
            };
            var outcome = TipShareCalculator.Calculate(input);
            if (!outcome.Succeeded)
            {
                continue;
            }

            var breakdown = PayoutPlanner.Plan(outcome.Result!, cash, PayoutRoundingMode.ChefsUpFloorDown);
            bool sharedOut = breakdown.Notes.Any(n => n.Contains("shared out instead"));
            bool chefsCapped = breakdown.Notes.Any(n => n.Contains("round every chef up"));
            Assert.True(breakdown.PayoutTotal <= cash.Total, $"Run {run}: pays {breakdown.PayoutTotal} of {cash.Total}");
            foreach (var e in breakdown.Envelopes)
            {
                switch (PayoutPlanner.RoundingSection(e.Parts))
                {
                    case StaffSection.Chef:
                        Assert.True(e.Payout >= Math.Floor(e.ExactAmount), $"Run {run}: {e.Name}");
                        Assert.True(chefsCapped || e.Payout >= e.ExactAmount, $"Run {run}: {e.Name} {e.Payout} < {e.ExactAmount}");
                        break;
                    case StaffSection.Floor:
                        Assert.True(sharedOut || e.Payout <= e.ExactAmount, $"Run {run}: {e.Name} {e.Payout} > {e.ExactAmount}");
                        Assert.True(e.Payout <= Math.Floor(e.ExactAmount) + 1, $"Run {run}: {e.Name}");
                        break;
                }
            }

            checkedSheets++;
        }

        Assert.True(checkedSheets > 300, $"Only {checkedSheets} random sheets could be worked out");
    }
}
