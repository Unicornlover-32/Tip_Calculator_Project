using System.IO;
using TipCalculator.Data;

namespace TipCalculator.App.Services;

/// <summary>Shared things every screen needs: the data file, dialogs and settings.</summary>
public sealed class AppServices
{
    private AppServices(TipDatabase database, string dataFolder, IDialogService dialogs, AppSettings settings)
    {
        Database = database;
        DataFolder = dataFolder;
        Dialogs = dialogs;
        Settings = settings;
    }

    public TipDatabase Database { get; }

    /// <summary>Folder holding the data file, automatic backups and logs.</summary>
    public string DataFolder { get; }

    public string AutoBackupFolder => Path.Combine(DataFolder, "Automatic backups");

    public string SafetyCopyFolder => Path.Combine(DataFolder, "Safety copies");

    public IDialogService Dialogs { get; }

    public AppSettings Settings { get; set; }

    /// <summary>%LOCALAPPDATA%\TipCalculator — private to the Windows user and never synced.</summary>
    public static string DefaultDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TipCalculator");

    /// <summary>Opens (or creates) the data file and makes today's automatic backup.</summary>
    public static AppServices Create(string dataFolder, IDialogService dialogs)
    {
        Directory.CreateDirectory(dataFolder);
        ErrorLog.Folder = Path.Combine(dataFolder, "Logs");
        var database = new TipDatabase(Path.Combine(dataFolder, "TipCalculator.db"));
        database.Initialize();
        var services = new AppServices(database, dataFolder, dialogs, database.LoadSettings());
        try
        {
            database.AutoBackup(services.AutoBackupFolder);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Automatic backup");
        }

        return services;
    }
}
