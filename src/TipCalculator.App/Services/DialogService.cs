using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using TipCalculator.App.Views;
using TipCalculator.Data.Security;

namespace TipCalculator.App.Services;

/// <summary>Messages and file pickers. Behind an interface so screens stay simple.</summary>
public interface IDialogService
{
    /// <summary>Asks "Are you sure?"-style questions. Returns true for Yes.</summary>
    bool Confirm(string message, string title = "Please confirm");

    void Info(string message, string title = "Tip Calculator");

    void Warn(string message, string title = "Please check");

    void Error(string message, string title = "Something went wrong");

    /// <summary>
    /// Asks where to save a file. Warns (and asks again) if the folder is synced to the internet by OneDrive or similar.
    /// <paramref name="lockedWithPassword"/> is true for backups, which are encrypted.
    /// </summary>
    string? SaveFile(string title, string filter, string fileName, bool lockedWithPassword = false);

    string? OpenFile(string title, string filter);

    /// <summary>Lets the user pick one or more files. Empty if they cancel.</summary>
    IReadOnlyList<string> OpenFiles(string title, string filter);

    /// <summary>Asks for a password or recovery code until <paramref name="tryPassword"/> accepts one. False if cancelled.</summary>
    bool AskForPassword(string title, string message, DataVault vault, Func<string, bool> tryPassword);

    /// <summary>Opens a file or folder in its usual Windows program.</summary>
    void OpenInWindows(string path);
}

public sealed class DialogService : IDialogService
{
    /// <summary>The folder last saved to, so the next save starts there (for this session only).</summary>
    private static string? _lastSaveFolder;

    private static Window? Owner =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public bool Confirm(string message, string title = "Please confirm") =>
        Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public void Info(string message, string title = "Tip Calculator") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);

    public void Warn(string message, string title = "Please check") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);

    public void Error(string message, string title = "Something went wrong") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK);

    public string? SaveFile(string title, string filter, string fileName, bool lockedWithPassword = false)
    {
        while (true)
        {
            var dialog = new SaveFileDialog
            {
                Title = title,
                Filter = filter,
                FileName = fileName,
                AddExtension = true,
                OverwritePrompt = true,
            };
            if (StartFolder() is { } folder)
            {
                dialog.InitialDirectory = folder;
            }

            if (dialog.ShowDialog(Owner) != true)
            {
                return null;
            }

            string path = dialog.FileName;
            _lastSaveFolder = Path.GetDirectoryName(path);
            if (CloudFolders.SyncedBy(path) is not { } service || ConfirmCloud(service, lockedWithPassword))
            {
                return path;
            }

            fileName = Path.GetFileName(path);
        }
    }

    public string? OpenFile(string title, string filter)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false,
        };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public IReadOnlyList<string> OpenFiles(string title, string filter)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = true,
        };
        return dialog.ShowDialog(Owner) == true ? dialog.FileNames : [];
    }

    public bool AskForPassword(string title, string message, DataVault vault, Func<string, bool> tryPassword) =>
        PasswordWindow.AskPassword(Owner, vault, title, message, tryPassword);

    public void OpenInWindows(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Opening " + path);
            Warn($"Windows couldn't open this:\n{path}");
        }
    }

    private bool ConfirmCloud(string service, bool lockedWithPassword) => Confirm(
        $"This folder is kept in sync by {service}, so the file would be copied to the internet.\n\n" +
        (lockedWithPassword
            ? "The backup is locked with your password, but it's safest to keep backups on a USB stick or on this PC."
            : "Tip records include everyone's names and pay, so it's safer to save them on this PC or a USB stick.") +
        "\n\nTip Calculator itself never sends anything online.\n\nSave it here anyway? Choose No to pick another folder.",
        "Folder synced to the internet");

    /// <summary>Where a save starts: the last folder used, or Documents if that isn't synced to the internet.</summary>
    private static string? StartFolder()
    {
        if (_lastSaveFolder is { } last && Directory.Exists(last))
        {
            return last;
        }

        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return CloudFolders.SyncedBy(documents) is null ? documents : null;
    }

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
    {
        var owner = Owner;
        return owner is not null
            ? MessageBox.Show(owner, message, title, buttons, image, defaultResult)
            : MessageBox.Show(message, title, buttons, image, defaultResult);
    }
}
