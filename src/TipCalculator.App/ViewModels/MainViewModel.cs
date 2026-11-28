using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;

namespace TipCalculator.App.ViewModels;

public enum AppTab
{
    TipSheet = 0,
    Payout = 1,
    Staff = 2,
    History = 3,
    Profiles = 4,
    Settings = 5,
}

/// <summary>The main window: owns each tab and passes news between them.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly DispatcherTimer _toastTimer;

    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private string? _toastMessage;

    public MainViewModel(AppServices services)
    {
        Services = services;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastMessage = null;
        };

        Payout = new PayoutViewModel(services, this);
        Staff = new StaffViewModel(services, this);
        History = new HistoryViewModel(services, this);
        Profiles = new ProfilesViewModel(services, this);
        Settings = new SettingsViewModel(services, this);
        TipSheet = new TipSheetViewModel(services, this);
        TipSheet.Initialize();
    }

    public AppServices Services { get; }

    public TipSheetViewModel TipSheet { get; }

    public PayoutViewModel Payout { get; }

    public StaffViewModel Staff { get; }

    public HistoryViewModel History { get; }

    public ProfilesViewModel Profiles { get; }

    public SettingsViewModel Settings { get; }

    public void GoTo(AppTab tab) => SelectedTabIndex = (int)tab;

    /// <summary>Hides everything until the password is typed again (the Lock button in the header).</summary>
    [RelayCommand]
    private void Lock() => Services.RequestLock();

    /// <summary>Shows a short message in the header for a few seconds.</summary>
    public void Toast(string message)
    {
        ToastMessage = message;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public void OnStaffChanged()
    {
        TipSheet.RefreshStaff();
        Profiles.ReloadStaff();
        History.Reload();
    }

    public void OnSheetsChanged()
    {
        History.Reload();
        Profiles.Reload();
        Payout.ReloadSheets();
    }

    /// <summary>Tip sheets (and perhaps new staff) were imported from Excel.</summary>
    public void OnSheetsImported(bool staffAdded)
    {
        if (staffAdded)
        {
            Staff.Reload();
            OnStaffChanged();
        }

        OnSheetsChanged();
        TipSheet.OnSheetsImported();
    }

    public void OnSheetDeleted(long periodId)
    {
        TipSheet.OnSheetDeleted(periodId);
        Payout.OnSheetDeleted(periodId);
        OnSheetsChanged();
    }

    public void OnSettingsChanged() => TipSheet.OnRulesChanged();

    public void OnDataRestored()
    {
        Services.Settings = Services.Database.LoadSettings();
        Settings.Reload();
        Staff.Reload();
        Payout.Reset();
        TipSheet.StartNew();
        Profiles.ReloadStaff();
        OnSheetsChanged();
    }

    /// <summary>Opens a saved tip sheet on the Tip Sheet tab so it can be corrected (brief section 5.7).</summary>
    public void EditSheet(long periodId)
    {
        if (TipSheet.EditingPeriodId == periodId)
        {
            GoTo(AppTab.TipSheet);
            return;
        }

        if (!TipSheet.ConfirmDiscard("Open the saved tip sheet for editing? "))
        {
            return;
        }

        var sheet = Services.Database.GetSheet(periodId);
        if (sheet is null)
        {
            Services.Dialogs.Warn("That tip sheet couldn't be found. It may have been deleted.");
            OnSheetsChanged();
            return;
        }

        TipSheet.LoadForEdit(sheet);
        GoTo(AppTab.TipSheet);
    }

    public void ShowPayoutFor(long periodId)
    {
        Payout.SelectSaved(periodId);
        GoTo(AppTab.Payout);
    }

    public void OnClosing() => TipSheet.FlushDraft();
}
