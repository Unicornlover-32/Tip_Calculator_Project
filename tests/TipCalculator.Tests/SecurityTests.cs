using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;
using TipCalculator.Data.Security;

namespace TipCalculator.Tests;

/// <summary>The password, recovery code and encrypted data file, and backups that carry their own key.</summary>
public sealed class SecurityTests : IDisposable
{
    private const string Password = "red bikes on friday";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TipCalculatorSecurityTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // ===== Key file =====

    [Fact]
    public void The_password_or_the_recovery_code_opens_the_key()
    {
        var envelope = KeyEnvelope.Create(Password, KeyStretching.Fast, out byte[] key, out string code);

        Assert.Equal(key, envelope.Unlock(Password));
        Assert.Equal(key, envelope.UnlockWithRecoveryCode(code));
        Assert.Equal(key, envelope.UnlockWithRecoveryCode(code.Replace("-", " ").ToLowerInvariant()));
        Assert.Throws<WrongPasswordException>(() => envelope.Unlock("red bikes on Friday"));
        Assert.Throws<WrongPasswordException>(() => envelope.Unlock(""));
        Assert.Throws<WrongPasswordException>(() => envelope.UnlockWithRecoveryCode(RecoveryCode.Generate()));
        Assert.Throws<WrongPasswordException>(() => envelope.UnlockWithRecoveryCode("not a code"));
        Assert.Equal(32, key.Length);
    }

    [Fact]
    public void The_app_stretches_passwords_600000_times()
    {
        var envelope = KeyEnvelope.Create(Password, out byte[] key, out _);

        Assert.Equal(600_000, envelope.Password.Iterations);
        Assert.Equal(100_000, envelope.Recovery.Iterations);
        Assert.Equal(600_000, envelope.WithPassword(key, "a new password").Password.Iterations);
        Assert.Equal(KeyStretching.Standard, new DataVault(Folder("standard")).Stretching);
    }

    [Fact]
    public void Changing_the_password_keeps_the_key_and_the_recovery_code()
    {
        var envelope = KeyEnvelope.Create(Password, KeyStretching.Fast, out byte[] key, out string code);

        var changed = envelope.WithPassword(key, "a brand new password");

        Assert.Equal(envelope.KeyId, changed.KeyId);
        Assert.Equal(key, changed.Unlock("a brand new password"));
        Assert.Equal(key, changed.UnlockWithRecoveryCode(code));
        Assert.Throws<WrongPasswordException>(() => changed.Unlock(Password));
    }

    [Fact]
    public void A_new_recovery_code_replaces_the_old_one()
    {
        var envelope = KeyEnvelope.Create(Password, KeyStretching.Fast, out byte[] key, out string oldCode);

        var changed = envelope.WithNewRecoveryCode(key, out string newCode);

        Assert.NotEqual(oldCode, newCode);
        Assert.Equal(key, changed.UnlockWithRecoveryCode(newCode));
        Assert.Equal(key, changed.Unlock(Password));
        Assert.Throws<WrongPasswordException>(() => changed.UnlockWithRecoveryCode(oldCode));
    }

    [Fact]
    public void The_key_file_holds_nothing_readable_and_rejects_tampering()
    {
        var envelope = KeyEnvelope.Create(Password, KeyStretching.Fast, out byte[] key, out string code);
        string json = envelope.ToJson();

        Assert.DoesNotContain("red bikes", json);
        Assert.DoesNotContain(RecoveryCode.Normalize(code)!, json);
        Assert.DoesNotContain(Convert.ToHexString(key), json);
        Assert.DoesNotContain(Convert.ToBase64String(key), json);
        Assert.Equal(key, KeyEnvelope.FromJson(json).Unlock(Password));

        // Changing any part of a locked key makes it unusable rather than giving a wrong key.
        Assert.Contains(envelope.Password.Ciphertext, json); // base64 is written as it is, not escaped
        foreach (var wrapped in new[]
                 {
                     envelope.Password with { Ciphertext = Flip(envelope.Password.Ciphertext) },
                     envelope.Password with { Tag = Flip(envelope.Password.Tag) },
                     envelope.Password with { Salt = Flip(envelope.Password.Salt) },
                     envelope.Password with { Nonce = Flip(envelope.Password.Nonce) },
                 })
        {
            var tampered = new KeyEnvelope { KeyId = envelope.KeyId, Password = wrapped, Recovery = envelope.Recovery };
            Assert.Throws<WrongPasswordException>(() => KeyEnvelope.FromJson(tampered.ToJson()).Unlock(Password));
        }

        var otherKeyId = new KeyEnvelope { KeyId = new string('0', 32), Password = envelope.Password, Recovery = envelope.Recovery };
        Assert.Throws<WrongPasswordException>(() => otherKeyId.Unlock(Password));
        Assert.Throws<InvalidDataException>(() => KeyEnvelope.FromJson("{ not json"));
        Assert.Throws<InvalidDataException>(() => KeyEnvelope.FromJson(json.Replace("\"version\": 1", "\"version\": 9")));
        Assert.Throws<InvalidDataException>(() => KeyEnvelope.FromJson(json.Replace("\"iterations\": 10000", "\"iterations\": 5")));

        static string Flip(string base64)
        {
            byte[] bytes = Convert.FromBase64String(base64);
            bytes[0] ^= 1;
            return Convert.ToBase64String(bytes);
        }
    }

    [Fact]
    public void Recovery_codes_are_easy_to_copy_and_type_back()
    {
        string code = RecoveryCode.Generate();

        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{5}(-[0-9A-HJKMNP-TV-Z]{5}){4}$", code);
        Assert.NotEqual(code, RecoveryCode.Generate());
        Assert.Equal(RecoveryCode.Normalize(code), RecoveryCode.Normalize(" " + code.ToLowerInvariant().Replace("-", "  ") + " "));
        Assert.Equal("0123456789ABCDEFGHJKMNPQ1", RecoveryCode.Normalize("O1234-56789-ABCDE-FGHJK-MNPQL"));
        Assert.Null(RecoveryCode.Normalize("12345"));
        Assert.Null(RecoveryCode.Normalize("UUUUU-UUUUU-UUUUU-UUUUU-UUUUU"));
        Assert.Null(RecoveryCode.Normalize(null));
    }

    [Theory]
    [InlineData("", "", false)]
    [InlineData("short", "short", false)]
    [InlineData("        ", "        ", false)]
    [InlineData("long enough", "long enougH", false)]
    [InlineData("long enough", "long enough", true)]
    public void New_passwords_need_8_characters_typed_twice(string password, string confirmation, bool ok) =>
        Assert.Equal(ok, PasswordRules.Check(password, confirmation) is null);

    // ===== Data folder =====

    [Fact]
    public void A_new_data_folder_gets_a_password_and_an_encrypted_data_file()
    {
        var vault = new DataVault(Folder("new"), KeyStretching.Fast);
        Assert.Equal(VaultState.New, vault.State);

        var session = vault.CreatePassword(Password);
        var db = Open(session);
        db.AddStaff(new StaffMember { Name = "Mary O'Brien", Section = StaffSection.Floor });

        Assert.Equal(VaultState.Locked, vault.State);
        Assert.NotNull(session.RecoveryCodeToShow);
        Assert.False(session.LockedExistingData);
        Assert.Equal(StoredFileKind.Other, TipDatabase.DetectFile(vault.DatabasePath)); // not a readable SQLite file
        Assert.False(ContainsText(vault.DatabasePath, "Mary O'Brien"));
        Assert.Throws<InvalidDataException>(() => TipDatabase.InspectFile(vault.DatabasePath, null));
        Assert.Throws<InvalidDataException>(() => TipDatabase.InspectFile(vault.DatabasePath, "the wrong key"));
        Assert.Throws<InvalidOperationException>(() => vault.CreatePassword("another password"));
    }

    [Fact]
    public void The_data_opens_again_with_the_password_but_not_without_it()
    {
        var vault = new DataVault(Folder("unlock"), KeyStretching.Fast);
        var first = vault.CreatePassword(Password);
        Open(first).AddStaff(new StaffMember { Name = "Sean", Section = StaffSection.Floor });
        SqliteConnection.ClearAllPools();

        Assert.Throws<WrongPasswordException>(() => vault.Unlock("not the password"));
        var again = vault.Unlock(Password);

        Assert.Null(again.RecoveryCodeToShow);
        Assert.Equal(first.DatabasePassword, again.DatabasePassword);
        Assert.Equal("Sean", Assert.Single(Open(again).GetStaff()).Name);
        Assert.True(again.CheckPassword(Password));
        Assert.False(again.CheckPassword(Password.ToUpperInvariant()));
    }

    [Fact]
    public void A_forgotten_password_is_replaced_with_the_recovery_code()
    {
        var vault = new DataVault(Folder("forgot"), KeyStretching.Fast);
        var first = vault.CreatePassword(Password);
        string code = first.RecoveryCodeToShow!;
        Open(first).AddStaff(new StaffMember { Name = "Aoife", Section = StaffSection.Floor });
        SqliteConnection.ClearAllPools();

        Assert.Throws<WrongPasswordException>(() => vault.UnlockWithRecoveryCode(RecoveryCode.Generate(), "my new password"));
        Assert.Throws<ArgumentException>(() => vault.UnlockWithRecoveryCode(code, "short"));
        var session = vault.UnlockWithRecoveryCode(code.ToLowerInvariant(), "my new password");

        Assert.Equal("Aoife", Assert.Single(Open(session).GetStaff()).Name);
        Assert.Throws<WrongPasswordException>(() => vault.Unlock(Password));
        Assert.NotNull(vault.Unlock("my new password"));
        Assert.NotNull(vault.UnlockWithRecoveryCode(code, "and another one")); // the code keeps working
    }

    [Fact]
    public void The_password_can_be_changed_and_a_new_recovery_code_made()
    {
        var vault = new DataVault(Folder("change"), KeyStretching.Fast);
        var session = vault.CreatePassword(Password);
        string oldCode = session.RecoveryCodeToShow!;

        Assert.Throws<WrongPasswordException>(() => session.ChangePassword("wrong", "something new"));
        session.ChangePassword(Password, "something new");
        Assert.Throws<WrongPasswordException>(() => session.CreateNewRecoveryCode(Password));
        string newCode = session.CreateNewRecoveryCode("something new");
        SqliteConnection.ClearAllPools();

        Assert.Throws<WrongPasswordException>(() => vault.Unlock(Password));
        Assert.NotNull(vault.Unlock("something new"));
        Assert.Throws<WrongPasswordException>(() => vault.UnlockWithRecoveryCode(oldCode, "third password"));
        Assert.NotNull(vault.UnlockWithRecoveryCode(newCode, "third password"));
    }

    [Fact]
    public void The_lock_screen_can_reset_the_password_with_the_recovery_code()
    {
        var vault = new DataVault(Folder("lockscreen"), KeyStretching.Fast);
        var session = vault.CreatePassword(Password);

        Assert.Throws<WrongPasswordException>(() => session.ResetPassword(RecoveryCode.Generate(), "brand new one"));
        session.ResetPassword(session.RecoveryCodeToShow!, "brand new one");

        Assert.True(session.CheckPassword("brand new one"));
        Assert.False(session.CheckPassword(Password));
    }

    [Fact]
    public void Data_and_backups_from_before_passwords_are_locked_on_the_first_start()
    {
        string folder = Folder("upgrade");
        var vault = new DataVault(folder, KeyStretching.Fast);
        MakeVersion1Data(vault.DatabasePath);
        Directory.CreateDirectory(vault.AutoBackupFolder);
        Directory.CreateDirectory(vault.SafetyCopyFolder);
        string oldAuto = Path.Combine(vault.AutoBackupFolder, "TipCalculator-auto-2026-11-01.db");
        string oldSafety = Path.Combine(vault.SafetyCopyFolder, "Before restore 2026-10-02 10-00-00.db");
        File.Copy(vault.DatabasePath, oldAuto);
        File.Copy(vault.DatabasePath, oldSafety);
        File.WriteAllText(Path.Combine(vault.AutoBackupFolder, "TipCalculator-auto-2026-11-02.db.partial"), "half a copy");
        Assert.Equal(VaultState.Unprotected, vault.State);

        var session = vault.CreatePassword(Password);

        Assert.True(session.LockedExistingData);
        Assert.Equal(2, session.OldBackupsLocked);
        Assert.Empty(session.OldBackupsNotLocked);
        Assert.Equal(VaultState.Locked, vault.State);
        Assert.Equal(StoredFileKind.Other, TipDatabase.DetectFile(vault.DatabasePath));
        Assert.False(ContainsText(vault.DatabasePath, "Mary"));
        Assert.DoesNotContain(Directory.GetFiles(folder, "*.db", SearchOption.AllDirectories), f => !f.EndsWith(DataVault.DatabaseFileName));
        Assert.Empty(Directory.GetFiles(folder, "*.partial", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(folder, "~*"));
        Assert.True(File.Exists(Path.ChangeExtension(oldAuto, BackupArchive.Extension)));
        Assert.True(File.Exists(Path.ChangeExtension(oldSafety, BackupArchive.Extension)));

        var db = Open(session);
        Assert.Equal(["Mary", "Sean"], db.GetStaff().Select(s => s.Name));
        var sheet = db.GetSheet(Assert.Single(db.GetPeriods()).Id)!;
        Assert.Equal(100m, sheet.Result.Total);
        Assert.Equal(PayoutRoundingMode.ChefsUpFloorDown, db.LoadSettings().PayoutRounding);

        // The locked old backup can still be restored.
        db.AddStaff(new StaffMember { Name = "Added later", Section = StaffSection.Chef });
        using var backup = session.OpenBackup(Path.ChangeExtension(oldAuto, BackupArchive.Extension));
        Assert.False(backup.NeedsPassword);
        Assert.Equal(2, backup.Inspect().StaffCount);
    }

    [Fact]
    public void Locking_carries_on_after_a_crash_half_way()
    {
        var vault = new DataVault(Folder("resume"), KeyStretching.Fast);
        MakeVersion1Data(vault.DatabasePath);

        // As if the app closed straight after saving the key but before locking the data file.
        var envelope = KeyEnvelope.Create(Password, KeyStretching.Fast, out _, out _);
        envelope.Save(vault.KeyFilePath);
        File.WriteAllText(Path.Combine(vault.Folder, "~locking-123.tmp"), "left over");
        Assert.Equal(VaultState.Locked, vault.State);

        var session = vault.Unlock(Password);

        Assert.True(session.LockedExistingData);
        Assert.Equal(StoredFileKind.Other, TipDatabase.DetectFile(vault.DatabasePath));
        Assert.Equal(2, Open(session).GetStaff().Count);
        Assert.Empty(Directory.GetFiles(vault.Folder, "~*"));
    }

    [Fact]
    public void A_missing_key_file_is_put_back_from_the_automatic_backups()
    {
        var vault = new DataVault(Folder("missing-key"), KeyStretching.Fast);
        var session = vault.CreatePassword(Password);
        var db = Open(session);
        db.AddStaff(new StaffMember { Name = "Luke", Section = StaffSection.Floor });
        Assert.NotNull(session.AutoBackup(db));
        SqliteConnection.ClearAllPools();
        File.Delete(vault.KeyFilePath);

        Assert.Equal(VaultState.KeyMissing, vault.State);
        Assert.NotNull(vault.TryRecoverKeyFromBackups());
        Assert.Equal(VaultState.Locked, vault.State);
        Assert.Equal("Luke", Assert.Single(Open(vault.Unlock(Password)).GetStaff()).Name);
    }

    [Fact]
    public void A_damaged_key_file_with_no_backups_is_reported()
    {
        var vault = new DataVault(Folder("damaged-key"), KeyStretching.Fast);
        Open(vault.CreatePassword(Password)).AddStaff(new StaffMember { Name = "Luke", Section = StaffSection.Floor });
        SqliteConnection.ClearAllPools();
        File.WriteAllText(vault.KeyFilePath, "{ damaged");

        Assert.Equal(VaultState.KeyMissing, vault.State);
        Assert.Null(vault.TryRecoverKeyFromBackups());
        Assert.Throws<InvalidDataException>(() => vault.Unlock(Password));
    }

    [Fact]
    public void A_data_file_from_another_pc_is_not_opened_with_this_key()
    {
        var here = new DataVault(Folder("here"), KeyStretching.Fast);
        Open(here.CreatePassword(Password)).AddStaff(new StaffMember { Name = "Here", Section = StaffSection.Floor });
        var there = new DataVault(Folder("there"), KeyStretching.Fast);
        Open(there.CreatePassword(Password)).AddStaff(new StaffMember { Name = "There", Section = StaffSection.Floor });
        SqliteConnection.ClearAllPools();
        File.Copy(there.DatabasePath, here.DatabasePath, overwrite: true);

        Assert.Throws<DataKeyMismatchException>(() => here.Unlock(Password));
    }

    // ===== Backups =====

    [Fact]
    public void A_backup_is_locked_and_restores_on_the_same_pc_without_a_password()
    {
        var vault = new DataVault(Folder("backup"), KeyStretching.Fast);
        var session = vault.CreatePassword(Password);
        var db = Open(session);
        SaveSheet(db);
        string backup = Path.Combine(_root, "usb", "backup" + BackupArchive.Extension);

        session.BackupTo(db, backup);
        db.AddStaff(new StaffMember { Name = "Added after the backup", Section = StaffSection.Floor });

        Assert.Equal(StoredFileKind.BackupArchive, TipDatabase.DetectFile(backup));
        Assert.False(ContainsText(backup, "Mary"));
        using (var zip = ZipFile.OpenRead(backup))
        {
            Assert.Equal(["Tip Calculator backup.json", "TipCalculator.db", "TipCalculator.key"],
                zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        }

        using var file = session.OpenBackup(backup);
        Assert.False(file.NeedsPassword);
        Assert.False(file.IsUnprotected);
        var info = file.Inspect();
        Assert.Equal(2, info.StaffCount);
        Assert.Equal(1, info.SheetCount);

        string safety = Path.Combine(vault.SafetyCopyFolder, "Before restore" + BackupArchive.Extension);
        session.Restore(db, file, safety);

        Assert.Equal(2, db.GetStaff().Count);
        Assert.Equal(StoredFileKind.BackupArchive, TipDatabase.DetectFile(safety));
        using var safetyFile = session.OpenBackup(safety);
        Assert.Equal(3, safetyFile.Inspect().StaffCount);
    }

    [Fact]
    public void A_backup_from_another_pc_needs_its_password_or_recovery_code()
    {
        var old = new DataVault(Folder("old-pc"), KeyStretching.Fast);
        var oldSession = old.CreatePassword("the old pc password");
        string oldCode = oldSession.RecoveryCodeToShow!;
        var oldDb = Open(oldSession);
        SaveSheet(oldDb);
        string backup = Path.Combine(_root, "usb", "from old pc" + BackupArchive.Extension);
        oldSession.BackupTo(oldDb, backup);

        var fresh = new DataVault(Folder("new-pc"), KeyStretching.Fast);
        var session = fresh.CreatePassword(Password);
        var db = Open(session);

        foreach (string secret in new[] { "the old pc password", oldCode })
        {
            using var file = session.OpenBackup(backup);
            Assert.True(file.NeedsPassword);
            Assert.Throws<InvalidOperationException>(() => file.Inspect());
            Assert.False(file.TryUnlock(Password));
            Assert.True(file.TryUnlock(secret));
            Assert.Equal(2, file.Inspect().StaffCount);
            session.Restore(db, file, Path.Combine(fresh.SafetyCopyFolder, $"safety-{Guid.NewGuid():N}" + BackupArchive.Extension));
        }

        Assert.Equal(["Mary", "Sean"], db.GetStaff().Select(s => s.Name));
        SqliteConnection.ClearAllPools();
        Assert.Equal(2, Open(fresh.Unlock(Password)).GetStaff().Count); // now locked with this PC's password
        Assert.Throws<WrongPasswordException>(() => fresh.Unlock("the old pc password"));
    }

    [Fact]
    public void An_old_unlocked_backup_can_be_restored_and_is_brought_up_to_date()
    {
        var vault = new DataVault(Folder("restore-v1"), KeyStretching.Fast);
        var session = vault.CreatePassword(Password);
        var db = Open(session);
        string old = Path.Combine(_root, "usb", "Tip Calculator backup 2026-09-01.db");
        MakeVersion1Data(old);

        using var file = session.OpenBackup(old);
        Assert.True(file.IsUnprotected);
        Assert.False(file.NeedsPassword);
        Assert.Equal(TipDatabase.SchemaVersion, file.Inspect().SchemaVersion);
        session.Restore(db, file, Path.Combine(vault.SafetyCopyFolder, "safety" + BackupArchive.Extension));

        Assert.Equal(2, db.GetStaff().Count);
        Assert.Equal(PayoutRoundingMode.ChefsUpFloorDown, db.LoadSettings().PayoutRounding);
        Assert.Equal(StoredFileKind.PlainDatabase, TipDatabase.DetectFile(old)); // the user's file is left as it was
        Assert.Equal(StoredFileKind.Other, TipDatabase.DetectFile(vault.DatabasePath));
    }

    [Fact]
    public void A_copy_of_this_pcs_data_file_can_be_restored()
    {
        var vault = new DataVault(Folder("raw-copy"), KeyStretching.Fast);
        var session = vault.CreatePassword(Password);
        var db = Open(session);
        SaveSheet(db);
        string copy = Path.Combine(_root, "usb", "copy of TipCalculator.db");
        db.CopyTo(copy);
        db.AddStaff(new StaffMember { Name = "Later", Section = StaffSection.Floor });

        using var file = session.OpenBackup(copy);
        Assert.False(file.NeedsPassword);
        session.Restore(db, file, Path.Combine(vault.SafetyCopyFolder, "safety" + BackupArchive.Extension));

        Assert.Equal(2, db.GetStaff().Count);
    }

    [Fact]
    public void Files_that_are_not_backups_are_rejected()
    {
        var session = new DataVault(Folder("reject"), KeyStretching.Fast).CreatePassword(Password);
        string text = Path.Combine(_root, "notes.db");
        File.WriteAllText(text, "These are not tip records.");
        string zip = Path.Combine(_root, "photos" + BackupArchive.Extension);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("photo.jpg");
        }

        Assert.Throws<InvalidDataException>(() => session.OpenBackup(text));
        Assert.Throws<InvalidDataException>(() => session.OpenBackup(zip));
        Assert.Throws<InvalidDataException>(() => session.OpenBackup(Path.Combine(_root, "missing" + BackupArchive.Extension)));
    }

    [Fact]
    public void Automatic_backups_run_once_a_day_and_the_last_14_are_kept()
    {
        var vault = new DataVault(Folder("auto"), KeyStretching.Fast);
        var session = vault.CreatePassword(Password);
        var db = Open(session);
        Directory.CreateDirectory(vault.AutoBackupFolder);
        for (int day = 1; day <= 20; day++)
        {
            File.WriteAllText(Path.Combine(vault.AutoBackupFolder, $"TipCalculator-auto-2020-01-{day:00}{BackupArchive.Extension}"), "old");
        }

        Assert.NotNull(session.AutoBackup(db));
        Assert.Null(session.AutoBackup(db));

        var files = Directory.GetFiles(vault.AutoBackupFolder, "*" + BackupArchive.Extension);
        Assert.Equal(14, files.Length);
        Assert.Contains(files, f => f.EndsWith($"TipCalculator-auto-{DateTime.Now:yyyy-MM-dd}{BackupArchive.Extension}"));
    }

    // ===== Helpers =====

    private string Folder(string name) => Path.Combine(_root, name);

    private static TipDatabase Open(VaultSession session)
    {
        var db = session.OpenDatabase();
        db.Initialize();
        return db;
    }

    private static bool ContainsText(string path, string text)
    {
        SqliteConnection.ClearAllPools();
        byte[] bytes = File.ReadAllBytes(path);
        byte[] needle = Encoding.UTF8.GetBytes(text);
        return bytes.AsSpan().IndexOf(needle) >= 0;
    }

    /// <summary>A small sheet for Mary and Sean (no chefs), €100 in the pot.</summary>
    private static TipSheet SaveSheet(TipDatabase db)
    {
        long mary = db.AddStaff(new StaffMember { Name = "Mary", Section = StaffSection.Floor });
        long sean = db.AddStaff(new StaffMember { Name = "Sean", Section = StaffSection.Floor });
        var input = new TipSheetInput
        {
            Cash = CashCount.FromQuantities(1, 2, 0, 1, 2, 1),
            FloorStaff = [new(mary, "Mary", 30m), new(sean, "Sean", 10m)],
            NoChefsThisPeriod = true,
        };
        var result = TipShareCalculator.Calculate(input).Result!;
        var sheet = new TipSheet
        {
            StartDate = new DateOnly(2026, 3, 1),
            EndDate = new DateOnly(2026, 3, 31),
            Input = input,
            Result = result,
            Payout = PayoutPlanner.Plan(result, input.Cash, input.PayoutRounding),
        };
        db.SaveSheet(sheet);
        return sheet;
    }

    /// <summary>An unencrypted data file as Tip Calculator 1.0 made it (schema version 1, nearest-euro rounding).</summary>
    private static void MakeVersion1Data(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var db = new TipDatabase(path);
        db.Initialize();
        SaveSheet(db);
        db.SaveSettings(new AppSettings { PayoutRounding = PayoutRoundingMode.NearestEuro });
        SqliteConnection.ClearAllPools();
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE TipPeriod DROP COLUMN ImportedFrom; ALTER TABLE TipPeriod DROP COLUMN ImportedAt; PRAGMA user_version = 1;";
        command.ExecuteNonQuery();
    }
}
