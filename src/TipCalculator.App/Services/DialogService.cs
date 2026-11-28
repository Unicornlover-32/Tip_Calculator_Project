using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace TipCalculator.App.Services;

/// <summary>Messages and file pickers. Behind an interface so screens stay simple.</summary>
public interface IDialogService
{
    /// <summary>Asks "Are you sure?"-style questions. Returns true for Yes.</summary>
    bool Confirm(string message, string title = "Please confirm");

    void Info(string message, string title = "Tip Calculator");

    void Warn(string message, string title = "Please check");

    void Error(string message, string title = "Something went wrong");

    string? SaveFile(string title, string filter, string fileName);

    string? OpenFile(string title, string filter);

    /// <summary>Opens a file or folder in its usual Windows program.</summary>
    void OpenInWindows(string path);
}

public sealed class DialogService : IDialogService
{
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

    public string? SaveFile(string title, string filter, string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            FileName = fileName,
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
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

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
    {
        var owner = Owner;
        return owner is not null
            ? MessageBox.Show(owner, message, title, buttons, image, defaultResult)
            : MessageBox.Show(message, title, buttons, image, defaultResult);
    }
}
