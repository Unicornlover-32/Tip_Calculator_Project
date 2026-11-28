using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Data;

namespace TipCalculator.App.ViewModels;

/// <summary>The Settings tab: sharing rules, rounding, and backup / restore (brief sections 7 and 8).</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChefShareText))]
    private string _floorShareText = "90";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFloorShareError))]
    private string? _floorShareError;

    [ObservableProperty]
    private GmRounding _gmRounding;

    [ObservableProperty]
    private PayoutRoundingMode _payoutRounding;

    public SettingsViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        Reload();
    }

    public bool HasFloorShareError => FloorShareError is not null;

    public string ChefShareText => TryReadShare(out decimal share, out _)
        ? $"Chefs get the other {Display.Percent(100m - share)}."
        : "";

    public string DataFilePath => _services.Database.DatabasePath;

    public string AutoBackupText =>
        "A copy of your data is also saved automatically once a day when the app opens (the last 14 days are kept).";

    public string VersionText =>
        $"Tip Calculator {Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0"}";

    public void Reload()
    {
        var settings = _services.Settings;
        FloorShareText = InputParser.FormatHours(settings.FloorSharePercent);
        FloorShareError = null;
        GmRounding = settings.GmRounding;
        PayoutRounding = settings.PayoutRounding;
    }

    partial void OnFloorShareTextChanged(string value) =>
        FloorShareError = TryReadShare(out _, out string? error) ? null : error;

    [RelayCommand]
    private void SaveRules()
    {
        if (!TryReadShare(out decimal share, out string? error))
        {
            FloorShareError = error;
            return;
        }

        var settings = new AppSettings { FloorSharePercent = share, GmRounding = GmRounding, PayoutRounding = PayoutRounding };
        try
        {
            _services.Database.SaveSettings(settings);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Saving settings");
            _services.Dialogs.Error("The settings couldn't be saved.\n\n" + ex.Message);
            return;
        }

        _services.Settings = settings;
        _main.OnSettingsChanged();
        _main.Toast("Settings saved. They'll be used for new calculations.");
    }

    [RelayCommand]
    private void RestoreDefaults()
    {
        var defaults = new AppSettings();
        FloorShareText = InputParser.FormatHours(defaults.FloorSharePercent);
        GmRounding = defaults.GmRounding;
        PayoutRounding = defaults.PayoutRounding;
        SaveRules();
    }

    [RelayCommand]
    private void BackupNow()
    {
        string? path = _services.Dialogs.SaveFile(
            "Back up your tip data",
            "Tip Calculator backup (*.db)|*.db",
            $"Tip Calculator backup {DateTime.Now:yyyy-MM-dd}.db");
        if (path is null)
        {
            return;
        }

        try
        {
            using (new WaitCursor())
            {
                _services.Database.BackupTo(path);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Backing up");
            _services.Dialogs.Error("The backup couldn't be saved. Please check the USB stick or folder and try again.\n\n" + ex.Message);
            return;
        }

        _services.Dialogs.Info($"Your data has been backed up to:\n{path}", "Backup saved");
    }

    [RelayCommand]
    private void Restore()
    {
        string? path = _services.Dialogs.OpenFile("Restore from a backup", "Tip Calculator backup (*.db)|*.db|All files (*.*)|*.*");
        if (path is null)
        {
            return;
        }

        BackupInfo info;
        try
        {
            info = TipDatabase.InspectBackup(path);
        }
        catch (InvalidDataException ex)
        {
            _services.Dialogs.Warn(ex.Message, "Not a backup");
            return;
        }

        string contents = $"{Display.Plural(info.StaffCount, "staff member")} and {Display.Plural(info.SheetCount, "tip sheet")}" +
                          (info.LatestEndDate is { } latest ? $" (the latest ends {Display.Date(latest)})" : "");
        if (!_services.Dialogs.Confirm(
                $"This backup has {contents}.\n\nRestoring will REPLACE all the data in the app with this backup. " +
                "A safety copy of your current data will be saved first, just in case.\n\nDo you want to restore it?",
                "Restore from backup"))
        {
            return;
        }

        if (!_main.TipSheet.ConfirmDiscard())
        {
            return;
        }

        string safetyCopy = Path.Combine(_services.SafetyCopyFolder, $"Before restore {DateTime.Now:yyyy-MM-dd HH-mm-ss}.db");
        try
        {
            using (new WaitCursor())
            {
                _services.Database.RestoreFrom(path, safetyCopy);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Restoring a backup");
            _services.Dialogs.Error("The backup couldn't be restored. Your data hasn't been changed.\n\n" + ex.Message);
            return;
        }

        _main.OnDataRestored();
        _services.Dialogs.Info(
            $"The backup has been restored.\n\nA copy of the data from before the restore was saved here:\n{safetyCopy}",
            "Backup restored");
    }

    [RelayCommand]
    private void OpenDataFolder() => _services.Dialogs.OpenInWindows(_services.DataFolder);

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        Directory.CreateDirectory(_services.AutoBackupFolder);
        _services.Dialogs.OpenInWindows(_services.AutoBackupFolder);
    }

    private bool TryReadShare(out decimal share, out string? error)
    {
        if (!InputParser.TryParseHours(FloorShareText, out share, out _) || string.IsNullOrWhiteSpace(FloorShareText) || share > 100m)
        {
            error = "Please enter a percentage between 0 and 100, such as 90.";
            return false;
        }

        error = null;
        return true;
    }
}
