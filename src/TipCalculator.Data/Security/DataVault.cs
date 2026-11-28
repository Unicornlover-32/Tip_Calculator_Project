using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace TipCalculator.Data.Security;

/// <summary>How the data folder is protected at the moment.</summary>
public enum VaultState
{
    /// <summary>Nothing here yet: the first start on this PC. A password has to be chosen.</summary>
    New,

    /// <summary>A data file from before passwords were added. A password has to be chosen, and the file is locked with it.</summary>
    Unprotected,

    /// <summary>Locked with a password.</summary>
    Locked,

    /// <summary>The data file is locked, but its key file is missing or damaged.</summary>
    KeyMissing,
}

/// <summary>
/// The data folder (normally <c>%LOCALAPPDATA%\TipCalculator</c>): the encrypted data file, the key file that the
/// password opens, and the backups. Everything stays on this PC.
/// </summary>
public sealed class DataVault
{
    public const string DatabaseFileName = "TipCalculator.db";
    public const string KeyFileName = "TipCalculator.key";
    public const string AutoBackupFolderName = "Automatic backups";
    public const string SafetyCopyFolderName = "Safety copies";

    /// <summary>Working files start with "~" so anything left by a crash can be tidied away on the next start.</summary>
    private const string WorkingFilePrefix = "~";

    public DataVault(string folder)
        : this(folder, KeyStretching.Standard)
    {
    }

    internal DataVault(string folder, KeyStretching stretching)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = Path.GetFullPath(folder);
        Stretching = stretching;
    }

    public string Folder { get; }

    /// <summary>How much a new password is stretched (always the standard amount in the app).</summary>
    internal KeyStretching Stretching { get; }

    public string DatabasePath => Path.Combine(Folder, DatabaseFileName);

    public string KeyFilePath => Path.Combine(Folder, KeyFileName);

    public string AutoBackupFolder => Path.Combine(Folder, AutoBackupFolderName);

    public string SafetyCopyFolder => Path.Combine(Folder, SafetyCopyFolderName);

    public VaultState State
    {
        get
        {
            if (File.Exists(KeyFilePath))
            {
                return TryLoadKey() is null ? VaultState.KeyMissing : VaultState.Locked;
            }

            return TipDatabase.DetectFile(DatabasePath) switch
            {
                StoredFileKind.Missing => VaultState.New,
                StoredFileKind.PlainDatabase => VaultState.Unprotected,
                _ => VaultState.KeyMissing,
            };
        }
    }

    /// <summary>
    /// Sets the first password: makes the key and either prepares for a new data file or locks the existing one (and
    /// any old backups in the data folder) with it.
    /// </summary>
    public VaultSession CreatePassword(string password)
    {
        if (PasswordRules.Check(password, password) is { } problem)
        {
            throw new ArgumentException(problem, nameof(password));
        }

        if (State is not (VaultState.New or VaultState.Unprotected))
        {
            throw new InvalidOperationException("A password has already been set for this data.");
        }

        Directory.CreateDirectory(Folder);
        var envelope = KeyEnvelope.Create(password, Stretching, out byte[] dataKey, out string recoveryCode);

        // The key is saved before anything is encrypted with it, so the data can never end up locked without a key.
        envelope.Save(KeyFilePath);
        var session = new VaultSession(this, envelope, dataKey) { RecoveryCodeToShow = recoveryCode };
        session.FinishUnlocking();
        return session;
    }

    /// <exception cref="WrongPasswordException">The password isn't right.</exception>
    /// <exception cref="InvalidDataException">The key file is damaged.</exception>
    /// <exception cref="DataKeyMismatchException">The key doesn't open the data file.</exception>
    public VaultSession Unlock(string password)
    {
        var envelope = LoadKey();
        var session = new VaultSession(this, envelope, envelope.Unlock(password));
        session.FinishUnlocking();
        return session;
    }

    /// <summary>For a forgotten password: opens the data with the recovery code and sets a new password.</summary>
    /// <exception cref="WrongPasswordException">The recovery code isn't right.</exception>
    public VaultSession UnlockWithRecoveryCode(string recoveryCode, string newPassword)
    {
        if (PasswordRules.Check(newPassword, newPassword) is { } problem)
        {
            throw new ArgumentException(problem, nameof(newPassword));
        }

        var envelope = LoadKey();
        byte[] dataKey = envelope.UnlockWithRecoveryCode(recoveryCode);
        var updated = envelope.WithPassword(dataKey, newPassword);
        var session = new VaultSession(this, updated, dataKey);
        session.FinishUnlocking();
        updated.Save(KeyFilePath);
        return session;
    }

    /// <summary>
    /// When the key file is missing or damaged: puts back the copy of the key kept in the newest backup in the data
    /// folder. Returns when that backup was made (its password is the one in use then), or null if there isn't one.
    /// </summary>
    public DateTime? TryRecoverKeyFromBackups()
    {
        var backups = new[] { AutoBackupFolder, SafetyCopyFolder }
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*" + BackupArchive.Extension))
            .OrderByDescending(File.GetLastWriteTimeUtc);
        foreach (string backup in backups)
        {
            KeyEnvelope envelope;
            try
            {
                envelope = BackupArchive.ReadEnvelope(backup);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (File.Exists(KeyFilePath))
            {
                File.Move(KeyFilePath, KeyFilePath + ".damaged", overwrite: true);
            }

            envelope.Save(KeyFilePath);
            return File.GetLastWriteTime(backup);
        }

        return null;
    }

    internal KeyEnvelope LoadKey() => KeyEnvelope.Load(KeyFilePath);

    private KeyEnvelope? TryLoadKey()
    {
        try
        {
            return LoadKey();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal string NewWorkingPath(string purpose) =>
        Path.Combine(Folder, $"{WorkingFilePrefix}{purpose}-{Guid.NewGuid():N}.tmp");

    /// <summary>Removes working files left behind if the app was closed or crashed in the middle of something.</summary>
    internal void CleanUpLeftovers()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(Folder, WorkingFilePrefix + "*"))
        {
            WipeAndDelete(file);
        }

        foreach (string file in new[] { Folder, AutoBackupFolder, SafetyCopyFolder }
                     .Where(Directory.Exists)
                     .SelectMany(folder => Directory.GetFiles(folder, "*.partial")))
        {
            WipeAndDelete(file);
        }
    }

    /// <summary>Locks a data file from before passwords were added, in place. The app mustn't be using it.</summary>
    internal void EncryptExistingDatabase(string databasePassword)
    {
        SqliteConnection.ClearAllPools();
        string working = NewWorkingPath("locking");
        string original = NewWorkingPath("unlocked-original");
        try
        {
            TipDatabase.CopyFile(DatabasePath, null, working, readOnlySource: false);
            var before = TipDatabase.CountRows(working, null);
            TipDatabase.ChangeKey(working, null, databasePassword);
            if (!TipDatabase.IsIntact(working, databasePassword) || !SameCounts(before, TipDatabase.CountRows(working, databasePassword)))
            {
                throw new InvalidOperationException("Your tip records couldn't be locked safely, so they haven't been changed.");
            }

            File.Replace(working, DatabasePath, original, ignoreMetadataErrors: true);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            WipeAndDelete(working);
            WipeAndDelete(working + "-journal");
            WipeAndDelete(original);
        }
    }

    /// <summary>Overwrites a file that may hold unencrypted data before deleting it (as far as the disk allows).</summary>
    internal static void WipeAndDelete(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                var zeros = new byte[64 * 1024];
                for (long left = stream.Length; left > 0; left -= zeros.Length)
                {
                    stream.Write(zeros, 0, (int)Math.Min(zeros.Length, left));
                }

                stream.Flush(flushToDisk: true);
            }

            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file that can't be removed now is tried again on the next start.
        }
    }

    private static bool SameCounts(IReadOnlyDictionary<string, long> a, IReadOnlyDictionary<string, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out long count) && count == pair.Value);
}

/// <summary>Unlocked data: everything that needs the data key goes through here. Lives until the app closes.</summary>
public sealed class VaultSession
{
    private readonly byte[] _dataKey;
    private KeyEnvelope _envelope;

    internal VaultSession(DataVault vault, KeyEnvelope envelope, byte[] dataKey)
    {
        Vault = vault;
        _envelope = envelope;
        _dataKey = dataKey;
        DatabasePassword = KeyEnvelope.DatabasePassword(dataKey);
    }

    public DataVault Vault { get; }

    /// <summary>The key the data file is encrypted with (passed to <see cref="TipDatabase"/>).</summary>
    public string DatabasePassword { get; }

    public string KeyId => _envelope.KeyId;

    /// <summary>A new recovery code to show the user once, or null.</summary>
    public string? RecoveryCodeToShow { get; internal set; }

    /// <summary>True if this start locked a data file from before passwords were added.</summary>
    public bool LockedExistingData { get; private set; }

    /// <summary>How many unencrypted backups in the data folder were locked during this start.</summary>
    public int OldBackupsLocked { get; private set; }

    /// <summary>Unencrypted backups in the data folder that couldn't be locked (they are tried again next time).</summary>
    public IReadOnlyList<string> OldBackupsNotLocked { get; private set; } = [];

    public DateTime PasswordChanged => _envelope.PasswordChangedUtc.ToLocalTime();

    public TipDatabase OpenDatabase() => new(Vault.DatabasePath, DatabasePassword);

    public bool CheckPassword(string password)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(_envelope.Unlock(password), _dataKey);
        }
        catch (WrongPasswordException)
        {
            return false;
        }
    }

    /// <exception cref="WrongPasswordException">The current password isn't right.</exception>
    public void ChangePassword(string currentPassword, string newPassword)
    {
        if (!CheckPassword(currentPassword))
        {
            throw new WrongPasswordException("Your current password isn't right.");
        }

        SetPassword(newPassword);
    }

    /// <summary>For a forgotten password while the app is open (on the lock screen).</summary>
    /// <exception cref="WrongPasswordException">The recovery code isn't right.</exception>
    public void ResetPassword(string recoveryCode, string newPassword)
    {
        if (!CryptographicOperations.FixedTimeEquals(_envelope.UnlockWithRecoveryCode(recoveryCode), _dataKey))
        {
            throw new WrongPasswordException("That recovery code isn't right.");
        }

        SetPassword(newPassword);
    }

    /// <summary>Makes a new recovery code; the old one stops working for the data on this PC.</summary>
    /// <exception cref="WrongPasswordException">The current password isn't right.</exception>
    public string CreateNewRecoveryCode(string currentPassword)
    {
        if (!CheckPassword(currentPassword))
        {
            throw new WrongPasswordException("Your current password isn't right.");
        }

        var updated = _envelope.WithNewRecoveryCode(_dataKey, out string code);
        updated.Save(Vault.KeyFilePath);
        _envelope = updated;
        return code;
    }

    // ===== Backups =====

    /// <summary>Saves a backup (<see cref="BackupArchive"/>) of everything to <paramref name="destinationPath"/>.</summary>
    public void BackupTo(TipDatabase database, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(database);
        string working = Vault.NewWorkingPath("backup");
        try
        {
            database.CopyTo(working);
            BackupArchive.Write(working, _envelope, destinationPath);
        }
        finally
        {
            TipDatabase.DeleteWithJournal(working);
        }
    }

    /// <summary>
    /// Makes one automatic backup per day in the data folder and keeps the most recent <paramref name="keep"/>.
    /// Returns the new file, or null if today's backup already exists.
    /// </summary>
    public string? AutoBackup(TipDatabase database, int keep = 14)
    {
        string folder = Vault.AutoBackupFolder;
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"TipCalculator-auto-{DateTime.Now:yyyy-MM-dd}{BackupArchive.Extension}");
        if (File.Exists(path))
        {
            return null;
        }

        BackupTo(database, path);
        foreach (string old in Directory.GetFiles(folder, "TipCalculator-auto-*" + BackupArchive.Extension).OrderDescending().Skip(keep))
        {
            try
            {
                File.Delete(old);
            }
            catch (IOException)
            {
                // An old backup that can't be deleted right now is harmless.
            }
        }

        return path;
    }

    /// <summary>Opens a backup the user picked, ready to be checked and restored.</summary>
    /// <exception cref="InvalidDataException">The file isn't a Tip Calculator backup.</exception>
    public BackupFile OpenBackup(string path)
    {
        switch (TipDatabase.DetectFile(path))
        {
            case StoredFileKind.Missing:
                throw new InvalidDataException("The backup file couldn't be found.");
            case StoredFileKind.PlainDatabase:
                return new BackupFile(this, path, BackupKind.Unprotected, null, null);
            case StoredFileKind.BackupArchive:
                var envelope = BackupArchive.ReadEnvelope(path);
                return new BackupFile(this, path, BackupKind.Archive, envelope, envelope.KeyId == KeyId ? [.. _dataKey] : null);
            default:
                // A copy of this PC's own data file opens with this PC's key.
                try
                {
                    TipDatabase.InspectFile(path, DatabasePassword);
                    return new BackupFile(this, path, BackupKind.DataFile, null, [.. _dataKey]);
                }
                catch (InvalidDataException)
                {
                    throw new InvalidDataException(
                        "This file isn't a Tip Calculator backup, or it's a data file that was locked on another PC. " +
                        "Backups made with “Back up now” end in “.tipbackup”.");
                }
        }
    }

    /// <summary>Replaces all data with a backup's, after saving a safety copy of the current data.</summary>
    public void Restore(TipDatabase database, BackupFile backup, string safetyCopyPath)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(backup);
        string working = backup.PrepareWorkingCopy();
        BackupTo(database, safetyCopyPath);
        database.ReplaceWith(working, DatabasePassword);
    }

    /// <summary>Encrypts an unprotected file, checks the key opens the data file, and locks any old backups.</summary>
    internal void FinishUnlocking()
    {
        Vault.CleanUpLeftovers();
        switch (TipDatabase.DetectFile(Vault.DatabasePath))
        {
            case StoredFileKind.PlainDatabase:
                Vault.EncryptExistingDatabase(DatabasePassword);
                LockedExistingData = true;
                break;
            case StoredFileKind.Missing:
                break; // a new, encrypted file is made when the data is first opened
            default:
                if (!Opens(Vault.DatabasePath, DatabasePassword))
                {
                    throw new DataKeyMismatchException();
                }

                break;
        }

        LockOldBackups();
    }

    /// <summary>Turns unencrypted backups left in the data folder by older versions into locked backups.</summary>
    private void LockOldBackups()
    {
        var failed = new List<string>();
        int locked = 0;
        foreach (string folder in new[] { Vault.AutoBackupFolder, Vault.SafetyCopyFolder }.Where(Directory.Exists))
        {
            foreach (string file in Directory.GetFiles(folder, "*.db"))
            {
                if (TipDatabase.DetectFile(file) != StoredFileKind.PlainDatabase)
                {
                    continue;
                }

                string target = Path.ChangeExtension(file, BackupArchive.Extension);
                if (File.Exists(target))
                {
                    target = Path.Combine(folder, Path.GetFileNameWithoutExtension(file) + " (locked)" + BackupArchive.Extension);
                }

                string working = Vault.NewWorkingPath("old-backup");
                try
                {
                    TipDatabase.CopyFile(file, null, working, readOnlySource: true);
                    TipDatabase.ChangeKey(working, null, DatabasePassword);
                    BackupArchive.Write(working, _envelope, target);
                    File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
                    DataVault.WipeAndDelete(file);
                    locked++;
                }
                catch (Exception ex) when (ex is IOException or SqliteException or InvalidDataException or UnauthorizedAccessException)
                {
                    failed.Add(file);
                }
                finally
                {
                    SqliteConnection.ClearAllPools();
                    DataVault.WipeAndDelete(working);
                }
            }
        }

        OldBackupsLocked += locked;
        OldBackupsNotLocked = failed;
    }

    private void SetPassword(string newPassword)
    {
        if (PasswordRules.Check(newPassword, newPassword) is { } problem)
        {
            throw new ArgumentException(problem, nameof(newPassword));
        }

        var updated = _envelope.WithPassword(_dataKey, newPassword);
        updated.Save(Vault.KeyFilePath);
        _envelope = updated;
    }

    internal static bool Opens(string path, string password)
    {
        try
        {
            TipDatabase.CountRows(path, password);
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    internal enum BackupKind
    {
        Archive,
        Unprotected,
        DataFile,
    }

    /// <summary>A backup picked for restoring. Dispose it to remove the working copy.</summary>
    public sealed class BackupFile : IDisposable
    {
        private readonly VaultSession _session;
        private readonly BackupKind _kind;
        private readonly KeyEnvelope? _envelope;
        private byte[]? _sourceKey;
        private string? _workingCopy;

        internal BackupFile(VaultSession session, string path, BackupKind kind, KeyEnvelope? envelope, byte[]? sourceKey)
        {
            _session = session;
            Path = path;
            _kind = kind;
            _envelope = envelope;
            _sourceKey = sourceKey;
        }

        public string Path { get; }

        /// <summary>Made by a version from before passwords were added, so it isn't locked.</summary>
        public bool IsUnprotected => _kind == BackupKind.Unprotected;

        /// <summary>
        /// The backup is locked with a key from another PC (or from before the data on this PC was set up again):
        /// the password that was in use when it was made, or its recovery code, opens it.
        /// </summary>
        public bool NeedsPassword => _kind == BackupKind.Archive && _sourceKey is null;

        /// <summary>When the backup's password was last set, to help the user remember which one it was.</summary>
        public DateTime? PasswordSetOn => _envelope?.PasswordChangedUtc.ToLocalTime();

        public bool TryUnlock(string passwordOrRecoveryCode)
        {
            if (_envelope is null || !_envelope.TryUnlockWithEither(passwordOrRecoveryCode, out byte[] key))
            {
                return false;
            }

            _sourceKey = key;
            return true;
        }

        /// <summary>Checks the backup and says what's in it.</summary>
        /// <exception cref="InvalidDataException">The backup is damaged or from a newer version.</exception>
        public BackupInfo Inspect() => TipDatabase.InspectFile(PrepareWorkingCopy(), _session.DatabasePassword);

        /// <summary>A copy of the backup in the data folder, locked with this PC's key and brought up to date.</summary>
        internal string PrepareWorkingCopy()
        {
            if (_workingCopy is not null)
            {
                return _workingCopy;
            }

            if (NeedsPassword)
            {
                throw new InvalidOperationException("The backup's password is needed first.");
            }

            string working = _session.Vault.NewWorkingPath("restore");
            try
            {
                switch (_kind)
                {
                    case BackupKind.Unprotected:
                        TipDatabase.CopyFile(Path, null, working, readOnlySource: true);
                        TipDatabase.InspectFile(working, null);
                        TipDatabase.ChangeKey(working, null, _session.DatabasePassword);
                        break;
                    case BackupKind.DataFile:
                        TipDatabase.CopyFile(Path, _session.DatabasePassword, working, readOnlySource: true);
                        break;
                    default:
                        BackupArchive.ExtractDatabase(Path, working);
                        string backupPassword = KeyEnvelope.DatabasePassword(_sourceKey!);
                        if (!Opens(working, backupPassword))
                        {
                            throw new InvalidDataException("This backup is damaged: its data can't be opened with its key.");
                        }

                        if (backupPassword != _session.DatabasePassword)
                        {
                            TipDatabase.ChangeKey(working, backupPassword, _session.DatabasePassword);
                        }

                        break;
                }

                var copy = new TipDatabase(working, _session.DatabasePassword);
                var info = TipDatabase.InspectFile(working, _session.DatabasePassword);
                if (info.SchemaVersion > TipDatabase.SchemaVersion)
                {
                    throw new InvalidDataException(
                        "This backup was made by a newer version of Tip Calculator. Please install the latest version first.");
                }

                copy.Initialize();
                SqliteConnection.ClearAllPools();
            }
            catch (SqliteException ex)
            {
                Discard(working);
                throw new InvalidDataException("This backup is damaged, so it can't be restored.", ex);
            }
            catch
            {
                Discard(working);
                throw;
            }

            _workingCopy = working;
            return working;
        }

        public void Dispose()
        {
            if (_workingCopy is not null)
            {
                Discard(_workingCopy);
                _workingCopy = null;
            }

            if (_sourceKey is not null)
            {
                CryptographicOperations.ZeroMemory(_sourceKey);
            }
        }

        private static void Discard(string working)
        {
            SqliteConnection.ClearAllPools();
            DataVault.WipeAndDelete(working);
            DataVault.WipeAndDelete(working + "-journal");
        }
    }
}

/// <summary>The password is right, but the data file can't be opened with the key (it may be damaged or replaced).</summary>
public sealed class DataKeyMismatchException()
    : Exception("Your password is right, but the data file can't be opened with it. It may be damaged, or it may have been replaced by a file from another PC.");
