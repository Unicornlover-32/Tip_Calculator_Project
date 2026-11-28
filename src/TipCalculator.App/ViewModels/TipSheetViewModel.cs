using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;

namespace TipCalculator.App.ViewModels;

/// <summary>
/// The New Tip Sheet tab: dates, cash count, static amounts and hours, then Calculate and Save
/// (brief sections 5.1 to 5.6 and 7.1).
/// </summary>
public sealed partial class TipSheetViewModel : ObservableObject
{
    private const string DraftKey = "Draft.TipSheet";

    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private readonly DispatcherTimer _draftTimer;
    private IReadOnlyList<StaffMember> _staff = [];
    private bool _loading;
    private Calculated? _calculated;
    private PayoutBreakdown? _savedPayout;
    private CalculationRules? _sheetRules;
    private PayoutRoundingMode? _sheetPayoutRounding;
    private HashSet<long> _sheetStaffIds = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TabHeader), nameof(IsEditing), nameof(EditingBanner))]
    private long? _editingPeriodId;

    [ObservableProperty]
    private DateTime? _startDate;

    [ObservableProperty]
    private DateTime? _endDate;

    [ObservableProperty]
    private string? _startDateHint;

    [ObservableProperty]
    private string? _dateWarning;

    [ObservableProperty]
    private string? _leftOverReminder;

    [ObservableProperty]
    private StaffOption? _selectedFixedCandidate;

    [ObservableProperty]
    private GmRowViewModel? _gmRow;

    [ObservableProperty]
    private bool _noChefsThisPeriod;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private TipResultViewModel? _result;

    [ObservableProperty]
    private bool _isResultStale;

    [ObservableProperty]
    private bool _isSaved;

    [ObservableProperty]
    private bool _hasChangesSinceSave;

    [ObservableProperty]
    private string _cashTotalText = "€0.00";

    [ObservableProperty]
    private string _cashPiecesText = "";

    [ObservableProperty]
    private string _fixedTotalText = "€0.00";

    [ObservableProperty]
    private string _floorHoursText = "";

    [ObservableProperty]
    private string _chefHoursText = "";

    [ObservableProperty]
    private string _statusLine = "";

    [ObservableProperty]
    private string _floorHeading = "";

    [ObservableProperty]
    private string _chefHeading = "";

    public TipSheetViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        CashRows = new(Denominations.All.Select(d => new CashRowViewModel(d, OnInputChanged)));
        _draftTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _draftTimer.Tick += (_, _) =>
        {
            _draftTimer.Stop();
            SaveDraft();
        };
    }

    public ObservableCollection<CashRowViewModel> CashRows { get; }

    public ObservableCollection<FixedAmountRowViewModel> FixedRows { get; } = [];

    public ObservableCollection<StaffOption> FixedCandidates { get; } = [];

    public ObservableCollection<HoursRowViewModel> FloorRows { get; } = [];

    public ObservableCollection<HoursRowViewModel> ChefRows { get; } = [];

    public ObservableCollection<string> Errors { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    public string TabHeader => EditingPeriodId is null ? "New Tip Sheet" : "Edit Tip Sheet";

    public bool IsEditing => EditingPeriodId is not null;

    public bool HasResult => Result is not null;

    public string EditingBanner => EditingPeriodId is null
        ? ""
        : $"You're working on the saved tip sheet for {PeriodText}. Saving will replace it.";

    /// <summary>True when there is something the user would lose by starting again.</summary>
    public bool HasUnsavedWork => HasChangesSinceSave;

    private TipDatabase Database => _services.Database;

    private IDialogService Dialogs => _services.Dialogs;

    private CalculationRules CurrentRules => _sheetRules ?? _services.Settings.ToRules();

    private PayoutRoundingMode CurrentPayoutRounding => _sheetPayoutRounding ?? _services.Settings.PayoutRounding;

    private string PeriodText => StartDate is { } s && EndDate is { } e
        ? Display.Period(DateOnly.FromDateTime(s), DateOnly.FromDateTime(e))
        : "this tip sheet";

    private bool CanSave => _calculated is not null && !IsResultStale && HasChangesSinceSave;

    // ===== Starting, loading and restoring =====

    /// <summary>Called once at start-up: restores an unfinished tip sheet, or starts a new one.</summary>
    public void Initialize()
    {
        Draft? draft = null;
        try
        {
            string? json = Database.GetSetting(DraftKey);
            draft = json is null ? null : JsonSerializer.Deserialize<Draft>(json);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Reading the unfinished tip sheet");
        }

        if (draft?.EditingPeriodId is long id && Database.GetSheet(id) is { } sheet)
        {
            LoadForEdit(sheet);
        }
        else
        {
            StartNew();
        }

        if (draft is not null)
        {
            ApplyDraft(draft);
            SaveDraft(); // starting the form cleared the stored copy; keep it until the sheet is saved
            _main.Toast("Your unfinished tip sheet has been brought back.");
        }
    }

    /// <summary>A blank tip sheet with the start date filled in (brief section 5.2).</summary>
    public void StartNew()
    {
        _loading = true;
        try
        {
            _staff = Database.GetStaff();
            EditingPeriodId = null;
            _savedPayout = null;
            _sheetRules = null;
            _sheetPayoutRounding = null;
            _sheetStaffIds = [];

            var latestEnd = Database.GetLatestEndDate();
            StartDate = latestEnd?.AddDays(1).ToDateTime(TimeOnly.MinValue);
            EndDate = null;
            StartDateHint = latestEnd is { } end
                ? $"Filled in as the day after the last tip period ended ({Display.Date(end)}). You can change it."
                : "This is the first tip sheet, so please pick both dates.";

            foreach (var row in CashRows)
            {
                row.QuantityText = "";
            }

            // Static amounts default to the ones used last time (brief section 5.4).
            FixedRows.Clear();
            var previous = Database.GetLatestPeriodId() is long latestId ? Database.GetSheet(latestId) : null;
            if (previous is not null)
            {
                foreach (var f in previous.Input.FixedAmounts)
                {
                    if (_staff.FirstOrDefault(s => s.Id == f.StaffId && s.IsActive) is { } person)
                    {
                        AddFixedRow(person, InputParser.FormatMoney(f.Amount), f.Note);
                    }
                }
            }

            foreach (var s in _staff.Where(s => s.IsActive && s.Section == StaffSection.Static && FixedRows.All(r => r.StaffId != s.Id)))
            {
                AddFixedRow(s, "", null);
            }

            var gm = _staff.FirstOrDefault(s => s.IsActive && s.IsGeneralManager);
            GmRow = gm is null ? null : new GmRowViewModel(gm.Id, gm.Name, OnInputChanged);

            FloorRows.Clear();
            foreach (var s in _staff.Where(s => s.IsActive && !s.IsGeneralManager && s.Section == StaffSection.Floor))
            {
                FloorRows.Add(NewHoursRow(s, ""));
            }

            ChefRows.Clear();
            foreach (var s in _staff.Where(s => s.IsActive && s.Section == StaffSection.Chef))
            {
                ChefRows.Add(NewHoursRow(s, ""));
            }

            NoChefsThisPeriod = false;
            Errors.Clear();
            Warnings.Clear();
            _calculated = null;
            Result = null;
            IsResultStale = false;
            IsSaved = false;
            HasChangesSinceSave = false;
            LeftOverReminder = previous is { Payout.IsBlocked: false, Payout.LeftOverTotal: > 0 }
                ? $"{Display.Euros(previous.Payout.LeftOverTotal)} was left in the pot after the last tip period ({previous.PeriodText}). " +
                  "Make sure it's in the tip box so it's included in this count."
                : null;
            RefreshFixedCandidates();
        }
        finally
        {
            _loading = false;
        }

        UpdateTotals();
        UpdateHeadings();
        UpdateDateWarning();
        ClearDraft();
        _main.Payout.ClearCurrent();
        RefreshState();
    }

    /// <summary>Opens a saved tip sheet so a mistake can be corrected (brief section 5.7).</summary>
    public void LoadForEdit(TipSheet sheet)
    {
        _loading = true;
        try
        {
            _staff = Database.GetStaff();
            EditingPeriodId = sheet.Id;
            _sheetRules = sheet.Input.Rules;
            _sheetPayoutRounding = sheet.Input.PayoutRounding;
            _sheetStaffIds = sheet.Result.Lines.Select(l => l.StaffId).ToHashSet();
            StartDate = sheet.StartDate.ToDateTime(TimeOnly.MinValue);
            EndDate = sheet.EndDate.ToDateTime(TimeOnly.MinValue);
            StartDateHint = null;

            for (int i = 0; i < CashRows.Count; i++)
            {
                int quantity = sheet.Input.Cash.Quantities[i];
                CashRows[i].QuantityText = quantity == 0 ? "" : quantity.ToString(Display.Culture);
            }

            FixedRows.Clear();
            foreach (var f in sheet.Input.FixedAmounts)
            {
                AddFixedRow(FindStaff(f.StaffId, f.Name, StaffSection.Static), InputParser.FormatMoney(f.Amount), f.Note);
            }

            foreach (var s in _staff.Where(s => s.IsActive && s.Section == StaffSection.Static && FixedRows.All(r => r.StaffId != s.Id)))
            {
                AddFixedRow(s, "", null);
            }

            if (sheet.Input.GeneralManager is { } gmEntry)
            {
                GmRow = new GmRowViewModel(gmEntry.StaffId, FindStaff(gmEntry.StaffId, gmEntry.Name, StaffSection.Floor).Name, OnInputChanged)
                {
                    Mode = gmEntry.Mode,
                    ManualText = gmEntry.ManualAmount is { } manual ? InputParser.FormatMoney(manual) : "",
                };
            }
            else
            {
                var gm = _staff.FirstOrDefault(s => s.IsActive && s.IsGeneralManager);
                GmRow = gm is null ? null : new GmRowViewModel(gm.Id, gm.Name, OnInputChanged) { Mode = GmMode.None };
            }

            FloorRows.Clear();
            foreach (var h in sheet.Input.FloorStaff)
            {
                FloorRows.Add(NewHoursRow(FindStaff(h.StaffId, h.Name, StaffSection.Floor), InputParser.FormatHours(h.Hours)));
            }

            ChefRows.Clear();
            foreach (var h in sheet.Input.Chefs)
            {
                ChefRows.Add(NewHoursRow(FindStaff(h.StaffId, h.Name, StaffSection.Chef), InputParser.FormatHours(h.Hours)));
            }

            AddMissingActiveStaff();
            NoChefsThisPeriod = sheet.Input.NoChefsThisPeriod;
            Errors.Clear();
            Warnings.Clear();
            _calculated = new Calculated(sheet.Input, sheet.Result, sheet.Payout);
            _savedPayout = sheet.Payout;
            Result = new TipResultViewModel(sheet.Result);
            IsResultStale = false;
            IsSaved = true;
            HasChangesSinceSave = false;
            LeftOverReminder = null;
            RefreshFixedCandidates();
        }
        finally
        {
            _loading = false;
        }

        UpdateTotals();
        UpdateHeadings();
        UpdateDateWarning();
        ClearDraft();
        _main.Payout.ShowCurrent(sheet.Payout, sheet.PeriodText, sheet.Id, saved: true);
        RefreshState();
    }

    /// <summary>Asks before throwing away unsaved work. Returns true if it's fine to continue.</summary>
    public bool ConfirmDiscard(string lead = "")
    {
        if (!HasUnsavedWork)
        {
            return true;
        }

        return Dialogs.Confirm(
            lead + "The tip sheet you're working on hasn't been saved, so what you've entered will be lost.\n\nDo you want to continue?",
            "Unsaved tip sheet");
    }

    // ===== Commands =====

    [RelayCommand]
    private void Calculate()
    {
        Errors.Clear();
        Warnings.Clear();
        if (HasInputErrors())
        {
            Errors.Add("Some boxes contain something that isn't a valid number. They're outlined in red — please correct them, then click Calculate again.");
            ClearResult();
            return;
        }

        var input = BuildInput();
        CalculationOutcome outcome;
        PayoutBreakdown? payout = null;
        using (new WaitCursor())
        {
            outcome = TipShareCalculator.Calculate(input);
            if (outcome.Succeeded)
            {
                payout = PayoutPlanner.Plan(outcome.Result!, input.Cash, input.PayoutRounding);
            }
        }

        if (!outcome.Succeeded || payout is null)
        {
            foreach (string error in outcome.Errors)
            {
                Errors.Add(error);
            }

            ClearResult();
            return;
        }

        foreach (string warning in outcome.Warnings)
        {
            Warnings.Add(warning);
        }

        if (payout.IsBlocked)
        {
            Warnings.Add(payout.BlockingError!);
        }
        else if (!payout.AllExact)
        {
            Warnings.Add("Not every envelope can be made exact from the notes and coins in the pot. " +
                         "Open the Payout Breakdown tab to see what's missing.");
        }

        _calculated = new Calculated(input, outcome.Result!, payout);
        Result = new TipResultViewModel(outcome.Result!);
        IsResultStale = false;
        IsSaved = false;
        HasChangesSinceSave = true;
        _main.Payout.ShowCurrent(payout, PeriodText, EditingPeriodId, saved: false);
        RefreshState();
        ScheduleDraft();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (_calculated is null || IsResultStale)
        {
            Dialogs.Warn("Please click Calculate first, so the results match what you've entered.");
            return;
        }

        if (StartDate is null || EndDate is null)
        {
            Dialogs.Warn("Please pick the start date and the end date of the tip period before saving.");
            return;
        }

        var start = DateOnly.FromDateTime(StartDate.Value);
        var end = DateOnly.FromDateTime(EndDate.Value);
        if (end < start)
        {
            Dialogs.Warn("The end date is before the start date. Please check the dates.");
            return;
        }

        var overlaps = Database.FindOverlaps(start, end, EditingPeriodId);
        if (overlaps.Count > 0 && !Dialogs.Confirm(
                $"This tip period ({Display.Period(start, end)}) overlaps the saved tip sheet for " +
                $"{string.Join(" and ", overlaps.Select(o => o.PeriodText))}.\n\nDo you want to save it anyway?",
                "Tip periods overlap"))
        {
            return;
        }

        if (EditingPeriodId is long id)
        {
            var existing = Database.GetPeriods().FirstOrDefault(p => p.Id == id);
            string ticks = existing is { PaidCount: > 0 } && !ReferenceEquals(_calculated.Payout, _savedPayout)
                ? "\n\nThe payout breakdown will be worked out again, so the envelope ticks will be cleared."
                : "";
            if (!Dialogs.Confirm(
                    $"Replace the saved tip sheet for {Display.Period(start, end)} with these results?\n\n" +
                    "The old figures will be overwritten. This can't be undone." + ticks,
                    "Replace saved tip sheet?"))
            {
                return;
            }
        }

        var sheet = new TipSheet
        {
            Id = EditingPeriodId ?? 0,
            StartDate = start,
            EndDate = end,
            Input = _calculated.Input,
            Result = _calculated.Result,
            Payout = _calculated.Payout,
        };

        try
        {
            Database.SaveSheet(sheet);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Saving a tip sheet");
            Dialogs.Error("The tip sheet couldn't be saved.\n\n" + ex.Message);
            return;
        }

        EditingPeriodId = sheet.Id;
        _savedPayout = sheet.Payout;
        _sheetRules = sheet.Input.Rules;
        _sheetPayoutRounding = sheet.Input.PayoutRounding;
        _sheetStaffIds = sheet.Result.Lines.Select(l => l.StaffId).ToHashSet();
        IsSaved = true;
        HasChangesSinceSave = false;
        ClearDraft();
        _main.Payout.ShowCurrent(sheet.Payout, sheet.PeriodText, sheet.Id, saved: true);
        _main.OnSheetsChanged();
        _main.Toast($"Tip sheet for {sheet.PeriodText} saved.");
        RefreshState();
    }

    [RelayCommand]
    private void NewSheet()
    {
        if (ConfirmDiscard("Start a new tip sheet? "))
        {
            StartNew();
        }
    }

    [RelayCommand]
    private void OpenPayout() => _main.GoTo(AppTab.Payout);

    [RelayCommand]
    private void SetEndOfMonth()
    {
        var basis = StartDate ?? DateTime.Today;
        EndDate = new DateTime(basis.Year, basis.Month, DateTime.DaysInMonth(basis.Year, basis.Month));
    }

    [RelayCommand]
    private void AddFixed()
    {
        if (SelectedFixedCandidate is not { } option)
        {
            Dialogs.Info("Choose a person from the list first, then click Add.");
            return;
        }

        AddFixedRow(option.Staff, "", null);
        SelectedFixedCandidate = null;
        RefreshFixedCandidates();
        OnInputChanged();
    }

    // ===== News from other tabs =====

    /// <summary>Staff were added, edited or (de)activated in the Staff tab.</summary>
    public void RefreshStaff()
    {
        _loading = true;
        try
        {
            _staff = Database.GetStaff();
            var byId = _staff.ToDictionary(s => s.Id);
            foreach (var row in FloorRows.Concat(ChefRows))
            {
                if (byId.TryGetValue(row.StaffId, out var s))
                {
                    row.Name = s.Name;
                    row.IsInactive = !s.IsActive;
                }
            }

            foreach (var row in FixedRows)
            {
                if (byId.TryGetValue(row.StaffId, out var s))
                {
                    row.Name = s.Name;
                }
            }

            // Blank rows follow the staff list; rows with hours typed in (or on the saved sheet) are kept.
            RemoveWhere(FloorRows, r => !r.HasValue && !_sheetStaffIds.Contains(r.StaffId) &&
                                        !(byId.TryGetValue(r.StaffId, out var s) && s.IsActive && !s.IsGeneralManager && s.Section == StaffSection.Floor));
            RemoveWhere(ChefRows, r => !r.HasValue && !_sheetStaffIds.Contains(r.StaffId) &&
                                       !(byId.TryGetValue(r.StaffId, out var s) && s.IsActive && s.Section == StaffSection.Chef));
            AddMissingActiveStaff();

            var gm = _staff.FirstOrDefault(s => s.IsActive && s.IsGeneralManager);
            if (GmRow is null && gm is not null)
            {
                GmRow = new GmRowViewModel(gm.Id, gm.Name, OnInputChanged) { Mode = IsEditing ? GmMode.None : GmMode.Automatic };
            }
            else if (GmRow is not null && !IsEditing && (gm is null || gm.Id != GmRow.StaffId))
            {
                GmRow = gm is null ? null : new GmRowViewModel(gm.Id, gm.Name, OnInputChanged);
            }
            else if (GmRow is not null && byId.TryGetValue(GmRow.StaffId, out var current))
            {
                GmRow.Name = current.Name;
            }

            foreach (var s in _staff.Where(s => s.IsActive && s.Section == StaffSection.Static && FixedRows.All(r => r.StaffId != s.Id)))
            {
                AddFixedRow(s, "", null);
            }

            RefreshFixedCandidates();
        }
        finally
        {
            _loading = false;
        }

        UpdateTotals();
    }

    public void OnSheetDeleted(long periodId)
    {
        if (EditingPeriodId != periodId)
        {
            return;
        }

        EditingPeriodId = null;
        _sheetStaffIds = [];
        IsSaved = false;
        HasChangesSinceSave = true;
        RefreshState();
        ScheduleDraft();
    }

    /// <summary>
    /// Tip sheets were imported: a blank new sheet starts again so its start date follows the latest period, and the
    /// date warning is brought up to date otherwise.
    /// </summary>
    public void OnSheetsImported()
    {
        if (!IsEditing && !HasUnsavedWork)
        {
            StartNew();
            return;
        }

        UpdateDateWarning();
    }

    /// <summary>The rules in Settings changed: a new sheet's results must be worked out again.</summary>
    public void OnRulesChanged()
    {
        UpdateHeadings();
        if (!IsEditing && Result is not null && !IsResultStale)
        {
            IsResultStale = true;
            RefreshState();
        }
    }

    // ===== Unfinished tip sheet (draft) =====

    /// <summary>Called when the app closes: keeps anything unsaved for next time.</summary>
    public void FlushDraft()
    {
        _draftTimer.Stop();
        SaveDraft();
    }

    private void ScheduleDraft()
    {
        if (_loading)
        {
            return;
        }

        _draftTimer.Stop();
        _draftTimer.Start();
    }

    private void SaveDraft()
    {
        if (!HasChangesSinceSave)
        {
            ClearDraft();
            return;
        }

        var draft = new Draft
        {
            EditingPeriodId = EditingPeriodId,
            StartDate = StartDate,
            EndDate = EndDate,
            Cash = CashRows.Where(r => !string.IsNullOrWhiteSpace(r.QuantityText)).ToDictionary(r => r.Denomination, r => r.QuantityText),
            Fixed = FixedRows.Select(r => new DraftFixed(r.StaffId, r.AmountText, r.NoteText)).ToList(),
            Hours = FloorRows.Concat(ChefRows).Where(r => r.HasValue).ToDictionary(r => r.StaffId, r => r.HoursText),
            GmMode = GmRow?.Mode,
            GmManual = GmRow?.ManualText,
            NoChefs = NoChefsThisPeriod,
        };

        try
        {
            Database.SetSetting(DraftKey, JsonSerializer.Serialize(draft));
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Saving the unfinished tip sheet");
        }
    }

    private void ClearDraft()
    {
        _draftTimer.Stop();
        try
        {
            Database.SetSetting(DraftKey, null);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Clearing the unfinished tip sheet");
        }
    }

    private void ApplyDraft(Draft draft)
    {
        _loading = true;
        try
        {
            StartDate = draft.StartDate;
            EndDate = draft.EndDate;
            foreach (var row in CashRows)
            {
                row.QuantityText = draft.Cash.GetValueOrDefault(row.Denomination, "");
            }

            FixedRows.Clear();
            foreach (var f in draft.Fixed)
            {
                if (_staff.FirstOrDefault(s => s.Id == f.StaffId) is { } person)
                {
                    AddFixedRow(person, f.Amount, f.Note);
                }
            }

            foreach (var row in FloorRows.Concat(ChefRows))
            {
                row.HoursText = draft.Hours.GetValueOrDefault(row.StaffId, "");
            }

            if (GmRow is not null && draft.GmMode is { } mode)
            {
                GmRow.Mode = mode;
                GmRow.ManualText = draft.GmManual ?? "";
            }

            NoChefsThisPeriod = draft.NoChefs;
            RefreshFixedCandidates();
            if (Result is not null)
            {
                IsResultStale = true;
            }

            HasChangesSinceSave = true;
        }
        finally
        {
            _loading = false;
        }

        UpdateTotals();
        UpdateDateWarning();
        RefreshState();
    }

    // ===== Helpers =====

    private void OnInputChanged()
    {
        if (_loading)
        {
            return;
        }

        UpdateTotals();
        if (Result is not null)
        {
            IsResultStale = true;
        }

        HasChangesSinceSave = true;
        RefreshState();
        ScheduleDraft();
    }

    partial void OnStartDateChanged(DateTime? value) => OnDatesChanged();

    partial void OnEndDateChanged(DateTime? value) => OnDatesChanged();

    partial void OnNoChefsThisPeriodChanged(bool value) => OnInputChanged();

    private void OnDatesChanged()
    {
        OnPropertyChanged(nameof(EditingBanner));
        if (_loading)
        {
            return;
        }

        UpdateDateWarning();
        HasChangesSinceSave = true;
        if (_calculated is not null && !IsSaved)
        {
            _main.Payout.UpdateCurrentLabel(PeriodText);
        }

        RefreshState();
        ScheduleDraft();
    }

    private void UpdateTotals()
    {
        CashTotalText = Display.Money(CashRows.Sum(r => r.Quantity * r.Denomination));
        int pieces = CashRows.Sum(r => r.Quantity);
        CashPiecesText = pieces == 0 ? "Nothing counted yet" : Display.Plural(pieces, "note or coin", "notes and coins");
        FixedTotalText = Display.Money(FixedRows.Sum(r => r.Amount));
        FloorHoursText = $"Total floor hours: {Display.Hours(FloorRows.Sum(r => r.Hours))}";
        ChefHoursText = $"Total chef hours: {Display.Hours(ChefRows.Sum(r => r.Hours))}";
    }

    private void UpdateHeadings()
    {
        var rules = CurrentRules;
        FloorHeading = $"Floor staff · share {Display.Percent(rules.FloorSharePercent)}";
        ChefHeading = $"Chefs · share {Display.Percent(rules.ChefSharePercent)}";
    }

    private void UpdateDateWarning()
    {
        if (StartDate is null || EndDate is null)
        {
            DateWarning = null;
            return;
        }

        var start = DateOnly.FromDateTime(StartDate.Value);
        var end = DateOnly.FromDateTime(EndDate.Value);
        if (end < start)
        {
            DateWarning = "The end date is before the start date.";
            return;
        }

        var overlaps = Database.FindOverlaps(start, end, EditingPeriodId);
        DateWarning = overlaps.Count == 0
            ? null
            : $"These dates overlap the saved tip sheet for {string.Join(" and ", overlaps.Select(o => o.PeriodText))}. You can still save it.";
    }

    private void RefreshState()
    {
        StatusLine = _calculated is null
            ? "Fill in the steps on the left, then click Calculate."
            : IsResultStale
                ? "You've changed something since calculating. Click Calculate again."
                : IsSaved && !HasChangesSinceSave
                    ? "Saved ✓  You'll find this tip sheet in History."
                    : "Calculated. Check the results, then click Save tip sheet.";
        SaveCommand.NotifyCanExecuteChanged();
    }

    private void ClearResult()
    {
        _calculated = null;
        Result = null;
        IsResultStale = false;
        _main.Payout.ClearCurrent();
        RefreshState();
    }

    private bool HasInputErrors() =>
        CashRows.Any(r => r.HasError) ||
        FixedRows.Any(r => r.HasError) ||
        FloorRows.Any(r => r.HasError) ||
        (!NoChefsThisPeriod && ChefRows.Any(r => r.HasError)) ||
        (GmRow?.HasError ?? false);

    private TipSheetInput BuildInput() => new()
    {
        Cash = CashCount.FromQuantities(CashRows.Select(r => r.Quantity).ToArray()),
        FixedAmounts = FixedRows.Where(r => r.Amount > 0)
            .Select(r => new FixedAmountEntry(r.StaffId, r.Name, r.Amount, string.IsNullOrWhiteSpace(r.NoteText) ? null : r.NoteText.Trim()))
            .ToList(),
        FloorStaff = FloorRows.Where(r => r.Hours > 0).Select(r => new HoursEntry(r.StaffId, r.Name, r.Hours)).ToList(),
        Chefs = NoChefsThisPeriod ? [] : ChefRows.Where(r => r.Hours > 0).Select(r => new HoursEntry(r.StaffId, r.Name, r.Hours)).ToList(),
        GeneralManager = GmRow is null
            ? null
            : new GeneralManagerEntry(GmRow.StaffId, GmRow.Name, GmRow.Mode, GmRow.IsManual ? GmRow.ManualAmount : null),
        NoChefsThisPeriod = NoChefsThisPeriod,
        Rules = CurrentRules,
        PayoutRounding = CurrentPayoutRounding,
    };

    private HoursRowViewModel NewHoursRow(StaffMember staff, string hoursText) =>
        new(staff, OnInputChanged) { HoursText = hoursText };

    private FixedAmountRowViewModel AddFixedRow(StaffMember staff, string amountText, string? note)
    {
        var row = new FixedAmountRowViewModel(staff, OnInputChanged, RemoveFixedRow)
        {
            AmountText = amountText,
            NoteText = note ?? "",
        };
        FixedRows.Add(row);
        return row;
    }

    private void RemoveFixedRow(FixedAmountRowViewModel row)
    {
        FixedRows.Remove(row);
        RefreshFixedCandidates();
        OnInputChanged();
    }

    private void RefreshFixedCandidates()
    {
        FixedCandidates.Clear();
        foreach (var s in _staff.Where(s => s.IsActive && FixedRows.All(r => r.StaffId != s.Id)))
        {
            string section = s.IsGeneralManager ? "general manager" : s.Section switch
            {
                StaffSection.Floor => "floor staff",
                StaffSection.Chef => "chef",
                _ => "static amount",
            };
            FixedCandidates.Add(new StaffOption(s, $"{s.Name} ({section})"));
        }
    }

    private void AddMissingActiveStaff()
    {
        bool Shown(long id) => FloorRows.Any(r => r.StaffId == id) || ChefRows.Any(r => r.StaffId == id);
        foreach (var s in _staff.Where(s => s.IsActive && !s.IsGeneralManager && !Shown(s.Id)))
        {
            if (s.Section == StaffSection.Floor)
            {
                InsertSorted(FloorRows, NewHoursRow(s, ""));
            }
            else if (s.Section == StaffSection.Chef)
            {
                InsertSorted(ChefRows, NewHoursRow(s, ""));
            }
        }
    }

    private StaffMember FindStaff(long id, string name, StaffSection section) =>
        _staff.FirstOrDefault(s => s.Id == id) ?? new StaffMember { Id = id, Name = name, Section = section, IsActive = false };

    private static void InsertSorted(ObservableCollection<HoursRowViewModel> rows, HoursRowViewModel row)
    {
        int index = 0;
        while (index < rows.Count && string.Compare(rows[index].Name, row.Name, StringComparison.CurrentCultureIgnoreCase) <= 0)
        {
            index++;
        }

        rows.Insert(index, row);
    }

    private static void RemoveWhere<T>(ObservableCollection<T> items, Func<T, bool> predicate)
    {
        for (int i = items.Count - 1; i >= 0; i--)
        {
            if (predicate(items[i]))
            {
                items.RemoveAt(i);
            }
        }
    }

    private sealed record Calculated(TipSheetInput Input, TipCalculationResult Result, PayoutBreakdown Payout);

    private sealed class Draft
    {
        public long? EditingPeriodId { get; set; }

        public DateTime? StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        public Dictionary<int, string> Cash { get; set; } = [];

        public List<DraftFixed> Fixed { get; set; } = [];

        public Dictionary<long, string> Hours { get; set; } = [];

        public GmMode? GmMode { get; set; }

        public string? GmManual { get; set; }

        public bool NoChefs { get; set; }
    }

    private sealed record DraftFixed(long StaffId, string Amount, string? Note);
}
