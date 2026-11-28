using TipCalculator.Core;

namespace TipCalculator.App.ViewModels;

public sealed record SummaryTile(string Label, string Value);

/// <summary>One row of the results table.</summary>
public sealed record ResultLineViewModel(string Name, string Detail, string HoursText, string AmountText, bool IsGeneralManager)
{
    public static ResultLineViewModel From(TipLine line) => new(
        line.Name,
        line.IsGeneralManager ? "General manager" : line.Note ?? "",
        line.Hours is { } hours ? Display.Hours(hours) : "–",
        Display.Money(line.Amount),
        line.IsGeneralManager);
}

/// <summary>The calculated results, worded for the screen (Tip Sheet and History tabs).</summary>
public sealed class TipResultViewModel
{
    public TipResultViewModel(TipCalculationResult r)
    {
        decimal floorShare = r.FloorSharePercent;
        Tiles =
        [
            new SummaryTile("Total tips", Display.Money(r.Total)),
            new SummaryTile("Static amounts", Display.Money(r.StaticTotal)),
            new SummaryTile("Remaining", Display.Money(r.Remaining)),
            new SummaryTile($"Floor pool ({Display.Percent(floorShare)})", Display.Money(r.FloorPool)),
            new SummaryTile($"Chef pool ({Display.Percent(100m - floorShare)})", Display.Money(r.ChefPool)),
            new SummaryTile("General manager", Display.Money(r.GmAmount)),
        ];

        FloorLines = r.FloorLines.Select(ResultLineViewModel.From).ToList();
        ChefLines = r.ChefLines.Select(ResultLineViewModel.From).ToList();
        StaticLines = r.StaticLines.Select(ResultLineViewModel.From).ToList();
        FloorTotalText = Display.Money(r.GmAmount + r.FloorStaffTotal);
        ChefTotalText = Display.Money(r.ChefTotal);
        StaticTotalText = Display.Money(r.StaticTotal);

        FloorHeading = r.TotalFloorHours > 0
            ? $"Floor staff · {Display.Hours(r.TotalFloorHours)} hours at about {Display.Rate(r.FloorHourlyRate)}"
            : "Floor staff";
        ChefHeading = r.NoChefs
            ? "Chefs · none this period"
            : r.TotalChefHours > 0
                ? $"Chefs · {Display.Hours(r.TotalChefHours)} hours at about {Display.Rate(r.ChefHourlyRate)}"
                : "Chefs";

        GmExplanation = r.GeneralManagerName is null
            ? null
            : r.GmMode switch
            {
                GmMode.Automatic =>
                    $"General manager: the top chef earned {Display.Money(r.TopChefAmount)}, which rounds " +
                    $"{RoundingWords(r.GmRounding)} to {Display.Money(r.GmAmount)}. This comes out of the floor pool " +
                    $"before the floor staff are paid, leaving {Display.Money(r.FloorPoolForStaff)}.",
                GmMode.Manual =>
                    $"General manager: {Display.Money(r.GmAmount)}, entered by hand. This comes out of the floor pool first.",
                _ => null,
            };

        Balances = r.Balances;
        CheckHeading = r.Balances
            ? "Everything adds up to the total tips."
            : $"The amounts are {Display.Money(r.Total - r.PaidTotal)} out from the total tips.";
        CheckText =
            $"{Display.Money(r.StaticTotal)} static + {Display.Money(r.ChefTotal)} chefs + {Display.Money(r.GmAmount)} GM + " +
            $"{Display.Money(r.FloorStaffTotal)} floor staff = {Display.Money(r.PaidTotal)}";
    }

    public IReadOnlyList<SummaryTile> Tiles { get; }

    public IReadOnlyList<ResultLineViewModel> FloorLines { get; }

    public IReadOnlyList<ResultLineViewModel> ChefLines { get; }

    public IReadOnlyList<ResultLineViewModel> StaticLines { get; }

    public string FloorTotalText { get; }

    public string ChefTotalText { get; }

    public string StaticTotalText { get; }

    public string FloorHeading { get; }

    public string ChefHeading { get; }

    public string? GmExplanation { get; }

    public bool Balances { get; }

    public string CheckHeading { get; }

    public string CheckText { get; }

    private static string RoundingWords(GmRounding rounding) => rounding switch
    {
        GmRounding.Up => "up to the next €5",
        GmRounding.Down => "down to a multiple of €5",
        _ => "to the nearest €5",
    };
}
