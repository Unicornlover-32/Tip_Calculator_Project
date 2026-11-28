using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace TipCalculator.Data.Security;

/// <summary>
/// A backup file (<c>.tipbackup</c>): a zip holding the encrypted data file and the key file that opens it, so a backup
/// can be restored on another PC with the password (or recovery code) that was in use when it was made. Nothing in it
/// can be read without one of those.
/// </summary>
public static class BackupArchive
{
    public const string Extension = ".tipbackup";

    private const string ManifestEntry = "Tip Calculator backup.json";
    private const string KeyEntry = "TipCalculator.key";
    private const string DataEntry = "TipCalculator.db";
    private const long MaxDataSize = 2L * 1024 * 1024 * 1024;

    /// <summary>Packs an encrypted data file and its key into a backup, without leaving a half-written file behind.</summary>
    internal static void Write(string encryptedDatabasePath, KeyEnvelope envelope, string destinationPath)
    {
        string full = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temporary = full + ".partial";
        if (File.Exists(temporary))
        {
            File.Delete(temporary);
        }

        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                WriteText(zip, ManifestEntry, JsonSerializer.Serialize(new
                {
                    format = "Tip Calculator backup",
                    version = 1,
                    created = DateTime.UtcNow,
                    note = "Locked with the Tip Calculator password. Restore it from Settings in Tip Calculator.",
                }));
                WriteText(zip, KeyEntry, envelope.ToJson());
                var data = zip.CreateEntry(DataEntry, CompressionLevel.NoCompression);
                using var input = new FileStream(encryptedDatabasePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var output = data.Open();
                input.CopyTo(output);
            }

            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, full, overwrite: true);
    }

    /// <summary>The key saved in a backup.</summary>
    /// <exception cref="InvalidDataException">The file isn't a Tip Calculator backup.</exception>
    public static KeyEnvelope ReadEnvelope(string path)
    {
        using var zip = OpenZip(path);
        var entry = zip.GetEntry(KeyEntry) ?? throw NotABackup();
        if (zip.GetEntry(DataEntry) is null || entry.Length > 64 * 1024)
        {
            throw NotABackup();
        }

        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return KeyEnvelope.FromJson(reader.ReadToEnd());
    }

    /// <summary>Copies the (still encrypted) data file out of a backup.</summary>
    internal static void ExtractDatabase(string path, string destination)
    {
        using var zip = OpenZip(path);
        var entry = zip.GetEntry(DataEntry) ?? throw NotABackup();
        if (entry.Length > MaxDataSize)
        {
            throw new InvalidDataException("This backup is too big to be a Tip Calculator backup.");
        }

        TipDatabase.DeleteWithJournal(destination);
        entry.ExtractToFile(destination, overwrite: true);
    }

    private static ZipArchive OpenZip(string path)
    {
        try
        {
            return ZipFile.OpenRead(path);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException("This file isn't a Tip Calculator backup, or it is damaged.", ex);
        }
    }

    private static void WriteText(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }

    private static InvalidDataException NotABackup() => new("This file isn't a Tip Calculator backup.");
}
