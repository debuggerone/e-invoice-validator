// Generates and validates keys used in SML participant migration.

using System.Security.Cryptography;

namespace Peppol.Discovery;

/// <summary>Migration-key character requirements from Peppol SML 1.3.0 section 2.2.</summary>
public static class SmlMigrationKey
{
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Digits = "0123456789";
    private const string Special = "@#$%()[]{}*^-!~|+=";

    public static string Generate()
    {
        Span<char> output = stackalloc char[24];
        int i = 0;
        foreach (var alphabet in new[] { Lower, Upper, Digits, Special })
        {
            output[i++] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            output[i++] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }
        const string all = Lower + Upper + Digits + Special;
        while (i < output.Length)
            output[i++] = all[RandomNumberGenerator.GetInt32(all.Length)];
        RandomNumberGenerator.Shuffle(output);
        return new string(output);
    }

    public static void Validate(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length is < 8 or > 24 || key.Any(char.IsWhiteSpace) || key.Any(char.IsControl) ||
            key.Count(c => Lower.Contains(c)) < 2 || key.Count(c => Upper.Contains(c)) < 2 ||
            key.Count(c => Digits.Contains(c)) < 2 || key.Count(c => Special.Contains(c)) < 2)
            throw new ArgumentException("Migration key does not meet the SML character requirements.", nameof(key));
    }
}
