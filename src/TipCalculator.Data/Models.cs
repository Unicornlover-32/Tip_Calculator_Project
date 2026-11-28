using TipCalculator.Core;
using TipCalculator.Core.Payouts;

namespace TipCalculator.Data;

/// <summary>One row of the History list.</summary>
public sealed record TipPeriodSummary(
    long Id,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal Total,
    int PeopleCount,
    int EnvelopeCount,
    int PaidCount,
    int LeftOver,
    AllocationMethod PayoutMethod,
    DateTime SavedAt,
    DateTime UpdatedAt)
{
    public string PeriodText => Display.Period(StartDate, EndDate);
}

/// <summary>A staff member's tip history (brief section 5.8).</summary>
public sealed class StaffProfile
{
    public required StaffMember Staff { get; init; }

    /// <summary>One row per tip period, newest first.</summary>
    public required IReadOnlyList<StaffProfileRow> Rows { get; init; }

    public decimal TotalHours => Rows.Sum(r => r.Hours);

    public decimal TotalTips => Rows.Sum(r => r.Tips);

    public int TotalCash => Rows.Sum(r => r.CashPaid ?? 0);
}

/// <summary>What one person earned in one tip period.</summary>
public sealed record StaffProfileRow(
    long PeriodId,
    DateOnly StartDate,
    DateOnly EndDate,
    string Sections,
    decimal Hours,
    decimal Tips,
    int? CashPaid)
{
    public string PeriodText => Display.Period(StartDate, EndDate);
}

/// <summary>What a backup file contains, shown before restoring it.</summary>
public sealed record BackupInfo(int SchemaVersion, int StaffCount, int SheetCount, DateOnly? LatestEndDate);

/// <summary>User settings (Settings tab).</summary>
public sealed record AppSettings
{
    public decimal FloorSharePercent { get; init; } = 90m;

    public GmRounding GmRounding { get; init; } = GmRounding.Nearest;

    public PayoutRoundingMode PayoutRounding { get; init; } = PayoutRoundingMode.ChefsUpFloorDown;

    /// <summary>Minutes without use before the app locks itself; 0 means never.</summary>
    public int AutoLockMinutes { get; init; } = 15;

    public CalculationRules ToRules() => new() { FloorSharePercent = FloorSharePercent, GmRounding = GmRounding };

    /// <summary>The choices offered for <see cref="AutoLockMinutes"/>.</summary>
    public static IReadOnlyList<int> AutoLockChoices { get; } = [5, 15, 30, 60, 0];
}
