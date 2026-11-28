using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.Core;

namespace TipCalculator.App.ViewModels;

/// <summary>A staff member shown in a drop-down list.</summary>
public sealed record StaffOption(StaffMember Staff, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One line of the cash count: how many of one note or coin.</summary>
public sealed partial class CashRowViewModel : ObservableObject
{
    private readonly Action _changed;

    [ObservableProperty]
    private string _quantityText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public CashRowViewModel(int denomination, Action changed)
    {
        Denomination = denomination;
        Label = $"{Denominations.Label(denomination)} {Denominations.KindLabel(denomination)}s";
        _changed = changed;
    }

    public int Denomination { get; }

    /// <summary>"€50 notes", "€2 coins".</summary>
    public string Label { get; }

    public int Quantity { get; private set; }

    public bool HasError => Error is not null;

    public string ValueText => Display.Money(Quantity * Denomination);

    partial void OnQuantityTextChanged(string value)
    {
        Error = InputParser.TryParseQuantity(value, out int quantity, out string? error) ? null : error;
        Quantity = quantity;
        OnPropertyChanged(nameof(ValueText));
        _changed();
    }
}

/// <summary>Hours box for one floor staff member or chef.</summary>
public sealed partial class HoursRowViewModel : ObservableObject
{
    private readonly Action _changed;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InactiveText))]
    private bool _isInactive;

    [ObservableProperty]
    private string _hoursText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public HoursRowViewModel(StaffMember staff, Action changed)
    {
        StaffId = staff.Id;
        _name = staff.Name;
        _isInactive = !staff.IsActive;
        _changed = changed;
    }

    public long StaffId { get; }

    public decimal Hours { get; private set; }

    public bool HasError => Error is not null;

    public bool HasValue => !string.IsNullOrWhiteSpace(HoursText);

    public string InactiveText => IsInactive ? "  (inactive)" : "";

    partial void OnHoursTextChanged(string value)
    {
        Error = InputParser.TryParseHours(value, out decimal hours, out string? error) ? null : error;
        Hours = hours;
        _changed();
    }
}

/// <summary>A static (fixed) amount for one person this period.</summary>
public sealed partial class FixedAmountRowViewModel : ObservableObject
{
    private readonly Action _changed;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _amountText = "";

    [ObservableProperty]
    private string _noteText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public FixedAmountRowViewModel(StaffMember staff, Action changed, Action<FixedAmountRowViewModel> remove)
    {
        StaffId = staff.Id;
        _name = staff.Name;
        SectionText = staff.Section switch
        {
            StaffSection.Floor when staff.IsGeneralManager => "Also the general manager",
            StaffSection.Floor => "Also paid as floor staff",
            StaffSection.Chef => "Also paid as a chef",
            _ => "Fixed amount only",
        };
        _changed = changed;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public long StaffId { get; }

    public string SectionText { get; }

    public decimal Amount { get; private set; }

    public bool HasError => Error is not null;

    public IRelayCommand RemoveCommand { get; }

    partial void OnAmountTextChanged(string value)
    {
        Error = InputParser.TryParseMoney(value, out decimal amount, out string? error) ? null : error;
        Amount = amount;
        _changed();
    }

    partial void OnNoteTextChanged(string value) => _changed();
}

/// <summary>The general manager's row: how their amount is decided this period.</summary>
public sealed partial class GmRowViewModel : ObservableObject
{
    private readonly Action _changed;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManual))]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private GmMode _mode = GmMode.Automatic;

    [ObservableProperty]
    private string _manualText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public GmRowViewModel(long staffId, string name, Action changed)
    {
        StaffId = staffId;
        _name = name;
        _changed = changed;
    }

    public long StaffId { get; }

    public bool IsManual => Mode == GmMode.Manual;

    /// <summary>The typed amount, or null if the box is empty.</summary>
    public decimal? ManualAmount { get; private set; }

    public bool HasError => IsManual && Error is not null;

    partial void OnModeChanged(GmMode value) => _changed();

    partial void OnManualTextChanged(string value)
    {
        bool ok = InputParser.TryParseMoney(value, out decimal amount, out string? error);
        Error = ok ? null : error;
        ManualAmount = ok && !string.IsNullOrWhiteSpace(value) ? amount : null;
        _changed();
    }
}
