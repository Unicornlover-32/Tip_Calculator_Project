using TipCalculator.Core;
using TipCalculator.Core.Payouts;

namespace TipCalculator.Tests;

/// <summary>The worked examples in brief sections 6.4 and 5.9 must be reproduced exactly (acceptance checklist).</summary>
public class WorkedExampleTests
{
    internal const long GmId = 1, MaryId = 2, SeanId = 3, AoifeId = 4, LukeId = 5, ChefAId = 6, ChefBId = 7, ChefCId = 8, AdminId = 9;

    internal static TipSheetInput ExampleInput(PayoutRoundingMode rounding = PayoutRoundingMode.NearestEuro) => new()
    {
        Cash = CashCount.FromQuantities(40, 35, 30, 24, 20, 40),
        FixedAmounts =
        [
            new FixedAmountEntry(MaryId, "Mary", 50m, "Tip counter"),
            new FixedAmountEntry(AdminId, "Office admin", 30m),
        ],
        FloorStaff =
        [
            new HoursEntry(MaryId, "Mary", 150m),
            new HoursEntry(SeanId, "Sean", 120m),
            new HoursEntry(AoifeId, "Aoife", 100m),
            new HoursEntry(LukeId, "Luke", 80m),
        ],
        Chefs =
        [
            new HoursEntry(ChefAId, "Chef A", 160m),
            new HoursEntry(ChefBId, "Chef B", 120m),
            new HoursEntry(ChefCId, "Chef C", 80m),
        ],
        GeneralManager = new GeneralManagerEntry(GmId, "General Manager", GmMode.Automatic),
        PayoutRounding = rounding,
    };

    private static decimal AmountOf(TipCalculationResult result, long staffId, StaffSection section) =>
        result.Lines.Single(l => l.StaffId == staffId && l.Section == section).Amount;

    [Fact]
    public void Cash_count_total_is_3200()
    {
        var cash = ExampleInput().Cash;
        Assert.Equal(3200, cash.Total);
        Assert.Equal(189, cash.PieceCount);
    }

    [Fact]
    public void Calculation_matches_section_6_4_exactly()
    {
        var outcome = TipShareCalculator.Calculate(ExampleInput());

        Assert.True(outcome.Succeeded, string.Join("; ", outcome.Errors));
        var r = outcome.Result!;

        // Steps 1-3
        Assert.Equal(3200.00m, r.Total);
        Assert.Equal(80.00m, r.StaticTotal);
        Assert.Equal(3120.00m, r.Remaining);
        Assert.Equal(2808.00m, r.FloorPool);
        Assert.Equal(312.00m, r.ChefPool);

        // Step 4: chefs (360 hours, about €0.87 per hour)
        Assert.Equal(360m, r.TotalChefHours);
        Assert.Equal(0.87m, Math.Round(r.ChefHourlyRate, 2));
        Assert.Equal(138.67m, AmountOf(r, ChefAId, StaffSection.Chef));
        Assert.Equal(104.00m, AmountOf(r, ChefBId, StaffSection.Chef));
        Assert.Equal(69.33m, AmountOf(r, ChefCId, StaffSection.Chef));

        // Step 5: GM = top chef €138.67 rounded to €140
        Assert.Equal(138.67m, r.TopChefAmount);
        Assert.Equal(140.00m, r.GmAmount);
        Assert.Equal(140.00m, r.Lines.Single(l => l.IsGeneralManager).Amount);

        // Steps 6-7: floor (450 hours, about €5.93 per hour)
        Assert.Equal(2668.00m, r.FloorPoolForStaff);
        Assert.Equal(450m, r.TotalFloorHours);
        Assert.Equal(5.93m, Math.Round(r.FloorHourlyRate, 2));
        Assert.Equal(889.33m, AmountOf(r, MaryId, StaffSection.Floor));
        Assert.Equal(711.47m, AmountOf(r, SeanId, StaffSection.Floor));
        Assert.Equal(592.89m, AmountOf(r, AoifeId, StaffSection.Floor));
        Assert.Equal(474.31m, AmountOf(r, LukeId, StaffSection.Floor));

        // Static amounts, including Mary's double entry
        Assert.Equal(50.00m, AmountOf(r, MaryId, StaffSection.Static));
        Assert.Equal(30.00m, AmountOf(r, AdminId, StaffSection.Static));

        // Step 8: €80.00 + €312.00 + €140.00 + €2,668.00 = €3,200.00
        Assert.Equal(312.00m, r.ChefTotal);
        Assert.Equal(2668.00m, r.FloorStaffTotal);
        Assert.Equal(3200.00m, r.PaidTotal);
        Assert.True(r.Balances);
        Assert.Empty(outcome.Warnings);
    }

    [Fact]
    public void Payout_breakdown_matches_section_5_9_exactly()
    {
        var input = ExampleInput();
        var result = TipShareCalculator.Calculate(input).Result!;

        var breakdown = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.NearestEuro);

        (string Name, int Payout, int[] Counts, int Pieces)[] expected =
        [
            ("Mary", 939, [12, 10, 8, 7, 6, 12], 55),
            ("Sean", 711, [9, 8, 6, 5, 4, 8], 40),
            ("Aoife", 593, [7, 7, 6, 5, 5, 8], 38),
            ("Luke", 474, [6, 5, 5, 3, 2, 5], 26),
            ("General Manager", 140, [2, 1, 1, 2, 0, 0], 6),
            ("Chef A", 139, [2, 1, 1, 1, 1, 2], 8),
            ("Chef B", 104, [1, 2, 1, 0, 1, 2], 7),
            ("Chef C", 69, [1, 0, 1, 1, 1, 2], 6),
            ("Office admin", 30, [0, 1, 1, 0, 0, 0], 2),
        ];

        Assert.False(breakdown.IsBlocked);
        Assert.Equal(AllocationMethod.FairShare, breakdown.Method);
        Assert.Equal(expected.Length, breakdown.Envelopes.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            var envelope = breakdown.Envelopes[i];
            Assert.Equal(expected[i].Name, envelope.Name);
            Assert.Equal(expected[i].Payout, envelope.Payout);
            Assert.Equal(expected[i].Counts, envelope.Counts);
            Assert.Equal(expected[i].Pieces, envelope.Pieces);
            Assert.True(envelope.IsExact);
            Assert.Equal(envelope.Payout, envelope.PackedValue);
        }

        // Used / In pot / Left over rows
        Assert.Equal([40, 35, 30, 24, 20, 39], breakdown.Used);
        Assert.Equal(3199, breakdown.UsedTotal);
        Assert.Equal(188, breakdown.Used.Sum());
        Assert.Equal([40, 35, 30, 24, 20, 40], breakdown.InPot);
        Assert.Equal(3200, breakdown.PotTotal);
        Assert.Equal(189, breakdown.InPot.Sum());
        Assert.Equal([0, 0, 0, 0, 0, 1], breakdown.LeftOver);
        Assert.Equal(1, breakdown.LeftOverTotal);
        Assert.True(breakdown.AllExact);
    }

    [Fact]
    public void Double_entry_is_combined_into_one_envelope_and_shows_its_parts()
    {
        var input = ExampleInput();
        var result = TipShareCalculator.Calculate(input).Result!;

        var breakdown = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.NearestEuro);

        var mary = breakdown.Envelopes.Single(e => e.StaffId == MaryId);
        Assert.Equal(939.33m, mary.ExactAmount);
        Assert.Equal("Floor €889.33 + Static €50.00", mary.PartsText);
        Assert.Equal("Floor (GM)", breakdown.Envelopes.Single(e => e.StaffId == GmId).PartsText);
        Assert.Equal("Static", breakdown.Envelopes.Single(e => e.StaffId == AdminId).PartsText);
    }

    [Fact]
    public void Envelope_slip_lists_notes_and_coins_like_the_brief()
    {
        var input = ExampleInput();
        var result = TipShareCalculator.Calculate(input).Result!;

        var sean = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.NearestEuro)
            .Envelopes.Single(e => e.StaffId == SeanId);

        Assert.Equal("9 × €50, 8 × €20, 6 × €10, 5 × €5, 4 × €2, 8 × €1", sean.PiecesText);
        Assert.Equal("€711", Display.Euros(sean.Payout));
    }

    [Fact]
    public void Share_every_euro_rounding_hands_out_the_whole_pot()
    {
        var input = ExampleInput(PayoutRoundingMode.ShareEveryEuro);
        var result = TipShareCalculator.Calculate(input).Result!;

        var breakdown = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.ShareEveryEuro);

        Assert.Equal(3200, breakdown.PayoutTotal);
        Assert.Equal(0, breakdown.LeftOverTotal);
        Assert.True(breakdown.AllExact);
        Assert.Equal(712, breakdown.Envelopes.Single(e => e.StaffId == SeanId).Payout);
    }

    [Fact]
    public void Round_down_leaves_the_cents_in_the_pot()
    {
        var input = ExampleInput(PayoutRoundingMode.RoundDown);
        var result = TipShareCalculator.Calculate(input).Result!;

        var breakdown = PayoutPlanner.Plan(result, input.Cash, PayoutRoundingMode.RoundDown);

        Assert.Equal(3197, breakdown.PayoutTotal);
        Assert.Equal(3, breakdown.LeftOverTotal);
        Assert.True(breakdown.AllExact);
    }

    [Fact]
    public void When_the_rounding_leftover_cannot_stay_in_the_pot_it_is_shared_out_instead()
    {
        var result = TipShareCalculator.Calculate(ExampleInput()).Result!;
        var noOneEuroCoins = CashCount.FromQuantities(40, 35, 30, 24, 40, 0); // still €3,200, but no €1 coins

        var breakdown = PayoutPlanner.Plan(result, noOneEuroCoins, PayoutRoundingMode.NearestEuro);

        Assert.True(breakdown.AllExact);
        Assert.Equal(3200, breakdown.PayoutTotal);
        Assert.Equal(0, breakdown.LeftOverTotal);
        Assert.Equal(712, breakdown.Envelopes.Single(e => e.StaffId == SeanId).Payout);
        Assert.Contains(breakdown.Notes, n => n.Contains("Sean (+€1)"));
    }

    [Fact]
    public void Payout_is_blocked_when_the_cash_count_no_longer_matches()
    {
        var input = ExampleInput();
        var result = TipShareCalculator.Calculate(input).Result!;
        var changedCash = CashCount.FromQuantities(40, 35, 30, 24, 20, 39);

        var breakdown = PayoutPlanner.Plan(result, changedCash, PayoutRoundingMode.NearestEuro);

        Assert.True(breakdown.IsBlocked);
        Assert.Contains("recheck the cash count", breakdown.BlockingError);
    }
}
