using System.Security.Cryptography;
using System.Text;

namespace TipCalculator.Data.Security;

/// <summary>
/// Recovery codes: 25 random letters and numbers (125 bits), shown as five groups of five, e.g.
/// <c>7K2QX-9MXDA-4F8RT-ZW3NB-6HJ0C</c>. The letters I, L, O and U are never used, so the code can't be misread, and
/// when it is typed back, case, spaces and dashes don't matter (and O, I and L are read as 0, 1 and 1).
/// </summary>
public static class RecoveryCode
{
    public const int Length = 25;
    private const int GroupSize = 5;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Generate()
    {
        var code = new char[Length];
        for (int i = 0; i < Length; i++)
        {
            code[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return Format(new string(code));
    }

    /// <summary>The 25 characters of a typed code, or null if it can't be a recovery code.</summary>
    public static string? Normalize(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        var code = new StringBuilder(Length);
        foreach (char raw in typed.ToUpperInvariant())
        {
            char c = raw switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                _ => raw,
            };
            if (c is ' ' or '-' or '–' or '.' or '\t' or '\r' or '\n')
            {
                continue;
            }

            if (!Alphabet.Contains(c))
            {
                return null;
            }

            code.Append(c);
        }

        return code.Length == Length ? code.ToString() : null;
    }

    /// <summary>"7K2QX-9MXDA-4F8RT-ZW3NB-6HJ0C".</summary>
    public static string Format(string code)
    {
        string normalized = Normalize(code) ?? throw new ArgumentException("Not a recovery code.", nameof(code));
        return string.Join("-", Enumerable.Range(0, Length / GroupSize).Select(g => normalized.Substring(g * GroupSize, GroupSize)));
    }
}

/// <summary>What a new password has to be.</summary>
public static class PasswordRules
{
    public const int MinimumLength = 8;

    /// <summary>A message for the user, or null if the new password is fine.</summary>
    public static string? Check(string? password, string? confirmation)
    {
        if (string.IsNullOrEmpty(password))
        {
            return "Please choose a password.";
        }

        if (password.Length < MinimumLength)
        {
            return $"Please use at least {MinimumLength} characters. A few words together are easy to remember and hard to guess.";
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            return "The password can't be only spaces.";
        }

        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            return "The two passwords don't match. Please type them again.";
        }

        return null;
    }
}
