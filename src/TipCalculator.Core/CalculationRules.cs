namespace TipCalculator.Core;

/// <summary>
/// The adjustable rules used for a calculation. Saved with every tip sheet so old sheets
/// keep the rules they were worked out with.
/// </summary>
public sealed record CalculationRules
{
    public static CalculationRules Default { get; } = new();

    /// <summary>Percentage of the remaining tips that goes to floor staff (90 in the brief). Chefs get the rest.</summary>
    public decimal FloorSharePercent { get; init; } = 90m;

    /// <summary>How the general manager's amount is rounded.</summary>
    public GmRounding GmRounding { get; init; } = GmRounding.Nearest;

    /// <summary>The general manager's amount is rounded to a multiple of this (€5 in the brief).</summary>
    public decimal GmRoundingStep { get; init; } = 5m;

    public decimal ChefSharePercent => 100m - FloorSharePercent;
}
