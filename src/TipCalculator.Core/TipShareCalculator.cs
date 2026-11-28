namespace TipCalculator.Core;

/// <summary>
/// Works out every person's tip using the rules in brief section 6, in exactly this order:
/// <list type="number">
/// <item>Total tips = sum of all notes and coins.</item>
/// <item>Remaining = Total − all static amounts.</item>
/// <item>Floor pool = 90% of Remaining, chef pool = 10%.</item>
/// <item>Chefs share the chef pool by hours.</item>
/// <item>GM amount = top chef's amount rounded to the nearest €5.</item>
/// <item>Floor pool for staff = floor pool − GM amount.</item>
/// <item>Floor staff share the floor pool for staff by hours.</item>
/// <item>Check: static + chefs + GM + floor = Total.</item>
/// </list>
/// </summary>
public static class TipShareCalculator
{
    public static CalculationOutcome Calculate(TipSheetInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var rules = input.Rules ?? CalculationRules.Default;
        var errors = new List<string>();
        var warnings = new List<string>();

        ValidateRules(rules, errors);
        ValidateEntries(input, errors);
        if (errors.Count > 0)
        {
            return CalculationOutcome.Failed(errors, warnings);
        }

        // Step 1: total tips.
        decimal total = input.Cash.Total;
        if (total <= 0)
        {
            errors.Add("Please enter the cash count. The total is €0.00 at the moment.");
            return CalculationOutcome.Failed(errors, warnings);
        }

        // Step 2: remove the static (fixed) amounts.
        var fixedAmounts = input.FixedAmounts.Where(f => f.Amount > 0).ToList();
        decimal staticTotal = fixedAmounts.Sum(f => Money.RoundCents(f.Amount));
        if (staticTotal > total)
        {
            errors.Add($"The static amounts ({Display.Money(staticTotal)}) are more than the total tips " +
                       $"({Display.Money(total)}). Please check the fixed amounts and the cash count.");
            return CalculationOutcome.Failed(errors, warnings);
        }

        decimal remaining = total - staticTotal;

        // Step 3: split the remainder 90 / 10 (or give it all to the floor if no chefs worked).
        bool noChefs = input.NoChefsThisPeriod;
        decimal floorPool = noChefs ? remaining : Money.RoundCents(remaining * rules.FloorSharePercent / 100m);
        decimal chefPool = remaining - floorPool;

        // Step 4: pay the chefs by hours.
        var chefs = noChefs ? [] : input.Chefs.Where(c => c.Hours > 0).ToList();
        var chefHours = chefs.Select(c => Money.RoundHours(c.Hours)).ToList();
        decimal totalChefHours = chefHours.Sum();
        if (!noChefs && chefPool > 0 && totalChefHours == 0)
        {
            errors.Add("Please enter hours for at least one chef. If no chefs worked this period, " +
                       "tick “No chefs worked this period”.");
        }

        decimal[] chefAmounts = Money.SplitByWeights(chefPool, chefHours);
        decimal chefRate = totalChefHours > 0 ? chefPool / totalChefHours : 0m;
        decimal topChef = chefAmounts.Length > 0 ? chefAmounts.Max() : 0m;

        // Step 5: the general manager's amount.
        var gm = input.GeneralManager;
        var gmMode = gm?.Mode ?? GmMode.None;
        decimal gmAmount = 0m;
        if (gm is not null)
        {
            switch (gm.Mode)
            {
                case GmMode.Automatic when totalChefHours > 0:
                    gmAmount = Money.RoundToStep(topChef, rules.GmRoundingStep, rules.GmRounding);
                    break;
                case GmMode.Automatic when floorPool > 0:
                    errors.Add($"There are no chef amounts this period, so the general manager's amount ({gm.Name}) " +
                               "can't be based on the top chef. Choose “Enter an amount” for the general manager.");
                    break;
                case GmMode.Manual when gm.ManualAmount is null:
                    errors.Add("Please enter the general manager's amount, or choose “Work it out”.");
                    break;
                case GmMode.Manual:
                    gmAmount = Money.RoundCents(gm.ManualAmount!.Value);
                    break;
            }
        }

        if (gmAmount > floorPool)
        {
            errors.Add($"The general manager's amount ({Display.Money(gmAmount)}) is more than the floor pool " +
                       $"({Display.Money(floorPool)}). Please check the amounts.");
        }

        // Step 6: take the GM amount out of the floor pool.
        decimal floorPoolForStaff = floorPool - gmAmount;

        // Step 7: pay the floor staff by hours.
        var floor = input.FloorStaff.Where(f => f.Hours > 0).ToList();
        var floorHours = floor.Select(f => Money.RoundHours(f.Hours)).ToList();
        decimal totalFloorHours = floorHours.Sum();
        if (floorPoolForStaff > 0 && totalFloorHours == 0)
        {
            errors.Add("Please enter hours for at least one floor staff member.");
        }

        if (errors.Count > 0)
        {
            return CalculationOutcome.Failed(errors, warnings);
        }

        decimal[] floorAmounts = Money.SplitByWeights(Math.Max(0m, floorPoolForStaff), floorHours);
        decimal floorRate = totalFloorHours > 0 ? floorPoolForStaff / totalFloorHours : 0m;

        var lines = new List<TipLine>();
        if (gm is not null && gmMode != GmMode.None)
        {
            lines.Add(new TipLine(gm.StaffId, gm.Name, StaffSection.Floor, true, null, gmAmount));
        }

        for (int i = 0; i < floor.Count; i++)
        {
            lines.Add(new TipLine(floor[i].StaffId, floor[i].Name, StaffSection.Floor, false, floorHours[i], floorAmounts[i]));
        }

        for (int i = 0; i < chefs.Count; i++)
        {
            lines.Add(new TipLine(chefs[i].StaffId, chefs[i].Name, StaffSection.Chef, false, chefHours[i], chefAmounts[i]));
        }

        foreach (var f in fixedAmounts)
        {
            lines.Add(new TipLine(f.StaffId, f.Name, StaffSection.Static, false, null, Money.RoundCents(f.Amount),
                string.IsNullOrWhiteSpace(f.Note) ? null : f.Note.Trim()));
        }

        var result = new TipCalculationResult
        {
            Total = total,
            StaticTotal = staticTotal,
            Remaining = remaining,
            FloorSharePercent = noChefs ? 100m : rules.FloorSharePercent,
            FloorPool = floorPool,
            ChefPool = chefPool,
            TotalChefHours = totalChefHours,
            ChefHourlyRate = chefRate,
            TopChefAmount = topChef,
            GmMode = gmMode,
            GmRounding = rules.GmRounding,
            GmAmount = gmAmount,
            FloorPoolForStaff = floorPoolForStaff,
            TotalFloorHours = totalFloorHours,
            FloorHourlyRate = floorRate,
            NoChefs = noChefs,
            Lines = lines,
        };

        // Step 8: check that everything adds up. With cent-exact splitting this always holds.
        if (!result.Balances)
        {
            warnings.Add($"The amounts add up to {Display.Money(result.PaidTotal)}, which is " +
                         $"{Display.Money(result.Total - result.PaidTotal)} different from the total tips.");
        }

        if (gm is not null && gmMode == GmMode.Automatic && chefs.Count > 0 && gmAmount == 0m && topChef > 0m)
        {
            warnings.Add("The general manager's amount rounded down to €0.00.");
        }

        return CalculationOutcome.Success(result, warnings);
    }

    private static void ValidateRules(CalculationRules rules, List<string> errors)
    {
        if (rules.FloorSharePercent is < 0m or > 100m)
        {
            errors.Add("The floor share must be between 0% and 100%. Please check Settings.");
        }

        if (rules.GmRoundingStep <= 0m)
        {
            errors.Add("The general manager rounding step must be more than €0. Please check Settings.");
        }
    }

    private static void ValidateEntries(TipSheetInput input, List<string> errors)
    {
        foreach (var e in input.FloorStaff.Concat(input.Chefs))
        {
            if (e.Hours < 0)
            {
                errors.Add($"Hours can't be negative ({e.Name}).");
            }
        }

        foreach (var f in input.FixedAmounts)
        {
            if (f.Amount < 0)
            {
                errors.Add($"Static amounts can't be negative ({f.Name}).");
            }
        }

        if (input.GeneralManager is { Mode: GmMode.Manual, ManualAmount: < 0 })
        {
            errors.Add("The general manager's amount can't be negative.");
        }

        // One person can be in Floor or Chefs (open question Q5: not both), plus Static (double entry).
        var hoursIds = new HashSet<long>();
        foreach (var e in input.FloorStaff.Concat(input.Chefs).Where(e => e.Hours > 0))
        {
            if (!hoursIds.Add(e.StaffId))
            {
                errors.Add($"{e.Name} has hours entered twice. Each person can only have hours in one section.");
            }
        }

        if (input.GeneralManager is { } gm && gm.Mode != GmMode.None && hoursIds.Contains(gm.StaffId))
        {
            errors.Add($"{gm.Name} is the general manager, so they don't need hours as well.");
        }

        var fixedIds = new HashSet<long>();
        foreach (var f in input.FixedAmounts.Where(f => f.Amount > 0))
        {
            if (!fixedIds.Add(f.StaffId))
            {
                errors.Add($"{f.Name} has more than one static amount. Please combine them into one.");
            }
        }
    }
}
