using System.IO;
using System.Windows;
using System.Windows.Input;

namespace TipCalculator.App.Services;

/// <summary>Writes unexpected errors to a log file so problems can be looked into later.</summary>
public static class ErrorLog
{
    public static string? Folder { get; set; }

    public static void Write(Exception exception, string? context = null)
    {
        try
        {
            string folder = Folder ?? Path.Combine(AppServices.DefaultDataFolder, "Logs");
            Directory.CreateDirectory(folder);
            File.AppendAllText(
                Path.Combine(folder, "errors.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never cause a second error.
        }
    }
}

/// <summary>Shows the busy cursor while a calculation or export runs.</summary>
public sealed class WaitCursor : IDisposable
{
    private readonly Cursor? _previous;

    public WaitCursor()
    {
        _previous = Mouse.OverrideCursor;
        if (Application.Current is not null)
        {
            Mouse.OverrideCursor = Cursors.Wait;
        }
    }

    public void Dispose()
    {
        if (Application.Current is not null)
        {
            Mouse.OverrideCursor = _previous;
        }
    }
}
