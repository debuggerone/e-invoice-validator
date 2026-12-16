// Cross-border BIS Billing with OpenPeppol 9.8 participant schemes and
// country-specific BBAN structures from SWIFT IBAN Registry 103 (September 2026).
using System.Collections.Frozen;
using System.Text.RegularExpressions;
using EInvoice.SDK.Invoices;

namespace EInvoice.Erp;

public sealed class InternationalBilling : PeppolCountry
{
    private readonly Regex bankFormat;

    private InternationalBilling(string country, string bban) : base(country)
    {
        bankFormat = new Regex(@"\A" + country + "[0-9]{2}" + bban + @"\z",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }

    public static IReadOnlyDictionary<string, InternationalBilling> Routes { get; } =
        new Dictionary<string, InternationalBilling>(StringComparer.Ordinal)
        {
            ["brazil"] = new("BR", "[A-Z0-9]{8}[0-9]{15}[A-Z0-9]{2}"),
            ["costa-rica"] = new("CR", "[0-9]{18}"),
            ["dominican-republic"] = new("DO", "[A-Z0-9]{4}[0-9]{20}"),
            ["el-salvador"] = new("SV", "[A-Z]{4}[0-9]{20}"),
            ["guatemala"] = new("GT", "[A-Z0-9]{24}"),
            ["nicaragua"] = new("NI", "[A-Z]{4}[0-9]{20}"),
            ["saint-lucia"] = new("LC", "[A-Z]{4}[A-Z0-9]{24}"),
            ["bahrain"] = new("BH", "[A-Z]{4}[A-Z0-9]{14}"),
            ["iraq"] = new("IQ", "[A-Z]{4}[0-9]{15}"),
            ["israel"] = new("IL", "[0-9]{19}"),
            ["jordan"] = new("JO", "[A-Z]{4}[0-9]{4}[A-Z0-9]{18}"),
            ["kuwait"] = new("KW", "[A-Z]{4}[A-Z0-9]{22}"),
            ["lebanon"] = new("LB", "[0-9]{4}[A-Z0-9]{20}"),
            ["pakistan"] = new("PK", "[A-Z]{4}[A-Z0-9]{16}"),
            ["qatar"] = new("QA", "[A-Z]{4}[A-Z0-9]{21}"),
            ["saudi-arabia"] = new("SA", "[0-9]{2}[A-Z0-9]{18}"),
            ["egypt"] = new("EG", "[0-9]{25}"),
            ["mauritius"] = new("MU", "[A-Z]{4}[0-9]{19}[A-Z]{3}"),
            ["seychelles"] = new("SC", "[A-Z]{4}[0-9]{20}[A-Z]{3}"),
            ["tunisia"] = new("TN", "[0-9]{20}")
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, InternationalBilling> ByCountry =
        Routes.Values.ToFrozenDictionary(route => route.Country, StringComparer.Ordinal);

    /// <summary>Checks an electronic-format IBAN for this banking jurisdiction.</summary>
    public bool IsValidIban(string value) =>
        value is { Length: >= 15 and <= 34 } && bankFormat.IsMatch(value) &&
        ValidCheckDigits(value, 2) && Mod97(value, 4) == 1;

    public override bool SupportsEndpoint(string scheme, string value) => scheme switch
    {
        "0088" => Gln(value) && value != "0000000000000",
        "0060" => Digits(value, 9) && value != "000000000",
        "0199" => value is { Length: 20 } && ValidCheckDigits(value, 18) && Mod97(value, 0) == 1,
        "9918" => IsValidIban(value),
        _ => false
    };

    internal override void CheckPayments(InvoiceDocument document)
    {
        CheckAccount(document.Payment?.AccountId);
        CheckAccount(document.DirectDebit?.DebitedAccountId);
        foreach (var other in document.AdditionalPayments)
        {
            CheckAccount(other.Payment?.AccountId);
            CheckAccount(other.DebitedAccountId);
        }
    }

    // A company may bank abroad. Select the bank's own structure independently
    // of the invoice route. Plain domestic bank numbers have no IBAN prefix.
    private static void CheckAccount(string? account)
    {
        if (account is not { Length: >= 4 } || !char.IsAsciiDigit(account[2]) || !char.IsAsciiDigit(account[3]))
            return;
        if (ByCountry.TryGetValue(account[..2].ToUpperInvariant(), out var market) && !market.IsValidIban(account))
            throw new InvalidDataException($"Invalid {market.Country} IBAN structure or check digits.");
    }

    private static bool ValidCheckDigits(string value, int offset)
    {
        if (!char.IsAsciiDigit(value[offset]) || !char.IsAsciiDigit(value[offset + 1])) return false;
        int check = (value[offset] - '0') * 10 + value[offset + 1] - '0';
        return check is >= 2 and <= 98;
    }

    // ISO 7064 MOD 97-10. Rotate the first four characters for IBAN only.
    private static int Mod97(string value, int start)
    {
        int remainder = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[(i + start) % value.Length];
            if (char.IsAsciiDigit(c)) remainder = (remainder * 10 + c - '0') % 97;
            else if (char.IsAsciiLetterUpper(c)) remainder = (remainder * 100 + c - 'A' + 10) % 97;
            else return -1;
        }
        return remainder;
    }
}
