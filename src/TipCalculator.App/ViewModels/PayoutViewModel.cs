using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;

namespace TipCalculator.App.ViewModels;

public enum PayoutStatus
{
    Empty,
    Ok,
    Warning,
    Blocked,
}

/// <summary>An entry in the "Tip sheet" drop-down on the payout screen.</summary>
public sealed record PayoutSheetOption(string Label, long? PeriodId, bool IsCurrent)
{
    public override string ToString() => Label;
}

/// <summary>One envelope: who, how much and which notes and coins.</summary>
public sealed partial class PayoutRowViewModel : ObservableObject
{
    private readonly PayoutEnvelope _envelope;
    private readonly Action<PayoutRowViewModel> _paidChanged;

    [ObservableProperty]
    private bool _isPaid;

    public PayoutRowViewModel(PayoutEnvelope envelope, Action<PayoutRowViewModel> paidChanged)
    {
        _envelope = envelope;
        _isPaid = envelope.IsPaid;
        _paidChanged = paidChanged;
        Counts = envelope.Counts.Select(c => c == 0 ? "–" : c.ToString(Display.Culture)).ToArray();
    }

    public long StaffId => _envelope.StaffId;

    public string Name => _envelope.Name;

    public string PartsText => _envelope.PartsText;

    public string PayoutText => Display.Euros(_envelope.Payout);

    public string ExactText => $"Earned {Display.Money(_envelope.ExactAmount)}, paid {Display.Euros(_envelope.Payout)} in cash";

    public string[] Counts { get; }

    public string PiecesText => _envelope.Pieces.ToString(Display.Culture);

    public bool HasShortfall => _envelope.Shortfall > 0;

    public string? ShortfallText => HasShortfall ? $"{Display.Euros(_envelope.Shortfall)} short" : null;

    public string SlipText => _envelope.PiecesText;

    partial void OnIsPaidChanged(bool value)
    {
        _envelope.IsPaid = value;
        _paidChanged(this);
    }
}

/// <summary>The "Used", "In pot" and "Left over" rows under the table.</summary>
public sealed record PayoutTotalsRowViewModel(string Label, string TotalText, string[] Counts, string PiecesText, bool IsLeftOver)
{
    public static PayoutTotalsRowViewModel From(string label, int total, int[] counts, bool isLeftOver) => new(
        label,
        Display.Euros(total),
        counts.Select(c => c.ToString(Display.Culture)).ToArray(),
        counts.Sum().ToString(Display.Culture),
        isLeftOver);
}

/// <summary>The Payout Breakdown tab (brief section 5.9, F10).</summary>
public sealed partial class PayoutViewModel : ObservableObject
{
    private const string NothingYet =
        "When you click Calculate on the tip sheet, this shows what each person has earned and exactly which notes and coins go in their envelope.";

    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private CurrentPayout? _current;
    private PayoutBreakdown? _shown;
    private string _shownPeriod = "";
    private long? _persistPeriodId;
    private bool _changingOptions;

    [ObservableProperty]
    private PayoutSheetOption? _selectedOption;

    [ObservableProperty]
    private string? _subheading;

    [ObservableProperty]
    private string? _statusText;

    [ObservableProperty]
    private PayoutStatus _status = PayoutStatus.Empty;

    [ObservableProperty]
    private string? _packedText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyCanExecuteChangedFor(nameof(PrintCommand), nameof(TickAllCommand), nameof(UntickAllCommand))]
    private bool _hasRows;

    [ObservableProperty]
    private string _emptyText = NothingYet;

    public PayoutViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        RebuildOptions(selectCurrent: false);
    }

    public ObservableCollection<PayoutSheetOption> SheetOptions { get; } = [];

    public ObservableCollection<PayoutRowViewModel> Rows { get; } = [];

    public ObservableCollection<PayoutTotalsRowViewModel> TotalRows { get; } = [];

    public ObservableCollection<string> Notes { get; } = [];

    public bool IsEmpty => !HasRows;

    /// <summary>Shows the breakdown for the tip sheet on the first tab (just calculated, saved or opened).</summary>
    public void ShowCurrent(PayoutBreakdown breakdown, string periodText, long? periodId, bool saved)
    {
        _current = new CurrentPayout(breakdown, periodText, periodId, saved);
        RebuildOptions(selectCurrent: true);
    }

    public void ClearCurrent()
    {
        if (_current is null)
        {
            return;
        }

        _current = null;
        RebuildOptions(selectCurrent: false);
    }

    public void UpdateCurrentLabel(string periodText)
    {
        if (_current is { Saved: false })
        {
            _current = _current with { PeriodText = periodText };
            RebuildOptions(selectCurrent: SelectedOption?.IsCurrent == true);
        }
    }

    public void ReloadSheets() => RebuildOptions(selectCurrent: false);

    public void SelectSaved(long periodId)
    {
        RebuildOptions(selectCurrent: false);
        var option = SheetOptions.FirstOrDefault(o => !o.IsCurrent && o.PeriodId == periodId);
        if (option is not null && !ReferenceEquals(option, SelectedOption))
        {
            SelectedOption = option;
        }
    }

    public void OnSheetDeleted(long periodId)
    {
        if (_current?.PeriodId == periodId)
        {
            _current = _current with { PeriodId = null, Saved = false };
        }

        RebuildOptions(selectCurrent: false);
    }

    public void Reset()
    {
        _current = null;
        RebuildOptions(selectCurrent: false);
    }

    partial void OnSelectedOptionChanged(PayoutSheetOption? value)
    {
        if (!_changingOptions)
        {
            Load(value);
        }
    }

    [RelayCommand(CanExecute = nameof(HasRows))]
    private void Print()
    {
        if (_shown is not { IsBlocked: false } breakdown)
        {
            return;
        }

        string period = _shownPeriod;
        PrintService.ShowPreview($"Payout {period}", size => PrintService.PayoutDocument(size, period, breakdown));
    }

    [RelayCommand(CanExecute = nameof(HasRows))]
    private void TickAll()
    {
        foreach (var row in Rows)
        {
            row.IsPaid = true;
        }
    }

    [RelayCommand(CanExecute = nameof(HasRows))]
    private void UntickAll()
    {
        if (Rows.Any(r => r.IsPaid) && !_services.Dialogs.Confirm("Untick every envelope?", "Untick all"))
        {
            return;
        }

        foreach (var row in Rows)
        {
            row.IsPaid = false;
        }
    }

    private void RebuildOptions(bool selectCurrent)
    {
        var previous = SelectedOption;
        _changingOptions = true;
        try
        {
            SheetOptions.Clear();
            if (_current is { Saved: false } current)
            {
                SheetOptions.Add(new PayoutSheetOption($"{current.PeriodText} — not saved yet", current.PeriodId, IsCurrent: true));
            }

            foreach (var period in _services.Database.GetPeriods())
            {
                SheetOptions.Add(new PayoutSheetOption(period.PeriodText, period.Id, IsCurrent: false));
            }

            PayoutSheetOption? choice = null;
            if (selectCurrent && _current is not null)
            {
                choice = _current.Saved
                    ? SheetOptions.FirstOrDefault(o => !o.IsCurrent && o.PeriodId == _current.PeriodId)
                    : SheetOptions.FirstOrDefault(o => o.IsCurrent);
            }

            if (choice is null && previous is not null)
            {
                choice = SheetOptions.FirstOrDefault(o => o.IsCurrent == previous.IsCurrent && (o.IsCurrent || o.PeriodId == previous.PeriodId));
            }

            choice ??= SheetOptions.FirstOrDefault();
            SelectedOption = choice;
        }
        finally
        {
            _changingOptions = false;
        }

        Load(SelectedOption);
    }

    private void Load(PayoutSheetOption? option)
    {
        if (option is null)
        {
            ShowEmpty(NothingYet);
            return;
        }

        if (option.IsCurrent)
        {
            if (_current is null)
            {
                ShowEmpty(NothingYet);
            }
            else
            {
                Show(_current.Breakdown, _current.PeriodText, persistPeriodId: null);
            }

            return;
        }

        long id = option.PeriodId!.Value;
        if (_current is { Saved: true } saved && saved.PeriodId == id)
        {
            Show(saved.Breakdown, saved.PeriodText, id);
            return;
        }

        var sheet = _services.Database.GetSheet(id);
        if (sheet is null)
        {
            ShowEmpty("That tip sheet couldn't be found.");
            return;
        }

        Show(sheet.Payout, sheet.PeriodText, id);
    }

    private void Show(PayoutBreakdown breakdown, string periodText, long? persistPeriodId)
    {
        _shown = breakdown;
        _shownPeriod = periodText;
        _persistPeriodId = persistPeriodId;
        Rows.Clear();
        TotalRows.Clear();
        Notes.Clear();
        Subheading = $"Tip period {periodText} · {RoundingText(breakdown.Rounding)}";

        if (breakdown.IsBlocked)
        {
            Status = PayoutStatus.Blocked;
            StatusText = breakdown.BlockingError;
            PackedText = null;
            EmptyText = "The breakdown can't be worked out until the cash count matches the tip sheet.";
            HasRows = false;
            return;
        }

        foreach (var envelope in breakdown.Envelopes)
        {
            Rows.Add(new PayoutRowViewModel(envelope, OnPaidChanged));
        }

        TotalRows.Add(PayoutTotalsRowViewModel.From("Used", breakdown.UsedTotal, breakdown.Used, isLeftOver: false));
        TotalRows.Add(PayoutTotalsRowViewModel.From("In pot", breakdown.PotTotal, breakdown.InPot, isLeftOver: false));
        TotalRows.Add(PayoutTotalsRowViewModel.From("Left over", breakdown.LeftOverTotal, breakdown.LeftOver, isLeftOver: true));
        foreach (string note in breakdown.Notes)
        {
            Notes.Add(note);
        }

        if (breakdown.AllExact)
        {
            Status = PayoutStatus.Ok;
            StatusText = breakdown.LeftOverTotal == 0
                ? "Every envelope is exact, and every note and coin in the pot is used."
                : $"Every envelope is exact. {Display.Euros(breakdown.LeftOverTotal)} is left over from rounding — " +
                  "leave it in the tip box so it's counted next month.";
        }
        else
        {
            int shortCount = breakdown.Envelopes.Count(e => !e.IsExact);
            Status = PayoutStatus.Warning;
            StatusText = $"{(shortCount == 1 ? "1 envelope" : $"{shortCount} envelopes")} can't be made exact from the notes and " +
                         $"coins in the pot ({Display.Euros(breakdown.ShortfallTotal)} short in total). They're highlighted below.";
        }

        EmptyText = "There's nobody to pay on this tip sheet.";
        HasRows = Rows.Count > 0;
        UpdatePacked();
    }

    private void ShowEmpty(string message)
    {
        _shown = null;
        _persistPeriodId = null;
        Rows.Clear();
        TotalRows.Clear();
        Notes.Clear();
        Subheading = null;
        Status = PayoutStatus.Empty;
        StatusText = null;
        PackedText = null;
        EmptyText = message;
        HasRows = false;
    }

    private void OnPaidChanged(PayoutRowViewModel row)
    {
        if (_persistPeriodId is long periodId)
        {
            try
            {
                _services.Database.SetPaidOut(periodId, row.StaffId, row.IsPaid);
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex, "Saving an envelope tick");
                _services.Dialogs.Error("The tick couldn't be saved.\n\n" + ex.Message);
            }

            _main.History.Reload();
        }

        UpdatePacked();
    }

    private void UpdatePacked()
    {
        int paid = Rows.Count(r => r.IsPaid);
        PackedText = paid == Rows.Count && paid > 0
            ? $"All {Rows.Count} envelopes ticked ✓"
            : $"{paid} of {Rows.Count} envelopes ticked as packed or paid";
    }

    internal static string RoundingText(PayoutRoundingMode mode) => mode switch
    {
        PayoutRoundingMode.ChefsUpFloorDown => "chefs rounded up, floor staff rounded down to whole euros",
        PayoutRoundingMode.RoundDown => "payouts rounded down to whole euros",
        PayoutRoundingMode.ShareEveryEuro => "every euro shared out",
        _ => "payouts rounded to the nearest euro",
    };

    private sealed record CurrentPayout(PayoutBreakdown Breakdown, string PeriodText, long? PeriodId, bool Saved);
}
