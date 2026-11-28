using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Data;

namespace TipCalculator.App.ViewModels;

public sealed record ProfileRowViewModel(StaffProfileRow Row)
{
    public string PeriodText => Row.PeriodText;

    public string Sections => Row.Sections;

    public string HoursText => Row.Hours == 0 ? "–" : Display.Hours(Row.Hours);

    public string TipsText => Display.Money(Row.Tips);

    public string CashText => Row.CashPaid is { } cash ? Display.Euros(cash) : "–";
}

/// <summary>The Staff Profiles tab: one person's totals and month-by-month history (brief section 5.8, F8).</summary>
public sealed partial class ProfilesViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private StaffProfile? _profile;
    private bool _changingRange;

    [ObservableProperty]
    private StaffOption? _selectedStaff;

    [ObservableProperty]
    private DateTime? _fromDate;

    [ObservableProperty]
    private DateTime? _toDate;

    [ObservableProperty]
    private string _totalHoursText = "–";

    [ObservableProperty]
    private string _totalTipsText = "–";

    [ObservableProperty]
    private string _totalCashText = "–";

    [ObservableProperty]
    private string _periodCountText = "–";

    [ObservableProperty]
    private string _rangeText = "All tip periods";

    [ObservableProperty]
    private string? _emptyText = "Choose a staff member to see their tips.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private bool _canExport;

    public ProfilesViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        ReloadStaff();
    }

    public ObservableCollection<StaffOption> StaffOptions { get; } = [];

    public ObservableCollection<ProfileRowViewModel> Rows { get; } = [];

    public void ReloadStaff()
    {
        long? keep = SelectedStaff?.Staff.Id;
        StaffOptions.Clear();
        foreach (var staff in _services.Database.GetStaff().OrderBy(s => !s.IsActive).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            string label = staff.IsActive ? staff.Name : $"{staff.Name} (inactive)";
            StaffOptions.Add(new StaffOption(staff, $"{label} — {StaffRowViewModel.SectionLabel(staff)}"));
        }

        SelectedStaff = StaffOptions.FirstOrDefault(o => o.Staff.Id == keep);
        Load();
    }

    public void Reload() => Load();

    partial void OnSelectedStaffChanged(StaffOption? value) => Load();

    partial void OnFromDateChanged(DateTime? value)
    {
        if (!_changingRange)
        {
            Load();
        }
    }

    partial void OnToDateChanged(DateTime? value)
    {
        if (!_changingRange)
        {
            Load();
        }
    }

    [RelayCommand]
    private void AllTime() => SetRange(null, null);

    [RelayCommand]
    private void ThisYear() => SetRange(new DateTime(DateTime.Today.Year, 1, 1), new DateTime(DateTime.Today.Year, 12, 31));

    [RelayCommand]
    private void LastYear() => SetRange(new DateTime(DateTime.Today.Year - 1, 1, 1), new DateTime(DateTime.Today.Year - 1, 12, 31));

    [RelayCommand]
    private void Last12Months() => SetRange(DateTime.Today.AddMonths(-12).AddDays(1), DateTime.Today);

    [RelayCommand(CanExecute = nameof(CanExport))]
    private void Export()
    {
        if (_profile is not { } profile)
        {
            return;
        }

        string? path = _services.Dialogs.SaveFile("Export staff profile", "Excel workbook (*.xlsx)|*.xlsx",
            ExportService.SafeFileName($"Tips for {profile.Staff.Name}.xlsx"));
        if (path is null)
        {
            return;
        }

        try
        {
            using (new WaitCursor())
            {
                ExportService.ProfileToExcel(profile, RangeText, path);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Exporting a staff profile");
            _services.Dialogs.Error("The file couldn't be saved. If it's open in another program, close it and try again.\n\n" + ex.Message);
            return;
        }

        if (_services.Dialogs.Confirm(
                $"Saved:\n{path}\n\nExported files aren't locked with your password, so keep this one somewhere private.\n\n" +
                "Do you want to open it now?",
                "Export finished"))
        {
            _services.Dialogs.OpenInWindows(path);
        }
    }

    private void SetRange(DateTime? from, DateTime? to)
    {
        _changingRange = true;
        try
        {
            FromDate = from;
            ToDate = to;
        }
        finally
        {
            _changingRange = false;
        }

        Load();
    }

    private void Load()
    {
        Rows.Clear();
        DateOnly? from = FromDate is { } f ? DateOnly.FromDateTime(f) : null;
        DateOnly? to = ToDate is { } t ? DateOnly.FromDateTime(t) : null;
        RangeText = (from, to) switch
        {
            (null, null) => "All tip periods",
            ({ } a, null) => $"Tip periods ending on or after {Display.Date(a)}",
            (null, { } b) => $"Tip periods ending on or before {Display.Date(b)}",
            ({ } a, { } b) => $"Tip periods ending {Display.Date(a)} – {Display.Date(b)}",
        };

        _profile = SelectedStaff is null ? null : _services.Database.GetStaffProfile(SelectedStaff.Staff.Id, from, to);
        if (_profile is null)
        {
            TotalHoursText = TotalTipsText = TotalCashText = PeriodCountText = "–";
            EmptyText = StaffOptions.Count == 0 ? "No staff yet. Add people in the Staff tab." : "Choose a staff member to see their tips.";
            CanExport = false;
            return;
        }

        foreach (var row in _profile.Rows)
        {
            Rows.Add(new ProfileRowViewModel(row));
        }

        TotalHoursText = Display.Hours(_profile.TotalHours);
        TotalTipsText = Display.Money(_profile.TotalTips);
        TotalCashText = Display.Euros(_profile.TotalCash);
        PeriodCountText = _profile.Rows.Count.ToString(Display.Culture);
        EmptyText = Rows.Count > 0 ? null : $"{_profile.Staff.Name} isn't on any saved tip sheets for these dates.";
        CanExport = Rows.Count > 0;
    }
}
