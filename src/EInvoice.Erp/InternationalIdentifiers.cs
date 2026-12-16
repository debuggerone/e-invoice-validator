// Country-specific business references remain independent of network addresses.
using System.Text.RegularExpressions;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Erp;

public sealed partial class InternationalBilling
{
    private bool LegalRegistration => Country is "TW" or "CA" or "MA" or "CN" or "KR";

    /// <summary>Checks the documented compact business representation, not registration status.</summary>
    public bool MatchesBusinessIdentifier(string value)
    {
        if (value is not { Length: > 0 and <= 32 } || value.All(c => c == '0')) return false;
        return Country switch
        {
            "NG" => NigerianOrganization(value),
            "US" => UsEmployer(value),
            "TW" => TaiwanBusinessNumber(value),
            "CA" or "TZ" or "RW" or "LK" or "NP" => Digits(value, 9),
            "AR" or "PE" => Digits(value, 11),
            "MX" => Matches(value, "[A-ZÑ&]{3}[0-9]{6}[A-Z0-9]{3}"),
            "CL" => Matches(value, "[0-9]{7,8}[0-9K]"),
            "CO" or "UG" or "ET" or "KR" => Digits(value, 10),
            "UY" or "BD" => Digits(value, 12),
            "EC" or "TH" => Digits(value, 13),
            "ZA" => Digits(value, 10) && value[0] == '4',
            "KE" => Matches(value, "[A-Z][0-9]{9}[A-Z]"),
            "GH" => Matches(value, "[A-Z][0-9]{10}"),
            "MA" => Digits(value, 15),
            "DZ" => Digits(value, 15) || Digits(value, 20),
            "IN" => Matches(value, "[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][A-Z0-9]Z[A-Z0-9]"),
            "CN" => Matches(value, "[0-9A-HJ-NPQRTUWXY]{18}"),
            "ID" => Digits(value, 15) || Digits(value, 16),
            "VN" => Digits(value, 10) || Digits(value, 13),
            "PH" => Digits(value, 9) || Digits(value, 12) || Digits(value, 14),
            _ => false
        };
    }

    private static bool Matches(string value, string pattern) =>
        Regex.IsMatch(value, @"\A" + pattern + @"\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static bool UsEmployer(string value) =>
        value is { Length: 9 or 10 } && Matches(value, "[0-9]{2}-?[0-9]{7}") && !value.StartsWith("00", StringComparison.Ordinal);

    private static bool NigerianOrganization(string value)
    {
        if (!Digits(value, 13) || value[2] != '2') return false;
        var sum = 0;
        for (int i = 0; i < value.Length; i++)
        {
            int product = (value[i] - '0') * (i % 2 == 0 ? 1 : 2);
            sum += product / 10 + product % 10;
        }
        return sum % 10 == 0;
    }

    private static bool TaiwanBusinessNumber(string value)
    {
        if (!Digits(value, 8)) return false;
        ReadOnlySpan<int> weights = [1, 2, 1, 2, 1, 2, 4, 1];
        var sum = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            int product = (value[i] - '0') * weights[i];
            sum += product / 10 + product % 10;
        }
        return sum % 5 == 0 || (value[6] == '7' && (sum + 1) % 5 == 0);
    }

    /// <summary>Maps an explicitly supplied local business reference without replacing other party data.</summary>
    public InvoiceParty WithBusinessIdentifier(InvoiceParty party, string value, bool seller)
    {
        if (party.CountryCode != Country || !MatchesBusinessIdentifier(value))
            throw new ArgumentException($"Expected a {Country} {BusinessIdentifier} business identifier.");
        var existing = ReadBusinessIdentifier(party, seller);
        if (existing == value) return party;
        if (LegalRegistration && party.CompanyId is null && party.CompanyScheme is null)
            return party with { CompanyId = value };
        if (!LegalRegistration && seller && party.TaxRegistrationId is null && party.TaxRegistrationScheme is null)
            return party with { TaxRegistrationId = value, TaxRegistrationScheme = "FC" };
        if (!LegalRegistration && !seller && party.PartyLocalId is null)
            return party with { PartyLocalId = value };
        throw new InvalidDataException($"Ambiguous {Country} {BusinessIdentifier} mapping. The target field is occupied.");
    }

    /// <summary>Returns the compact value in the selected role only. Never infers an ID from an endpoint.</summary>
    public string? ReadBusinessIdentifier(InvoiceParty party, bool seller)
    {
        if (party.CountryCode != Country || BusinessIdentifier is null) return null;
        string? value = LegalRegistration ? (party.CompanyScheme is null ? party.CompanyId : null)
            : seller ? (party.TaxRegistrationScheme is null or "FC" ? party.TaxRegistrationId : null)
            : party.PartyLocalId;
        return value is not null && MatchesBusinessIdentifier(value) ? value : null;
    }

    public IEnumerable<Issue> InspectMarket(InvoiceDocument document)
    {
        if (document.CurrencyCode is "XAF" or "XOF" or "PYG" or "GNF" or "DJF" or "BIF" or "UGX" or "RWF" or "CLP" or "KRW" or "VND" &&
            document.Totals?.PayableAmount is decimal due && decimal.Truncate(due) != due)
            yield return new Issue("settlement", "warning",
                $"{document.CurrencyCode} settles in whole units. Agree on a rounding adjustment before payment.",
                "SETTLEMENT-FRACTION") { Location = "totals.payableAmount" };

        if (BusinessIdentifier is null) yield break;
        foreach (var (party, seller) in new[] { (document.Seller, true), (document.Buyer, false) })
        {
            if (party is null || party.CountryCode != Country) continue;
            var role = seller ? "seller" : "buyer";
            var candidates = new[] { party.CompanyScheme is null ? party.CompanyId : null,
                party.TaxRegistrationScheme is null or "FC" ? party.TaxRegistrationId : null, party.PartyLocalId };
            if (candidates.Concat(party.AdditionalIdentifiers.Where(i => i.Scheme is null).Select(i => i.Value))
                .OfType<string>().Where(MatchesBusinessIdentifier).Distinct(StringComparer.Ordinal).Take(2).Count() > 1)
                yield return new Issue("identifier", "warning",
                    $"Multiple possible {Country} {BusinessIdentifier} values. Confirm the {role} reference.",
                    "AMBIGUOUS-BUSINESS-ID") { Location = role };
        }
    }
}
