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

    /// <summary>The Excel file the sheet was imported from, or null if it was worked out in the app.</summary>
    public string? ImportedFrom { get; set; }

    /// <summary>When the sheet was imported (local time), or null.</summary>
    public DateTime? ImportedAt { get; set; }

    public bool IsImported => ImportedAt is not null;

    public string PeriodText => Display.Period(StartDate, EndDate);
}
