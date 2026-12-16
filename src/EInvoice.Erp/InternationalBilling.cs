// Cross-border BIS Billing with OpenPeppol 9.8 participant schemes and
// country-specific BBAN structures from SWIFT IBAN Registry 103 (September 2026).
using System.Collections.Frozen;
using System.Text.RegularExpressions;
using EInvoice.SDK.Invoices;

namespace EInvoice.Erp;

public sealed partial class InternationalBilling : PeppolCountry
{
    private readonly Regex? bankFormat;

    public string? LocalCurrency { get; }
    public string? BusinessIdentifier { get; }
    public bool HasIbanStructure => bankFormat is not null;

    private InternationalBilling(string country, string? bban, string? currency = null, string? identifier = null) : base(country)
    {
        LocalCurrency = currency;
        BusinessIdentifier = identifier;
        if (bban is null) return;
        bankFormat = new Regex(@"\A" + country + "[0-9]{2}" + bban + @"\z",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }

    public static IReadOnlyDictionary<string, InternationalBilling> Routes { get; } =
        new Dictionary<string, InternationalBilling>(StringComparer.Ordinal)
        {
            ["iran"] = new("IR", null, "IRR"),
            ["uzbekistan"] = new("UZ", null, "UZS"),
            ["cambodia"] = new("KH", null, "KHR"),
            ["democratic-republic-of-the-congo"] = new("CD", null, "CDF"),
            ["angola"] = new("AO", null, "AOA"),
            ["panama"] = new("PA", null, "PAB"),
            ["honduras"] = new("HN", "[A-Z]{4}[0-9]{20}", "HNL"),
            ["paraguay"] = new("PY", null, "PYG"),
            ["myanmar"] = new("MM", null, "MMK"),
            ["guyana"] = new("GY", null, "GYD"),
            ["mongolia"] = new("MN", "[0-9]{16}", "MNT"),
            ["zambia"] = new("ZM", null, "ZMW"),
            ["guinea"] = new("GN", null, "GNF"),
            ["laos"] = new("LA", null, "LAK"),
            ["venezuela"] = new("VE", null, "VES"),
            ["turkmenistan"] = new("TM", null, "TMT"),
            ["papua-new-guinea"] = new("PG", null, "PGK"),
            ["zimbabwe"] = new("ZW", null, "ZWG"),
            ["bolivia"] = new("BO", null, "BOB"),
            ["mozambique"] = new("MZ", null, "MZN"),
            ["brunei"] = new("BN", null, "BND"),
            ["kyrgyzstan"] = new("KG", null, "KGS"),
            ["namibia"] = new("NA", null, "NAD"),
            ["trinidad-and-tobago"] = new("TT", null, "TTD"),
            ["djibouti"] = new("DJ", "[0-9]{23}", "DJF"),
            ["botswana"] = new("BW", null, "BWP"),
            ["syria"] = new("SY", null, "SYP"),
            ["tajikistan"] = new("TJ", null, "TJS"),
            ["cuba"] = new("CU", null, "CUP"),
            ["mauritania"] = new("MR", "[0-9]{23}", "MRU"),
            ["jamaica"] = new("JM", null, "JMD"),
            ["sudan"] = new("SD", "[0-9]{14}", "SDG"),
            ["madagascar"] = new("MG", null, "MGA"),
            ["bahamas"] = new("BS", null, "BSD"),
            ["haiti"] = new("HT", null, "HTG"),
            ["suriname"] = new("SR", null, "SRD"),
            ["malawi"] = new("MW", null, "MWK"),
            ["liberia"] = new("LR", null, "LRD"),
            ["nigeria"] = new("NG", null, "NGN", "TIN"),
            ["united-states"] = new("US", null, "USD", "EIN"),
            ["taiwan"] = new("TW", null, "TWD", "UBN"),
            ["burundi"] = new("BI", "[0-9]{23}", "BIF", null),
            ["libya"] = new("LY", "[0-9]{21}", "LYD", null),
            ["somalia"] = new("SO", "[0-9]{19}", "SOS", null),
            ["sao-tome-and-principe"] = new("ST", "[0-9]{21}", "STN", null),
            ["timor-leste"] = new("TL", "[0-9]{19}", "USD", null),
            ["yemen"] = new("YE", "[A-Z]{4}[0-9]{4}[A-Z0-9]{18}", "YER", null),
            ["benin"] = new("BJ", null, "XOF", null),
            ["burkina-faso"] = new("BF", null, "XOF", null),
            ["ivory-coast"] = new("CI", null, "XOF", null),
            ["guinea-bissau"] = new("GW", null, "XOF", null),
            ["mali"] = new("ML", null, "XOF", null),
            ["niger"] = new("NE", null, "XOF", null),
            ["senegal"] = new("SN", null, "XOF", null),
            ["togo"] = new("TG", null, "XOF", null),
            ["cameroon"] = new("CM", null, "XAF", null),
            ["central-african-republic"] = new("CF", null, "XAF", null),
            ["chad"] = new("TD", null, "XAF", null),
            ["republic-of-the-congo"] = new("CG", null, "XAF", null),
            ["equatorial-guinea"] = new("GQ", null, "XAF", null),
            ["gabon"] = new("GA", null, "XAF", null),
            ["canada"] = new("CA", null, "CAD", "BN"),
            ["mexico"] = new("MX", null, "MXN", "RFC"),
            ["argentina"] = new("AR", null, "ARS", "CUIT"),
            ["chile"] = new("CL", null, "CLP", "RUT"),
            ["colombia"] = new("CO", null, "COP", "NIT"),
            ["peru"] = new("PE", null, "PEN", "RUC"),
            ["uruguay"] = new("UY", null, "UYU", "RUT"),
            ["ecuador"] = new("EC", null, "USD", "RUC"),
            ["south-africa"] = new("ZA", null, "ZAR", "VAT"),
            ["kenya"] = new("KE", null, "KES", "PIN"),
            ["uganda"] = new("UG", null, "UGX", "TIN"),
            ["tanzania"] = new("TZ", null, "TZS", "TIN"),
            ["rwanda"] = new("RW", null, "RWF", "TIN"),
            ["ghana"] = new("GH", null, "GHS", "TIN"),
            ["morocco"] = new("MA", null, "MAD", "ICE"),
            ["algeria"] = new("DZ", null, "DZD", "NIF"),
            ["ethiopia"] = new("ET", null, "ETB", "TIN"),
            ["india"] = new("IN", null, "INR", "GSTIN"),
            ["china"] = new("CN", null, "CNY", "USCC"),
            ["south-korea"] = new("KR", null, "KRW", "BRN"),
            ["indonesia"] = new("ID", null, "IDR", "NPWP"),
            ["thailand"] = new("TH", null, "THB", "TIN"),
            ["vietnam"] = new("VN", null, "VND", "TIN"),
            ["philippines"] = new("PH", null, "PHP", "TIN"),
            ["bangladesh"] = new("BD", null, "BDT", "TIN"),
            ["sri-lanka"] = new("LK", null, "LKR", "TIN"),
            ["nepal"] = new("NP", null, "NPR", "PAN"),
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
        Routes.Values.Where(route => route.HasIbanStructure).ToFrozenDictionary(route => route.Country, StringComparer.Ordinal);

    /// <summary>Checks an electronic-format IBAN for this banking jurisdiction.</summary>
    public bool IsValidIban(string value) =>
        value is { Length: >= 15 and <= 34 } && bankFormat is not null && bankFormat.IsMatch(value) &&
        ValidCheckDigits(value, 2) && Mod97(value, 4) == 1;

    public override bool SupportsEndpoint(string scheme, string value) => scheme switch
    {
        "0088" => Gln(value) && value != "0000000000000",
        "0060" => Digits(value, 9) && value != "000000000",
        "0199" => value is { Length: 20 } && ValidCheckDigits(value, 18) && Mod97(value, 0) == 1,
        "0244" when Country == "NG" => NigerianOrganization(value),
        "9959" when Country == "US" => UsEmployer(value),
        // Participant registry 9.8 lists 9960, but Billing 3.1.0 EAS does not.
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
