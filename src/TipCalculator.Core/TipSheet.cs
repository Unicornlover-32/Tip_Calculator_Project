using TipCalculator.Core.Payouts;

namespace TipCalculator.Core;

/// <summary>A tip sheet: one tip period with its inputs, results and payout breakdown (brief section 5.7).</summary>
public sealed class TipSheet
{
    /// <summary>Database id, or 0 for a sheet that hasn't been saved yet.</summary>
    public long Id { get; set; }

    public required DateOnly StartDate { get; set; }

    public required DateOnly EndDate { get; set; }

    public required TipSheetInput Input { get; set; }

    public required TipCalculationResult Result { get; set; }

    public required PayoutBreakdown Payout { get; set; }

    public DateTime SavedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public string PeriodText => Display.Period(StartDate, EndDate);
}
