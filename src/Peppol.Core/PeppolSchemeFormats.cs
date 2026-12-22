// Validates formats used by Peppol identifier schemes.

using System.Text.RegularExpressions;

namespace Peppol.Core;

/// <summary>Machine-readable format and checksum constraints in the pinned eDelivery scheme list.</summary>
public static class PeppolSchemeFormats
{
    public static void Validate(string scheme, string value)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        ArgumentNullException.ThrowIfNull(value);
        var pattern = scheme switch
        {
            "0002" => "[0-9]{9}([0-9]{5})?",
            "0007" => "[0-9]{10}",
            "0009" => "[0-9]{14}",
            "0060" => "[0-9]{9}",
            "0088" => "[0-9]{13}",
            "0096" => "[0-9]{10}",
            "0097" => "[0-9]{11,16}",
            "0106" => "[0-9]{8}",
            "0151" => "[0-9]{11}",
            "0158" => "[0-9]{8}",
            "0183" => "CHE[0-9]{9}",
            "0184" => "[1-9][0-9]{7}",
            "0190" => "[0-9]{20}",
            "0191" => "[1789][0-9]{7}",
            "0192" => "[0-9]{9}",
            "0195" => "[a-z]{5}([0-9]{8}|[0-9]{9}|[RST][0-9]{2}[a-z]{2}[0-9]{4})[0-9a-z]",
            "0196" => "[0-9]{10}",
            "0198" => "DK[0-9]{8}",
            "0199" => "[A-Z0-9]{18}[0-9]{2}",
            "0200" => "[0-9]{9}",
            "0201" => "[0-9a-zA-Z]{6}",
            "0204" => "[0-9]{2,12}(-[0-9A-Z]{0,30})?-[0-9]{2}",
            "0208" => "[01][0-9]{9}",
            "0210" => "[A-Z0-9]+",
            "0211" => "IT[0-9]{11}",
            "0216" => "[A-Z0-9]+",
            "0218" => "[0-9]{9}([0-9]{2})?",
            "0225" => "[A-Z0-9_.-]{1,130}",
            "0235" => "1[0-9]{9}",
            "0240" => "[0-9]{11}",
            "0242" => "[0-9]{6}(-[0-9A-Z_]{3,12}(\\.[0-9A-Z\\-._~]{3,24})?)?",
            "0244" => "[0-9]{13}",
            "0245" => "[0-9]{10}",
            "0246" => "DE[0-9]{9}(-[0-9]{5})?(\\.[0-9A-Z]{1,8})?",
            "0248" => "OM[0-9]{10}",
            "9910" => "HU[0-9]{8}",
            "9960" => "[0-9]{8}",
            "9915" => "[A-Z][A-Z0-9]*",
            _ => null
        };
        if (pattern is not null && !Regex.IsMatch(value, "\\A(?:" + pattern + ")\\z",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1)))
            throw new ArgumentException("Participant identifier does not match the published scheme format.", nameof(value));
        var s = value.ToUpperInvariant();
        var valid = scheme switch
        {
            "0002" or "0007" => Luhn(s),
            "0088" => Gln(s),
            "0151" => Weighted(s, [10, 1, 3, 5, 7, 9, 11, 13, 15, 17, 19], 89, -10) == 0,
            "0158" => Mod11(s, [8, 7, 6, 5, 4, 3, 2], 7),
            "0183" => Mod11(s[3..], [5, 4, 3, 2, 7, 6, 5, 4], 8),
            "0191" => Lithuanian(s),
            "0192" => Mod11(s, [3, 2, 7, 6, 5, 4, 3, 2], 8) && s.Any(c => c != '0'),
            "0196" => Mod11(s, [3, 2, 7, 6, 5, 4, 3, 2], 8),
            "0198" => Weighted(s[2..], [2, 7, 6, 5, 4, 3, 2, 1], 11, 0) == 0,
            "0199" => Mod97(s) == 1,
            "0200" => Weighted(s, [1, 2, 3, 4, 5, 6, 7, 8], 11, 0) == s[8] - '0',
            "0208" => int.Parse(s[8..], System.Globalization.CultureInfo.InvariantCulture) ==
                97 - int.Parse(s[..8], System.Globalization.CultureInfo.InvariantCulture) % 97,
            "0211" => Italian(s),
            "9960" => EInvoice.Identifiers.TaiwanBusinessNumber.IsValid(s),
            "9910" => Hungarian(s[2..]),
            _ => true
        };
        if (!valid)
            throw new ArgumentException("Participant identifier fails the published scheme checksum.", nameof(value));
    }

    private static int Weighted(string value, int[] weights, int modulus, int offset)
    {
        var sum = offset;
        for (var i = 0; i < weights.Length; i++)
            sum += (value[i] - '0') * weights[i];
        return ((sum % modulus) + modulus) % modulus;
    }
    private static bool Mod11(string s, int[] weights, int digit) => (11 - Weighted(s, weights, 11, 0)) % 11 == s[digit] - '0';
    private static bool Luhn(string s)
    {
        var sum = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var d = s[i] - '0';
            if ((s.Length - i) % 2 == 0)
            {
                d *= 2;
                if (d > 9)
                    d -= 9;
            }
            sum += d;
        }
        return sum % 10 == 0;
    }
    private static bool Gln(string s)
    {
        var sum = 0;
        for (var i = 0; i < s.Length - 1; i++)
            sum += (s[i] - '0') * ((s.Length - i) % 2 == 0 ? 3 : 1);
        return (10 - sum % 10) % 10 == s[^1] - '0';
    }
    private static bool Lithuanian(string s)
    {
        var sum = 0;
        for (var i = 0; i < s.Length - 1; i++)
            sum += (s[i] - '0') * (i % 9 + 1);
        var check = sum % 11;
        if (check == 10)
        {
            sum = 0;
            for (var i = 0; i < s.Length - 1; i++)
                sum += (s[i] - '0') * ((i + 2) % 9 + 1);
            check = sum % 11;
        }
        return check % 10 == s[^1] - '0';
    }
    private static int Mod97(string s)
    {
        var remainder = 0;
        foreach (var c in s)
        {
            var n = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10;
            if (n >= 10)
                remainder = (remainder * 10 + n / 10) % 97;
            remainder = (remainder * 10 + n % 10) % 97;
        }
        return remainder;
    }
    private static bool Italian(string s)
    {
        var province = int.Parse(s[9..12], System.Globalization.CultureInfo.InvariantCulture);
        return (province is >= 1 and <= 100 or 120 or 121 or 888 or 999) && Luhn(s[2..]);
    }
    private static bool Hungarian(string s) => Weighted(s, [9, 7, 3, 1, 9, 7, 3, 1], 10, 0) == 0;
}
