using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TipCalculator.Data.Security;

/// <summary>
/// The key file (<c>TipCalculator.key</c>). The data file is encrypted with a random 256-bit data key; this file keeps
/// that key locked twice: once with the user's password and once with their recovery code. Either one opens it, so a
/// forgotten password can be replaced, and changing the password never means re-encrypting the data.
/// </summary>
/// <remarks>
/// Each copy of the key is encrypted with AES-256-GCM under a key derived from the secret with PBKDF2-HMAC-SHA256 and
/// a random salt. The file holds no personal data and nothing that helps to guess the password other than by trying.
/// </remarks>
public sealed class KeyEnvelope
{
    public const string FormatName = "Tip Calculator key";
    public const int CurrentVersion = 1;

    /// <summary>OWASP's recommendation for PBKDF2-HMAC-SHA256 (2023). Takes a fraction of a second on a normal PC.</summary>
    public const int PasswordIterations = 600_000;

    /// <summary>A recovery code is random (125 bits), so it needs far less stretching than a chosen password.</summary>
    public const int RecoveryIterations = 100_000;

    private const int KeySize = 32;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int MinIterations = 10_000;
    private const int MaxIterations = 20_000_000;

    // Relaxed escaping keeps the base64 readable ("+" rather than "+"); the file is never shown in a web page.
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [JsonPropertyName("format")]
    public string Format { get; init; } = FormatName;

    [JsonPropertyName("version")]
    public int Version { get; init; } = CurrentVersion;

    /// <summary>Identifies the data key without revealing it, so a backup made on this PC needs no password to restore.</summary>
    [JsonPropertyName("keyId")]
    public required string KeyId { get; init; }

    [JsonPropertyName("created")]
    public DateTime CreatedUtc { get; init; }

    [JsonPropertyName("passwordChanged")]
    public DateTime PasswordChangedUtc { get; init; }

    [JsonPropertyName("password")]
    public required WrappedKey Password { get; init; }

    [JsonPropertyName("recovery")]
    public required WrappedKey Recovery { get; init; }

    /// <summary>Makes a new random data key, locked with <paramref name="password"/> and a new recovery code.</summary>
    public static KeyEnvelope Create(string password, out byte[] dataKey, out string recoveryCode) =>
        Create(password, KeyStretching.Standard, out dataKey, out recoveryCode);

    internal static KeyEnvelope Create(string password, KeyStretching stretching, out byte[] dataKey, out string recoveryCode)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(stretching);
        dataKey = RandomNumberGenerator.GetBytes(KeySize);
        recoveryCode = RecoveryCode.Generate();
        var now = DateTime.UtcNow;
        return new KeyEnvelope
        {
            KeyId = ComputeKeyId(dataKey),
            CreatedUtc = now,
            PasswordChangedUtc = now,
            Password = WrappedKey.Wrap(dataKey, PasswordSecret(password), Purpose.Password, stretching.PasswordIterations),
            Recovery = WrappedKey.Wrap(dataKey, RecoveryCode.Normalize(recoveryCode)!, Purpose.Recovery, stretching.RecoveryIterations),
        };
    }

    /// <summary>Opens the data key with the password.</summary>
    /// <exception cref="WrongPasswordException">The password isn't right.</exception>
    public byte[] Unlock(string password) =>
        Password.Unwrap(PasswordSecret(password ?? ""), Purpose.Password, KeyId) ?? throw new WrongPasswordException();

    /// <summary>Opens the data key with the recovery code (any spacing, dashes or letter case).</summary>
    /// <exception cref="WrongPasswordException">The code isn't right.</exception>
    public byte[] UnlockWithRecoveryCode(string recoveryCode)
    {
        string? code = RecoveryCode.Normalize(recoveryCode);
        return (code is null ? null : Recovery.Unwrap(code, Purpose.Recovery, KeyId)) ??
               throw new WrongPasswordException("That recovery code isn't right.");
    }

    /// <summary>Opens the data key with either the password or the recovery code, whichever <paramref name="secret"/> is.</summary>
    public bool TryUnlockWithEither(string secret, out byte[] dataKey)
    {
        dataKey = Password.Unwrap(PasswordSecret(secret ?? ""), Purpose.Password, KeyId) ??
                  (RecoveryCode.Normalize(secret) is { } code ? Recovery.Unwrap(code, Purpose.Recovery, KeyId) : null) ??
                  [];
        return dataKey.Length == KeySize;
    }

    /// <summary>The same data key and recovery code, locked with a new password (stretched as much as the old one).</summary>
    public KeyEnvelope WithPassword(byte[] dataKey, string newPassword)
    {
        CheckKey(dataKey);
        return new KeyEnvelope
        {
            KeyId = KeyId,
            CreatedUtc = CreatedUtc,
            PasswordChangedUtc = DateTime.UtcNow,
            Password = WrappedKey.Wrap(dataKey, PasswordSecret(newPassword), Purpose.Password, Password.Iterations),
            Recovery = Recovery,
        };
    }

    /// <summary>The same data key and password, with a new recovery code (the old code stops working).</summary>
    public KeyEnvelope WithNewRecoveryCode(byte[] dataKey, out string recoveryCode)
    {
        CheckKey(dataKey);
        recoveryCode = RecoveryCode.Generate();
        return new KeyEnvelope
        {
            KeyId = KeyId,
            CreatedUtc = CreatedUtc,
            PasswordChangedUtc = PasswordChangedUtc,
            Password = Password,
            Recovery = WrappedKey.Wrap(dataKey, RecoveryCode.Normalize(recoveryCode)!, Purpose.Recovery, Recovery.Iterations),
        };
    }

    /// <summary>The text the SQLite encryption is keyed with: the data key as hexadecimal.</summary>
    public static string DatabasePassword(byte[] dataKey)
    {
        ArgumentNullException.ThrowIfNull(dataKey);
        return Convert.ToHexString(dataKey);
    }

    public static string ComputeKeyId(byte[] dataKey)
    {
        ArgumentNullException.ThrowIfNull(dataKey);
        byte[] input = [.. "Tip Calculator key id\n"u8, .. dataKey];
        return Convert.ToHexString(SHA256.HashData(input), 0, 16);
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <exception cref="InvalidDataException">The text isn't a valid key file.</exception>
    public static KeyEnvelope FromJson(string json)
    {
        KeyEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<KeyEnvelope>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The key file is damaged.", ex);
        }

        if (envelope is null || envelope.Format != FormatName || envelope.Version != CurrentVersion ||
            envelope.KeyId is not { Length: 32 } || !envelope.Password.IsWellFormed || !envelope.Recovery.IsWellFormed)
        {
            throw new InvalidDataException(envelope?.Version > CurrentVersion
                ? "The key file was made by a newer version of Tip Calculator. Please install the latest version."
                : "The key file is damaged.");
        }

        return envelope;
    }

    /// <exception cref="InvalidDataException">The file isn't a valid key file.</exception>
    public static KeyEnvelope Load(string path) => FromJson(File.ReadAllText(path, Encoding.UTF8));

    /// <summary>Writes the key file without ever leaving a half-written one behind.</summary>
    public void Save(string path)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temporary = full + ".new";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(ToJson()));
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, full, overwrite: true);
    }

    private static string PasswordSecret(string password) => password.Normalize(NormalizationForm.FormC);

    private static void CheckKey(byte[] dataKey)
    {
        ArgumentNullException.ThrowIfNull(dataKey);
        if (dataKey.Length != KeySize)
        {
            throw new ArgumentException("The data key must be 32 bytes.", nameof(dataKey));
        }
    }

    internal enum Purpose
    {
        Password,
        Recovery,
    }

    /// <summary>One locked copy of the data key.</summary>
    public sealed record WrappedKey
    {
        [JsonPropertyName("kdf")]
        public string Kdf { get; init; } = "PBKDF2-HMAC-SHA256";

        [JsonPropertyName("iterations")]
        public int Iterations { get; init; }

        [JsonPropertyName("salt")]
        public string Salt { get; init; } = "";

        [JsonPropertyName("cipher")]
        public string Cipher { get; init; } = "AES-256-GCM";

        [JsonPropertyName("nonce")]
        public string Nonce { get; init; } = "";

        [JsonPropertyName("key")]
        public string Ciphertext { get; init; } = "";

        [JsonPropertyName("tag")]
        public string Tag { get; init; } = "";

        [JsonIgnore]
        internal bool IsWellFormed =>
            Kdf == "PBKDF2-HMAC-SHA256" && Cipher == "AES-256-GCM" && Iterations is >= MinIterations and <= MaxIterations &&
            Length(Salt) == SaltSize && Length(Nonce) == NonceSize && Length(Ciphertext) == KeySize && Length(Tag) == TagSize;

        internal static WrappedKey Wrap(byte[] dataKey, string secret, Purpose purpose, int iterations)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
            byte[] ciphertext = new byte[KeySize];
            byte[] tag = new byte[TagSize];
            byte[] kek = Derive(secret, salt, iterations);
            try
            {
                using var aes = new AesGcm(kek, TagSize);
                aes.Encrypt(nonce, dataKey, ciphertext, tag, AssociatedData(purpose, ComputeKeyId(dataKey)));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }

            return new WrappedKey
            {
                Iterations = iterations,
                Salt = Convert.ToBase64String(salt),
                Nonce = Convert.ToBase64String(nonce),
                Ciphertext = Convert.ToBase64String(ciphertext),
                Tag = Convert.ToBase64String(tag),
            };
        }

        /// <summary>The data key, or null if <paramref name="secret"/> is wrong.</summary>
        internal byte[]? Unwrap(string secret, Purpose purpose, string keyId)
        {
            if (!IsWellFormed)
            {
                return null;
            }

            byte[] kek = Derive(secret, Convert.FromBase64String(Salt), Iterations);
            byte[] dataKey = new byte[KeySize];
            try
            {
                using var aes = new AesGcm(kek, TagSize);
                aes.Decrypt(Convert.FromBase64String(Nonce), Convert.FromBase64String(Ciphertext), Convert.FromBase64String(Tag),
                    dataKey, AssociatedData(purpose, keyId));
                return ComputeKeyId(dataKey) == keyId ? dataKey : null;
            }
            catch (AuthenticationTagMismatchException)
            {
                return null;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }

        private static byte[] Derive(string secret, byte[] salt, int iterations) =>
            Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, iterations, HashAlgorithmName.SHA256, KeySize);

        private static byte[] AssociatedData(Purpose purpose, string keyId) =>
            Encoding.UTF8.GetBytes($"{FormatName} v{CurrentVersion}/{purpose}/{keyId}");

        private static int Length(string base64)
        {
            try
            {
                return Convert.FromBase64String(base64).Length;
            }
            catch (FormatException)
            {
                return -1;
            }
        }
    }
}

/// <summary>How much each secret is stretched. The app always uses <see cref="Standard"/>; tests use the minimum to run quickly.</summary>
internal sealed record KeyStretching(int PasswordIterations, int RecoveryIterations)
{
    public static KeyStretching Standard { get; } = new(KeyEnvelope.PasswordIterations, KeyEnvelope.RecoveryIterations);

    public static KeyStretching Fast { get; } = new(10_000, 10_000);
}

/// <summary>The password (or recovery code) typed doesn't open the key.</summary>
public sealed class WrongPasswordException(string message = "That password isn't right.") : Exception(message);
