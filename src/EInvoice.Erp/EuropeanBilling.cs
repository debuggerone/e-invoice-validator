// Regional BIS Billing routes. Scheme numbers follow OpenPeppol participant list 9.8.
// All documents still pass the caller's verified invoice or credit-note rules.
using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace EInvoice.Erp;

public sealed class EuropeanBilling : PeppolCountry
{
    private EuropeanBilling(string country) : base(country) { }

    public static IReadOnlyDictionary<string, EuropeanBilling> Routes { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["estonia"] = "EE", ["latvia"] = "LV", ["lithuania"] = "LT",
            ["finland"] = "FI", ["sweden"] = "SE", ["iceland"] = "IS",
            ["united-kingdom"] = "GB", ["ireland"] = "IE", ["greece"] = "GR",
            ["croatia"] = "HR", ["slovenia"] = "SI", ["serbia"] = "RS",
            ["montenegro"] = "ME", ["north-macedonia"] = "MK", ["bosnia-herzegovina"] = "BA",
            ["albania"] = "AL", ["bulgaria"] = "BG", ["cyprus"] = "CY",
            ["czechia"] = "CZ", ["slovakia"] = "SK", ["luxembourg"] = "LU",
            ["malta"] = "MT", ["portugal"] = "PT", ["andorra"] = "AD",
            ["liechtenstein"] = "LI", ["monaco"] = "MC", ["san-marino"] = "SM",
            ["vatican-city"] = "VA", ["turkiye"] = "TR", ["ukraine"] = "UA",
            ["moldova"] = "MD", ["belarus"] = "BY", ["georgia"] = "GE",
            ["armenia"] = "AM", ["azerbaijan"] = "AZ", ["kazakhstan"] = "KZ",
            ["russia"] = "RU", ["kosovo"] = "1A", ["northern-ireland"] = "XI"
        }.ToFrozenDictionary(pair => pair.Key, pair => new EuropeanBilling(pair.Value), StringComparer.Ordinal);

    public override bool SupportsEndpoint(string scheme, string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 35) return false;
        if (scheme == "0088") return Gln(value) && value != "0000000000000";
        if (scheme == "0060") return Digits(value, 9) && value != "000000000";

        return (Country, scheme) switch
        {
            ("EE", "0191") => Digits(value, 8) && value[0] is '1' or '7' or '8' or '9',
            ("LV", "0218") => Digits(value, 9) || Digits(value, 11) && value[0] is '4' or '5' or '6',
            ("LT", "0200") => LithuanianEntity(value),
            ("FI", "0216") => FinnishOvt(value),
            ("SE", "0007") => SwedishOrganisation(value),
            ("IS", "0196") => Digits(value, 10) && Weighted(value, [3,2,7,6,5,4,3,2,1]) % 11 == 0,
            ("SK", "0158") => Digits(value, 8) && Weighted(value, [8,7,6,5,4,3,2,1]) % 11 == 0,
            ("SK", "0245") => Digits(value, 10),
            ("LU", "0240") => Digits(value, 11),
            ("GR", "9933") => Digits(value, 9) && value != "000000000" &&
                Weighted(value, [256,128,64,32,16,8,4,2]) % 11 % 10 == value[8] - '0',
            ("HR", "9934") => CroatianOib(Strip(value, "HR")),
            _ => EuropeanVatAddress.Accepts(Country, scheme, value)
        };
    }

    private static int Weighted(string value, ReadOnlySpan<int> weights)
    {
        var sum = 0;
        for (int i = 0; i < weights.Length; i++) sum += weights[i] * (value[i] - '0');
        return sum;
    }

    private static string Strip(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.Ordinal) ? value[prefix.Length..] : value;

    private static bool SwedishOrganisation(string value)
    {
        if (!Digits(value, 10) || value == "0000000000") return false;
        int sum = 0;
        for (int i = 0; i < 10; i++)
        {
            var n = (value[i] - '0') * (i % 2 == 0 ? 2 : 1);
            sum += n / 10 + n % 10;
        }
        return sum % 10 == 0;
    }

    private static bool FinnishOvt(string value)
    {
        if (!Regex.IsMatch(value, @"\A0037[0-9]{8}[A-Z0-9]{0,5}\z")) return false;
        return value[4..12] != "00000000" && Weighted(value[4..12], [7,9,10,5,8,4,2,1]) % 11 == 0;
    }

    private static bool LithuanianEntity(string value)
    {
        if (!Digits(value, 9) || value == "000000000") return false;
        int check = Weighted(value, [1,2,3,4,5,6,7,8]) % 11;
        if (check == 10) check = Weighted(value, [3,4,5,6,7,8,9,1]) % 11;
        return check % 10 == value[8] - '0';
    }

    private static bool CroatianOib(string value)
    {
        if (!Digits(value, 11)) return false;
        int remainder = 10;
        foreach (var digit in value.AsSpan(0, 10))
        {
            int sum = (remainder + digit - '0') % 10;
            remainder = 2 * (sum == 0 ? 10 : sum) % 11;
        }
        return (11 - remainder) % 10 == value[10] - '0';
    }
}
