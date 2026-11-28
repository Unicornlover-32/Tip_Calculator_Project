using System.IO;
using System.Reflection;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;
using TipCalculator.App.Views;
using TipCalculator.Core;
using TipCalculator.Data;
using TipCalculator.Data.Security;

namespace TipCalculator.App.ViewModels;

/// <summary>An entry in the "Lock automatically after" list.</summary>
public sealed record AutoLockOption(int Minutes, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The Settings tab: sharing rules, rounding, password, and backup / restore (brief sections 7 and 8).</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private bool _loading;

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

    [ObservableProperty]
    private AutoLockOption? _autoLock;

    [ObservableProperty]
    private string _passwordText = "";

    public SettingsViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        AutoLockOptions = AppSettings.AutoLockChoices
            .Select(m => new AutoLockOption(m, m == 0 ? "Never" : m == 60 ? "1 hour without use" : $"{m} minutes without use"))
            .ToList();
        Reload();
    }

    public bool HasFloorShareError => FloorShareError is not null;

    public string ChefShareText => TryReadShare(out decimal share, out _)
        ? $"Chefs get the other {Display.Percent(100m - share)}."
        : "";

    public string DataFilePath => _services.Database.DatabasePath;

    public IReadOnlyList<AutoLockOption> AutoLockOptions { get; }

    public string AutoBackupText =>
        "A locked copy of your data is also saved automatically once a day when the app opens (the last 14 days are kept).";

    public string VersionText =>
        $"Tip Calculator {Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.1.0"}";

    public void Reload()
    {
        _loading = true;
        try
        {
            var settings = _services.Settings;
            FloorShareText = InputParser.FormatHours(settings.FloorSharePercent);
            FloorShareError = null;
            GmRounding = settings.GmRounding;
            PayoutRounding = settings.PayoutRounding;
            AutoLock = AutoLockOptions.FirstOrDefault(o => o.Minutes == settings.AutoLockMinutes) ?? AutoLockOptions[1];
            UpdatePasswordText();
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnFloorShareTextChanged(string value) =>
        FloorShareError = TryReadShare(out _, out string? error) ? null : error;

    /// <summary>The lock time is saved as soon as it's chosen.</summary>
    partial void OnAutoLockChanged(AutoLockOption? value)
    {
        if (_loading || value is null || value.Minutes == _services.Settings.AutoLockMinutes)
        {
            return;
        }

        var settings = _services.Settings with { AutoLockMinutes = value.Minutes };
        try
        {
            _services.Database.SaveSettings(settings);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Saving the lock setting");
            _services.Dialogs.Error("The setting couldn't be saved.\n\n" + ex.Message);
            return;
        }

        _services.Settings = settings;
        _main.Toast(value.Minutes == 0 ? "Tip Calculator won't lock itself." : $"Tip Calculator will lock after {value.Label}.");
    }

    [RelayCommand]
    private void SaveRules()
    {
        if (!TryReadShare(out decimal share, out string? error))
        {
            FloorShareError = error;
            return;
        }

        var settings = _services.Settings with { FloorSharePercent = share, GmRounding = GmRounding, PayoutRounding = PayoutRounding };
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

    // ===== Password =====

    [RelayCommand]
    private void ChangePassword()
    {
        if (PasswordWindow.ShowChangePassword(Application.Current?.MainWindow, _services.Session))
        {
            UpdatePasswordText();
            _main.Toast("Your password has been changed.");
        }
    }

    [RelayCommand]
    private void NewRecoveryCode()
    {
        if (PasswordWindow.ShowNewRecoveryCode(Application.Current?.MainWindow, _services.Session))
        {
            _main.Toast("Your new recovery code has been saved.");
        }
    }

    [RelayCommand]
    private void LockNow() => _services.RequestLock();

    // ===== Backups =====

    [RelayCommand]
    private void BackupNow()
    {
        string? path = _services.Dialogs.SaveFile(
            "Back up your tip data",
            $"Tip Calculator backup (*{BackupArchive.Extension})|*{BackupArchive.Extension}",
            $"Tip Calculator backup {DateTime.Now:yyyy-MM-dd}{BackupArchive.Extension}",
            lockedWithPassword: true);
        if (path is null)
        {
            return;
        }

        try
        {
            using (new WaitCursor())
            {
                _services.Session.BackupTo(_services.Database, path);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Backing up");
            _services.Dialogs.Error("The backup couldn't be saved. Please check the USB stick or folder and try again.\n\n" + ex.Message);
            return;
        }

        _services.Dialogs.Info(
            $"Your data has been backed up to:\n{path}\n\nThe backup is locked: it opens with your current password or your recovery code.",
            "Backup saved");
    }

    [RelayCommand]
    private void Restore()
    {
        string? path = _services.Dialogs.OpenFile("Restore from a backup",
            $"Tip Calculator backups (*{BackupArchive.Extension};*.db)|*{BackupArchive.Extension};*.db|All files (*.*)|*.*");
        if (path is null)
        {
            return;
        }

        VaultSession.BackupFile backup;
        try
        {
            backup = _services.Session.OpenBackup(path);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _services.Dialogs.Warn(ex.Message, "Not a backup");
            return;
        }

        using (backup)
        {
            if (backup.NeedsPassword && !_services.Dialogs.AskForPassword(
                    "Open the backup",
                    "This backup was made on another PC (or before Tip Calculator was set up again on this one), so it's locked " +
                    "with a different password. Type the password that was in use when it was made" +
                    (backup.PasswordSetOn is { } set ? $" (it was set on {Display.Date(DateOnly.FromDateTime(set))})" : "") +
                    ", or that PC's recovery code.",
                    _services.Session.Vault,
                    backup.TryUnlock))
            {
                return;
            }

            BackupInfo info;
            try
            {
                using (new WaitCursor())
                {
                    info = backup.Inspect();
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                ErrorLog.Write(ex, "Checking a backup");
                _services.Dialogs.Warn(ex.Message, "This backup can't be used");
                return;
            }

            string contents = $"{Display.Plural(info.StaffCount, "staff member")} and {Display.Plural(info.SheetCount, "tip sheet")}" +
                              (info.LatestEndDate is { } latest ? $" (the latest ends {Display.Date(latest)})" : "");
            string unprotected = backup.IsUnprotected
                ? "\n\nIt was made before passwords were added, so it isn't locked. Once restored, the data will be locked with your password."
                : "";
            if (!_services.Dialogs.Confirm(
                    $"This backup has {contents}.{unprotected}\n\nRestoring will REPLACE all the data in the app with this backup. " +
                    "A safety copy of your current data will be saved first, just in case.\n\nDo you want to restore it?",
                    "Restore from backup"))
            {
                return;
            }

            if (!_main.TipSheet.ConfirmDiscard())
            {
                return;
            }

            string safetyCopy = Path.Combine(_services.SafetyCopyFolder, $"Before restore {DateTime.Now:yyyy-MM-dd HH-mm-ss}{BackupArchive.Extension}");
            try
            {
                using (new WaitCursor())
                {
                    _services.Session.Restore(_services.Database, backup, safetyCopy);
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
                $"The backup has been restored.\n\nA locked copy of the data from before the restore was saved here:\n{safetyCopy}",
                "Backup restored");
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => _services.Dialogs.OpenInWindows(_services.DataFolder);

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        Directory.CreateDirectory(_services.AutoBackupFolder);
        _services.Dialogs.OpenInWindows(_services.AutoBackupFolder);
    }

    /// <summary>Shows when the password was last set (also called after it's reset on the lock screen).</summary>
    public void UpdatePasswordText() =>
        PasswordText = $"Your tip records are locked with your password. It was last set on {Display.Date(DateOnly.FromDateTime(_services.Session.PasswordChanged))}.";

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
