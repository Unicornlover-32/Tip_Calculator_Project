using TipCalculator.Core;
using static TipCalculator.Tests.WorkedExampleTests;

namespace TipCalculator.Tests;

public class CalculatorTests
{
    [Theory]
    [InlineData("51.20", "50")]
    [InlineData("52.50", "55")] // halfway rounds up
    [InlineData("53.80", "55")]
    [InlineData("129.78", "130")]
    [InlineData("138.67", "140")]
    [InlineData("52.40", "50")]
    public void Gm_amount_rounds_to_the_nearest_5_euro_as_in_section_6_3(string topChef, string expected)
    {
        Assert.Equal(decimal.Parse(expected), Money.RoundToStep(decimal.Parse(topChef), 5m, GmRounding.Nearest));
    }

    [Theory]
    [InlineData("51.20", GmRounding.Up, "55")]
    [InlineData("50.00", GmRounding.Up, "50")]
    [InlineData("54.99", GmRounding.Down, "50")]
    public void Gm_amount_can_always_round_up_or_down(string topChef, GmRounding mode, string expected)
    {
        Assert.Equal(decimal.Parse(expected), Money.RoundToStep(decimal.Parse(topChef), 5m, mode));
    }

    [Fact]
    public void Gm_rounding_rule_is_applied_in_the_calculation()
    {
        var input = ExampleInput();
        input = Copy(input, rules: input.Rules with { GmRounding = GmRounding.Down });

        var result = TipShareCalculator.Calculate(input).Result!;

        Assert.Equal(135.00m, result.GmAmount); // €138.67 rounded down
        Assert.True(result.Balances);
    }

    [Fact]
    public void Static_amounts_greater_than_the_total_block_the_calculation()
    {
        var input = Copy(ExampleInput(), fixedAmounts: [new FixedAmountEntry(AdminId, "Office admin", 5000m)]);

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.Contains("more than the total tips"));
    }

    [Fact]
    public void No_chef_hours_gives_a_clear_message()
    {
        var input = Copy(ExampleInput(), chefs: [new HoursEntry(ChefAId, "Chef A", 0m)]);

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.StartsWith("Please enter hours for at least one chef"));
    }

    [Fact]
    public void No_floor_hours_gives_a_clear_message()
    {
        var input = Copy(ExampleInput(), floor: []);

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.StartsWith("Please enter hours for at least one floor staff member"));
    }

    [Fact]
    public void Gm_amount_larger_than_the_floor_pool_is_blocked()
    {
        var input = Copy(ExampleInput(), gm: new GeneralManagerEntry(GmId, "General Manager", GmMode.Manual, 9999m));

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.Contains("more than the floor pool"));
    }

    [Fact]
    public void Empty_cash_count_is_blocked()
    {
        var input = Copy(ExampleInput(), cash: new CashCount());

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.Contains("cash count"));
    }

    [Fact]
    public void No_chefs_period_gives_the_whole_remainder_to_the_floor_with_a_manual_gm_amount()
    {
        var input = Copy(ExampleInput(), chefs: [], noChefs: true,
            gm: new GeneralManagerEntry(GmId, "General Manager", GmMode.Manual, 150m));

        var outcome = TipShareCalculator.Calculate(input);

        Assert.True(outcome.Succeeded, string.Join("; ", outcome.Errors));
        var r = outcome.Result!;
        Assert.Equal(3120m, r.FloorPool);
        Assert.Equal(0m, r.ChefPool);
        Assert.Equal(150m, r.GmAmount);
        Assert.Equal(2970m, r.FloorPoolForStaff);
        Assert.True(r.Balances);
    }

    [Fact]
    public void No_chefs_period_with_an_automatic_gm_asks_for_an_amount()
    {
        var input = Copy(ExampleInput(), chefs: [], noChefs: true);

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.Contains("can't be based on the top chef"));
    }

    [Fact]
    public void Gm_can_be_left_out_for_a_period()
    {
        var input = Copy(ExampleInput(), gm: new GeneralManagerEntry(GmId, "General Manager", GmMode.None));

        var r = TipShareCalculator.Calculate(input).Result!;

        Assert.Equal(0m, r.GmAmount);
        Assert.Equal(2808m, r.FloorPoolForStaff);
        Assert.DoesNotContain(r.Lines, l => l.IsGeneralManager);
        Assert.True(r.Balances);
    }

    [Fact]
    public void Staff_with_zero_hours_receive_nothing_and_are_left_off_the_sheet()
    {
        var input = Copy(ExampleInput(), floor: [.. ExampleInput().FloorStaff, new HoursEntry(99, "Niamh", 0m)]);

        var r = TipShareCalculator.Calculate(input).Result!;

        Assert.DoesNotContain(r.Lines, l => l.StaffId == 99);
        Assert.Equal(889.33m, r.Lines.Single(l => l.StaffId == MaryId && l.Section == StaffSection.Floor).Amount);
    }

    [Fact]
    public void Decimal_hours_are_supported()
    {
        var input = Copy(ExampleInput(), floor: [new HoursEntry(MaryId, "Mary", 37.5m), new HoursEntry(SeanId, "Sean", 12.25m)]);

        var r = TipShareCalculator.Calculate(input).Result!;

        Assert.Equal(49.75m, r.TotalFloorHours);
        Assert.True(r.Balances);
    }

    [Fact]
    public void Floor_share_percentage_can_be_changed()
    {
        var input = ExampleInput();
        input = Copy(input, rules: input.Rules with { FloorSharePercent = 85m });

        var r = TipShareCalculator.Calculate(input).Result!;

        Assert.Equal(2652.00m, r.FloorPool);
        Assert.Equal(468.00m, r.ChefPool);
        Assert.True(r.Balances);
    }

    [Fact]
    public void A_person_cannot_have_hours_in_two_sections()
    {
        var input = Copy(ExampleInput(), chefs: [.. ExampleInput().Chefs, new HoursEntry(MaryId, "Mary", 10m)]);

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.Contains("Mary"));
    }

    [Fact]
    public void Negative_hours_are_not_allowed()
    {
        var input = Copy(ExampleInput(), floor: [new HoursEntry(MaryId, "Mary", -1m)]);

        var outcome = TipShareCalculator.Calculate(input);

        Assert.False(outcome.Succeeded);
        Assert.Contains(outcome.Errors, e => e.Contains("negative"));
    }

    [Fact]
    public void Cents_are_shared_so_every_sheet_balances_exactly()
    {
        var random = new Random(1234);
        for (int run = 0; run < 2000; run++)
        {
            var cash = CashCount.FromQuantities(
                random.Next(0, 60), random.Next(0, 60), random.Next(0, 60), random.Next(0, 60), random.Next(0, 60), random.Next(1, 60));
            var floor = Enumerable.Range(0, random.Next(1, 12))
                .Select(i => new HoursEntry(100 + i, $"F{i}", random.Next(1, 4000) / 20m)).ToList();
            var chefs = Enumerable.Range(0, random.Next(1, 6))
                .Select(i => new HoursEntry(200 + i, $"C{i}", random.Next(1, 4000) / 20m)).ToList();
            var fixedAmounts = Enumerable.Range(0, random.Next(0, 3))
                .Select(i => new FixedAmountEntry(300 + i, $"S{i}", random.Next(0, 3000) / 100m)).ToList();
            var input = new TipSheetInput
            {
                Cash = cash,
                FloorStaff = floor,
                Chefs = chefs,
                FixedAmounts = fixedAmounts,
                GeneralManager = new GeneralManagerEntry(1, "GM", GmMode.Automatic),
                Rules = new CalculationRules { FloorSharePercent = random.Next(50, 100) },
            };

            var outcome = TipShareCalculator.Calculate(input);
            if (!outcome.Succeeded)
            {
                continue; // e.g. GM larger than a tiny floor pool
            }

            var r = outcome.Result!;
            Assert.True(r.Balances, $"Run {run}: paid {r.PaidTotal} of {r.Total}");
            Assert.All(r.Lines, l => Assert.Equal(Money.RoundCents(l.Amount), l.Amount));
        }
    }

    [Fact]
    public void Split_by_weights_always_adds_up()
    {
        var parts = Money.SplitByWeights(100m, [1m, 1m, 1m]);

        Assert.Equal(100m, parts.Sum());
        Assert.Equal([33.34m, 33.33m, 33.33m], parts);
    }

    private static TipSheetInput Copy(
        TipSheetInput source,
        CashCount? cash = null,
        List<FixedAmountEntry>? fixedAmounts = null,
        List<HoursEntry>? floor = null,
        List<HoursEntry>? chefs = null,
        GeneralManagerEntry? gm = null,
        bool? noChefs = null,
        CalculationRules? rules = null) => new()
        {
            Cash = cash ?? source.Cash,
            FixedAmounts = fixedAmounts ?? source.FixedAmounts,
            FloorStaff = floor ?? source.FloorStaff,
            Chefs = chefs ?? source.Chefs,
            GeneralManager = gm ?? source.GeneralManager,
            NoChefsThisPeriod = noChefs ?? source.NoChefsThisPeriod,
            Rules = rules ?? source.Rules,
            PayoutRounding = source.PayoutRounding,
        };
}
