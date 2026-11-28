namespace TipCalculator.Core;

/// <summary>One row of the results table: a person, their section, hours and tip.</summary>
public sealed record TipLine(
    long StaffId,
    string Name,
    StaffSection Section,
    bool IsGeneralManager,
    decimal? Hours,
    decimal Amount,
    string? Note = null);

/// <summary>The outcome of the calculation in brief section 6.</summary>
public sealed class TipCalculationResult
{
    /// <summary>Step 1: total of all notes and coins.</summary>
    public required decimal Total { get; init; }

    /// <summary>Step 2: sum of all static (fixed) amounts.</summary>
    public required decimal StaticTotal { get; init; }

    /// <summary>Step 2: Total − static amounts.</summary>
    public required decimal Remaining { get; init; }

    public required decimal FloorSharePercent { get; init; }

    /// <summary>Step 3: floor share (90%) of the remainder.</summary>
    public required decimal FloorPool { get; init; }

    /// <summary>Step 3: chef share (10%) of the remainder.</summary>
    public required decimal ChefPool { get; init; }

    public required decimal TotalChefHours { get; init; }

    /// <summary>Step 4: chef pool ÷ total chef hours.</summary>
    public required decimal ChefHourlyRate { get; init; }

    /// <summary>The highest chef amount, which the automatic GM amount is based on.</summary>
    public required decimal TopChefAmount { get; init; }

    public required GmMode GmMode { get; init; }

    public required GmRounding GmRounding { get; init; }

    /// <summary>Step 5: the general manager's amount.</summary>
    public required decimal GmAmount { get; init; }

    /// <summary>Step 6: floor pool − GM amount.</summary>
    public required decimal FloorPoolForStaff { get; init; }

    public required decimal TotalFloorHours { get; init; }

    /// <summary>Step 7: floor pool for staff ÷ total floor hours.</summary>
    public required decimal FloorHourlyRate { get; init; }

    public required bool NoChefs { get; init; }

    /// <summary>Every amount paid: the GM and floor staff, then chefs, then static amounts.</summary>
    public required IReadOnlyList<TipLine> Lines { get; init; }

    public IEnumerable<TipLine> FloorLines => Lines.Where(l => l.Section == StaffSection.Floor);

    public IEnumerable<TipLine> ChefLines => Lines.Where(l => l.Section == StaffSection.Chef);

    public IEnumerable<TipLine> StaticLines => Lines.Where(l => l.Section == StaffSection.Static);

    public decimal ChefTotal => ChefLines.Sum(l => l.Amount);

    /// <summary>Total paid to floor staff, not counting the GM.</summary>
    public decimal FloorStaffTotal => FloorLines.Where(l => !l.IsGeneralManager).Sum(l => l.Amount);

    /// <summary>Step 8: static + chefs + GM + floor staff.</summary>
    public decimal PaidTotal => StaticTotal + ChefTotal + GmAmount + FloorStaffTotal;

    /// <summary>Step 8 check: everything paid out adds up to the total tips.</summary>
    public bool Balances => PaidTotal == Total;

    public string? GeneralManagerName => FloorLines.FirstOrDefault(l => l.IsGeneralManager)?.Name;
}

/// <summary>The result of <see cref="TipShareCalculator.Calculate"/>: either a result or the reasons it was blocked.</summary>
public sealed class CalculationOutcome
{
    private CalculationOutcome(TipCalculationResult? result, IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
    {
        Result = result;
        Errors = errors;
        Warnings = warnings;
    }

    public TipCalculationResult? Result { get; }

    /// <summary>Problems that stop the calculation, written for the user.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>Things the user should know about that do not stop the calculation.</summary>
    public IReadOnlyList<string> Warnings { get; }

    public bool Succeeded => Result is not null;

    internal static CalculationOutcome Success(TipCalculationResult result, IReadOnlyList<string> warnings) =>
        new(result, [], warnings);

    internal static CalculationOutcome Failed(IReadOnlyList<string> errors, IReadOnlyList<string> warnings) =>
        new(null, errors, warnings);
}
