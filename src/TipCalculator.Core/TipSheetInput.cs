namespace TipCalculator.Core;

/// <summary>Hours worked by one floor staff member or chef in the period.</summary>
public sealed record HoursEntry(long StaffId, string Name, decimal Hours);

/// <summary>A fixed (static) euro amount for one person in the period.</summary>
public sealed record FixedAmountEntry(long StaffId, string Name, decimal Amount, string? Note = null);

/// <summary>The general manager for the period and how their amount is decided.</summary>
public sealed record GeneralManagerEntry(long StaffId, string Name, GmMode Mode, decimal? ManualAmount = null);

/// <summary>Everything the user enters on a tip sheet that the calculation needs.</summary>
public sealed class TipSheetInput
{
    public CashCount Cash { get; init; } = new();

    public List<FixedAmountEntry> FixedAmounts { get; init; } = [];

    /// <summary>Floor staff (not including the general manager).</summary>
    public List<HoursEntry> FloorStaff { get; init; } = [];

    public List<HoursEntry> Chefs { get; init; } = [];

    public GeneralManagerEntry? GeneralManager { get; init; }

    /// <summary>
    /// When true there is no chef pool: the whole remainder goes to the floor.
    /// Used for a period in which no chefs worked (open question Q3).
    /// </summary>
    public bool NoChefsThisPeriod { get; init; }

    public CalculationRules Rules { get; init; } = CalculationRules.Default;

    public PayoutRoundingMode PayoutRounding { get; init; } = PayoutRoundingMode.NearestEuro;
}
