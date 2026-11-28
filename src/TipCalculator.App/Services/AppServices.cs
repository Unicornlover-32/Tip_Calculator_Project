using System.IO;
using TipCalculator.Data;
using TipCalculator.Data.Security;

namespace TipCalculator.App.Services;

/// <summary>Shared things every screen needs: the (unlocked) data, dialogs and settings.</summary>
public sealed class AppServices
{
    private AppServices(VaultSession session, TipDatabase database, IDialogService dialogs, AppSettings settings)
    {
        Session = session;
        Database = database;
        Dialogs = dialogs;
        Settings = settings;
    }

    /// <summary>The unlocked data folder: password changes, backups and restores go through here.</summary>
    public VaultSession Session { get; }

    public TipDatabase Database { get; }

    /// <summary>Folder holding the data file, its key, automatic backups and logs.</summary>
    public string DataFolder => Session.Vault.Folder;

    public string AutoBackupFolder => Session.Vault.AutoBackupFolder;

    public string SafetyCopyFolder => Session.Vault.SafetyCopyFolder;

    public IDialogService Dialogs { get; }

    public AppSettings Settings { get; set; }

    /// <summary>Raised when something asks for the app to be locked now (the Lock button).</summary>
    public event Action? LockRequested;

    /// <summary>%LOCALAPPDATA%\TipCalculator — private to the Windows user and never synced.</summary>
    public static string DefaultDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TipCalculator");

    public void RequestLock() => LockRequested?.Invoke();

    /// <summary>Opens (or creates) the encrypted data file and makes today's automatic backup.</summary>
    public static AppServices Create(VaultSession session, IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(session);
        ErrorLog.Folder = Path.Combine(session.Vault.Folder, "Logs");
        var database = session.OpenDatabase();
        database.Initialize();
        var services = new AppServices(session, database, dialogs, database.LoadSettings());
        foreach (string file in session.OldBackupsNotLocked)
        {
            ErrorLog.Write(new IOException("An old, unlocked backup couldn't be locked: " + file), "Locking old backups");
        }

        try
        {
            session.AutoBackup(database);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Automatic backup");
        }

        return services;
    }
}
