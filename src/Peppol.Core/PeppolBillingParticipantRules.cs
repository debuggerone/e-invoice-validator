// Validates participant identifiers for Peppol billing.

namespace Peppol.Core;

/// <summary>Fatal identifier checks from the pinned Peppol BIS Billing Schematron.</summary>
public static class PeppolBillingParticipantRules
{
    public sealed record Warning(string Rule, string Scheme, string Value);
    private const string Billing = "##urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0::2.1";

    public static bool Applies(Capability capability) => capability.DocumentType.EndsWith(Billing, StringComparison.Ordinal) &&
        (capability.DocumentType.StartsWith("urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice", StringComparison.Ordinal) ||
         capability.DocumentType.StartsWith("urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2::CreditNote", StringComparison.Ordinal));

    /// <summary>Checks endpoint identifiers in a Billing UBL payload. Other invoice rules require the validator.</summary>
    public static IReadOnlyList<Warning> ValidateEndpoints(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Length is 0 or > 20_000_000)
            throw new ArgumentException("Invalid Billing document size.", nameof(payload));
        using var stream = new MemoryStream(payload, writable: false);
        using var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 20_000_000
        });
        var document = System.Xml.Linq.XDocument.Load(reader);
        System.Xml.Linq.XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        System.Xml.Linq.XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var warnings = new List<Warning>();
        foreach (var endpoint in document.Descendants().Where(x => x.Name == cbc + "EndpointID" || x.Name == cbc + "CompanyID" ||
                     x.Name == cbc + "ID" && x.Parent?.Name == cac + "PartyIdentification"))
        {
            var scheme = (string?)endpoint.Attribute("schemeID");
            if (scheme is null || scheme.Length != 4)
                continue;
            Validate(new Participant("iso6523-actorid-upis", scheme + ":" + endpoint.Value));
            var value = endpoint.Value.Trim(' ', '\t', '\r', '\n');
            var rule = scheme switch
            {
                "0201" when !Match(value, "[A-Za-z0-9]{6}") => "PEPPOL-COMMON-R044",
                "0210" when !ItalianFiscalCode(value) => "PEPPOL-COMMON-R045",
                "9907" when endpoint.Name == cbc + "EndpointID" && !ItalianFiscalCode(value) => "PEPPOL-COMMON-R046",
                "0211" when value.StartsWith("IT", StringComparison.OrdinalIgnoreCase) &&
                    (!Match(value[2..], "[0-9]{11}") || !Luhn(value[2..])) => "PEPPOL-COMMON-R047",
                "0106" when !Match(value, "[0-9]{8}") => "PEPPOL-COMMON-R054",
                "0190" when !Match(value, "[0-9]{20}") => "PEPPOL-COMMON-R055",
                "9944" when !Match(value, "NL[0-9]{9}B[0-9]{2}") => "PEPPOL-COMMON-R056-1",
                "0217" when !Match(value, "[0-9]{12}") => "PEPPOL-COMMON-R057",
                _ => null
            };
            if (rule is not null)
                warnings.Add(new Warning(rule, scheme, value));
        }
        foreach (var tax in document.Descendants(cac + "PartyTaxScheme"))
        {
            if (!tax.Elements(cac + "TaxScheme").Any(x => x.Elements(cbc + "ID").Any(id => id.Value.Trim() == "VAT")))
                continue;
            foreach (var id in tax.Elements(cbc + "CompanyID"))
            {
                var value = id.Value.Trim(' ', '\t', '\r', '\n');
                if (value.StartsWith("NL", StringComparison.Ordinal) && !Match(value, "NL[0-9]{9}B[0-9]{2}"))
                    warnings.Add(new Warning("PEPPOL-COMMON-R056-2", "VAT", value));
            }
        }
        return warnings;
    }

    private static bool Match(string value, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(value,
        "\\A(?:" + pattern + ")\\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant |
        System.Text.RegularExpressions.RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1));
    private static bool ItalianFiscalCode(string value) => Match(value, "[0-9]{11}") ||
        Match(value, "[A-Za-z]{6}[0-9]{2}[A-Za-z][0-9]{2}.{3}[0-9][A-Za-z]");

    public static void Validate(Participant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        var separator = participant.Value.IndexOf(':');
        if (separator != 4)
            throw new ArgumentException("Invalid participant identifier.", nameof(participant));
        var scheme = participant.Value[..separator];
        var value = participant.Value[(separator + 1)..];
        if (scheme is "0088" or "0192" or "0208" or "0007" or "0151")
            value = value.Trim(' ', '\t', '\r', '\n');
        static bool Digits(string s) => s.Length > 0 && s.All(char.IsAsciiDigit);
        var valid = scheme switch
        {
            "0088" => Digits(value) && Gln(value),
            "0192" => value.Length == 9 && Digits(value) && Norwegian(value),
            "0184" => value.Length == 8 && Digits(value) || value.Length == 10 && value.StartsWith("DK", StringComparison.Ordinal) && Digits(value[2..]),
            "0096" => value.Length == 10 && Digits(value),
            "0198" => value.Length == 10 && value.StartsWith("DK", StringComparison.Ordinal) && Digits(value[2..]),
            "0208" => value.Length == 10 && Digits(value) && Belgian(value),
            "0007" => value.Length == 10 && Digits(value) && Luhn(value),
            "0151" => value.Length == 11 && Digits(value) && Abn(value),
            _ => true
        };
        if (!valid)
            throw new ArgumentException("Participant identifier fails the Peppol Billing scheme rule.", nameof(participant));
    }

    private static bool Gln(string value)
    {
        var sum = 0;
        for (var i = value.Length - 2; i >= 0; i--)
            sum += (value[i] - '0') * ((value.Length - 2 - i) % 2 == 0 ? 3 : 1);
        return (10 - sum % 10) % 10 == value[^1] - '0';
    }

    private static bool Norwegian(string value)
    {
        var sum = 0;
        for (var i = 7; i >= 0; i--)
            sum += (value[i] - '0') * ((7 - i) % 6 + 2);
        return value.Any(c => c != '0') && (11 - sum % 11) % 11 == value[8] - '0';
    }

    private static bool Belgian(string value) =>
        int.Parse(value[8..], System.Globalization.CultureInfo.InvariantCulture) ==
        97 - int.Parse(value[..8], System.Globalization.CultureInfo.InvariantCulture) % 97;

    private static bool Luhn(string value)
    {
        var sum = 0;
        for (var i = 0; i < value.Length; i++)
        {
            var n = value[i] - '0';
            if ((value.Length - i) % 2 == 0)
            {
                n *= 2;
                if (n > 9)
                    n -= 9;
            }
            sum += n;
        }
        return sum % 10 == 0;
    }

    private static bool Abn(string value)
    {
        int[] weights = [10, 1, 3, 5, 7, 9, 11, 13, 15, 17, 19];
        var sum = -(weights[0]);
        for (var i = 0; i < weights.Length; i++)
            sum += (value[i] - '0') * weights[i];
        return sum % 89 == 0;
    }
}
