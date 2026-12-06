using System.Security.Cryptography;
using System.Text;

namespace PayrollManagementSystem.Security;

public static class AccessKeyHelper
{
    // No 0, O, 1, I or L, so keys are easy to read aloud and type.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int KeyLength = 20;

    // Looks like ABCDE-FGHJK-MNPQR-STUVW (about 99 bits of randomness).
    public static string Generate()
    {
        var chars = new char[KeyLength];

        for (int i = 0; i < chars.Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];

        var groups = new List<string>();
        for (int g = 0; g < KeyLength; g += 5)
            groups.Add(new string(chars, g, 5));

        return string.Join("-", groups);
    }

    // Ignores dashes, spaces and capitalization when the key is typed.
    public static string Normalize(string? key) =>
        new string((key ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    public static string Hash(string normalizedKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedKey)));

    public static bool Matches(string normalizedKey, string storedHash)
    {
        byte[] actual = Encoding.UTF8.GetBytes(Hash(normalizedKey));
        byte[] expected = Encoding.UTF8.GetBytes(storedHash ?? "");

        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

public static class PasswordPolicy
{
    private static readonly string[] Banned = { "password", "123456", "qwerty", "letmein", "welcome" };

    // Returns null when the password is acceptable, otherwise a message.
    public static string? Validate(string? password, string username, int minLength)
    {
        string value = password ?? "";

        if (value.Length < minLength)
            return $"The password must be at least {minLength} characters long.";

        if (value.Length > 128)
            return "The password is too long (128 characters at most).";

        if (!value.Any(char.IsLetter) || !value.Any(char.IsDigit))
            return "The password must contain at least one letter and one number.";

        if (username.Length >= 3 && value.Contains(username, StringComparison.OrdinalIgnoreCase))
            return "The password must not contain your username.";

        string lowered = value.ToLowerInvariant();
        if (Banned.Any(lowered.Contains))
            return "That password is too easy to guess. Choose a different one.";

        return null;
    }
}