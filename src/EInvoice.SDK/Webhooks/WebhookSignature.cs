// Creates and verifies webhook signatures.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EInvoice.SDK.Webhooks;

public static class WebhookSignature
{
    public static bool Verify(ReadOnlySpan<byte> key, string timestamp, string signature, ReadOnlySpan<byte> body,
        DateTimeOffset now, TimeSpan tolerance)
    {
        if (key.Length < 32 || tolerance < TimeSpan.Zero || tolerance > TimeSpan.FromMinutes(30) ||
            timestamp is null || timestamp.Length is < 1 or > 12 || signature is null || signature.Length != 67 ||
            !signature.StartsWith("v1=", StringComparison.Ordinal) ||
            !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            return false;
        DateTimeOffset signedAt;
        try
        {
            signedAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException) { return false; }
        if ((now - signedAt).Duration() > tolerance)
            return false;
        byte[] supplied;
        try
        {
            supplied = Convert.FromHexString(signature[3..]);
        }
        catch (FormatException) { return false; }
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        mac.AppendData(Encoding.UTF8.GetBytes(timestamp + "."));
        mac.AppendData(body);
        var expected = mac.GetHashAndReset();
        return CryptographicOperations.FixedTimeEquals(expected, supplied);
    }
}
