using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mandatory seller and buyer names and postal address groups in the published 1.4 invoice profiles.</summary>
public static class FrenchInvoice14PartyAddressSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is (basicWl or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[]? sellers, buyers;
            XElement[] representatives;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreement = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray() : [];
                if (tx.Length != 1 || agreement.Length > 1) return Incomplete();
                sellers = agreement.Elements(ram + "SellerTradeParty").Take(2).ToArray();
                buyers = agreement.Elements(ram + "BuyerTradeParty").Take(2).ToArray();
                representatives = agreement.Elements(ram + "SellerTaxRepresentativeTradeParty").Take(2).ToArray();
            }
            else
            {
                var supplier = root.Elements(cac + "AccountingSupplierParty").Take(2).ToArray();
                var customer = root.Elements(cac + "AccountingCustomerParty").Take(2).ToArray();
                sellers = supplier.Length > 1 ? null : supplier.Elements(cac + "Party").Take(2).ToArray();
                buyers = customer.Length > 1 ? null : customer.Elements(cac + "Party").Take(2).ToArray();
                representatives = root.Elements(cac + "TaxRepresentativeParty").Take(2).ToArray();
            }
            var issues = new List<Issue>();
            var complete = true;
            void RequireAddress(XElement[]? parties, string rule, string countryRule, string message)
            {
                if (parties is null || parties.Length > 1) { complete = false; return; }
                var addresses = parties.Elements(isCii ? ram + "PostalTradeAddress" : cac + "PostalAddress").Take(2).ToArray();
                if (addresses.Length > 1) { complete = false; return; }
                if (addresses.Length == 0) issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
                var parents = isCii ? addresses : addresses.Elements(cac + "Country").Take(2).ToArray();
                var countries = parents.Elements(isCii ? ram + "CountryID" : cbc + "IdentificationCode").Take(2).ToArray();
                if (parents.Length > 1 || countries.Length > 1 || countries.Any(country => country.HasElements)) { complete = false; return; }
                if (countries.Length == 0 || string.IsNullOrWhiteSpace(countries[0].Value))
                    issues.Add(new Issue("france-invoice-1.4", "error", "A postal country code is required.", countryRule));
                else if ((!isCii || profile.EndsWith("extended-ctc-fr", StringComparison.Ordinal)) &&
                    !FrenchInvoice14Country.Contains(countries[0].Value.Trim(' ', '\t', '\n', '\r'), isCii))
                    issues.Add(new Issue("france-invoice-1.4", "error", "The postal country code is outside the profile list.", "BR-CL-14"));
            }
            void RequireName(XElement[]? parties, string rule, string message)
            {
                if (parties is null || parties.Length > 1) { complete = false; return; }
                var parents = isCii ? parties : parties.Elements(cac + "PartyLegalEntity").Take(2).ToArray();
                var names = parents.Elements(isCii ? ram + "Name" : cbc + "RegistrationName").Take(2).ToArray();
                if (parents.Length > 1 || names.Length > 1 || names.Any(name => name.HasElements)) { complete = false; return; }
                if (names.Length == 0 || string.IsNullOrWhiteSpace(names[0].Value)) issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
            RequireName(sellers, "BR-06", "A seller name is required.");
            RequireName(buyers, "BR-07", "A buyer name is required.");
            RequireAddress(sellers, "BR-08", "BR-09", "A seller postal address is required.");
            // BASIC-WL does not require the buyer address under the 1.4 annex.
            if (profile != basicWl) RequireAddress(buyers, "BR-10", "BR-11", "A buyer postal address is required.");
            // The 1.4 BASIC-WL column excludes the representative rules.
            if (profile != basicWl)
            {
                if (representatives.Length > 1) complete = false;
                else if (representatives.Length == 1)
                {
                    var representative = representatives[0];
                    var nameParents = isCii ? representatives : representative.Elements(cac + "PartyName").Take(2).ToArray();
                    var names = nameParents.Elements(isCii ? ram + "Name" : cbc + "Name").Take(2).ToArray();
                    if (nameParents.Length > 1 || names.Length > 1 || names.Any(x => x.HasElements)) complete = false;
                    else if (names.Length == 0 || string.IsNullOrWhiteSpace(names[0].Value))
                        issues.Add(new Issue("france-invoice-1.4", "error", "A seller tax representative requires a name.", "BR-18"));
                    RequireAddress(representatives, "BR-19", "BR-20", "A seller tax representative requires a postal address.");
                    var registrations = representative.Elements(isCii ? ram + "SpecifiedTaxRegistration" : cac + "PartyTaxScheme").Take(10001).ToArray();
                    var unknown = registrations.Length > 10000;
                    var found = false;
                    foreach (var registration in registrations.Take(10000))
                    {
                        var ids = registration.Elements(isCii ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
                        if (ids.Length > 1 || ids.Any(id => id.HasElements)) { unknown = true; continue; }
                        if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value)) continue;
                        var schemes = isCii ? [] : registration.Elements(cac + "TaxScheme").Take(2).ToArray();
                        var schemeIds = schemes.Elements(cbc + "ID").Take(2).ToArray();
                        var scheme = isCii ? (string?)ids[0].Attribute("schemeID") : schemeIds.Length == 1 && !schemeIds[0].HasElements ? schemeIds[0].Value : null;
                        if (string.IsNullOrWhiteSpace(scheme) || schemes.Length > 1) { unknown = true; continue; }
                        if (isCii ? scheme == "VA" : string.Equals(scheme.Trim(), "VAT", StringComparison.OrdinalIgnoreCase))
                            found = true;
                    }
                    if (!found && unknown) complete = false;
                    else if (!found) issues.Add(new Issue("france-invoice-1.4", "error", "A seller tax representative requires a VAT identifier.", "BR-56"));
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "A party name or postal address group is ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoice postal address groups could not be assessed unambiguously.")]);
}
