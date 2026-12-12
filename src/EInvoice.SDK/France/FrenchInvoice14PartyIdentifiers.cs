using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected published 1.4 party-identifier rules.</summary>
public static class FrenchInvoice14PartyIdentifiers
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
            var parties = root.Descendants().Where(p => isCii
                ? p.Name.Namespace == ram && p.Name.LocalName.EndsWith("TradeParty", StringComparison.Ordinal)
                : p.Name == cac + "Party" || p.Name == cac + "PayeeParty" || p.Name == cac + "TaxRepresentativeParty" || p.Name == cac + "ManufacturerParty" || p.Name == cac + "AgentParty").Take(10001).ToArray();

            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : [];
            // Factur-X profiles have their own code databases in the authenticated baseline.
            var checkLegalScheme = isUbl || (profiles.Length == 1 && !profiles[0].HasElements &&
                profiles[0].Value == "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr");
            var issues = new List<Issue>();
            var complete = parties.Length <= 10000;
            foreach (var party in parties.Take(10000))
            {
                var ids = isCii ? party.Elements(ram + "GlobalID").Take(10001).ToArray() : party.Elements(cac + "PartyIdentification").Elements(cbc + "ID").Take(10001).ToArray();
                var legal = isCii ? party.Elements(ram + "SpecifiedLegalOrganization").Elements(ram + "ID").Take(10001).ToArray() : party.Elements(cac + "PartyLegalEntity").Elements(cbc + "CompanyID").Take(10001).ToArray();
                if (ids.Length > 10000 || legal.Length > 10000) complete = false;
                var seller = isCii ? party.Name == ram + "SellerTradeParty" && party.Parent?.Name == ram + "ApplicableHeaderTradeAgreement" && party.Parent?.Parent?.Name == cii + "SupplyChainTradeTransaction" :
                    party.Name == cac + "Party" && party.Parent?.Name == cac + "AccountingSupplierParty" && party.Parent.Parent == root;
                var buyer = isCii ? party.Name == ram + "BuyerTradeParty" && party.Parent?.Name == ram + "ApplicableHeaderTradeAgreement" && party.Parent?.Parent?.Name == cii + "SupplyChainTradeTransaction" :
                    party.Name == cac + "Party" && party.Parent?.Name == cac + "AccountingCustomerParty" && party.Parent.Parent == root;
                var headerParty = (buyer || seller) && (isCii ? party.Parent?.Parent?.Parent : party.Parent?.Parent) == root;
                var representative = isCii
                    ? party.Name == ram + "SellerTaxRepresentativeTradeParty" && party.Parent?.Name == ram + "ApplicableHeaderTradeAgreement" &&
                      party.Parent?.Parent?.Name == cii + "SupplyChainTradeTransaction" && party.Parent?.Parent?.Parent == root
                    : party.Name == cac + "TaxRepresentativeParty" && party.Parent == root;
                if ((headerParty || representative) && checkLegalScheme)
                {
                    foreach (var id in legal)
                    {
                        if (id.Attribute("schemeID") is { } scheme && !ValidLegalScheme(scheme.Value))
                            Add("BR-CL-11", "The legal identifier scheme is outside the profile ICD list.", id);
                    }
                }
                if (representative)
                {
                    foreach (var registration in party.Elements(isCii ? ram + "SpecifiedTaxRegistration" : cac + "PartyTaxScheme"))
                    {
                        if (!isCii)
                        {
                            var groups = registration.Elements(cac + "TaxScheme").Take(2).ToArray();
                            var codes = groups.Elements(cbc + "ID").Take(2).ToArray();
                            if (groups.Length > 1 || codes.Length > 1 || codes.Any(code => code.HasElements))
                            { complete = false; continue; }
                            if (!string.Equals(codes.FirstOrDefault()?.Value.Trim(), "VAT", StringComparison.OrdinalIgnoreCase)) continue;
                        }
                        foreach (var id in registration.Elements(isCii ? ram + "ID" : cbc + "CompanyID"))
                        {
                            if (isCii && (string?)id.Attribute("schemeID") != "VA") continue;
                            if (id.HasElements) { complete = false; continue; }
                            if (!FrenchInvoice14Country.HasVatPrefix(id.Value, isCii))
                                Add("BR-CO-09", "The representative VAT identifier requires a recognized country prefix.", id);
                        }
                    }
                }
                if (headerParty)
                {
                    var repeatedLegalGroup = party.Elements(isCii ? ram + "SpecifiedLegalOrganization" : cac + "PartyLegalEntity").Skip(1).Any();
                    if (repeatedLegalGroup || legal.Length > 1 || legal.Any(id => id.HasElements)) complete = false;
                    var schemes = ids.Select(id => (string?)id.Attribute("schemeID")).ToArray();
                    if (schemes.Length > 1 && (schemes.Any(string.IsNullOrWhiteSpace) || schemes.Distinct(StringComparer.Ordinal).Count() != schemes.Length))
                        Add("BR-FR-CO-10", "Multiple party identifiers require distinct schemes.", party);

                    var siren = legal.Length == 1 && (string?)legal[0].Attribute("schemeID") == "0002" ? legal[0].Value : null;
                    var ambiguousSiren = repeatedLegalGroup || legal.Length > 1 || legal.Any(id => id.HasElements || id.Attribute("schemeID") is null);
                    // BR-FR-09 explicitly checks the first SIRET for each party.
                    foreach (var siret in ids.Where(id => (string?)id.Attribute("schemeID") == "0009").Take(1))
                    {
                        if (siret.HasElements) { complete = false; continue; }
                        // XPath's \d and substring count Unicode decimal digits
                        // and scalar values, not just ASCII or UTF-16 code units.
                        var digits = siret.Value.EnumerateRunes().ToArray();
                        if (digits.Length != 14 || digits.Any(c => Rune.GetUnicodeCategory(c) != UnicodeCategory.DecimalDigitNumber))
                            Add("BR-FR-09", "A SIRET requires fourteen digits.", siret);
                        // Only the prefix comparison depends on identifying the legal SIREN.
                        else if (ambiguousSiren)
                            complete = false;
                        else if (siren != string.Concat(digits.Take(9).Select(digit => digit.ToString())))
                            Add("BR-FR-09", "The SIRET prefix must match the party's legal SIREN.", siret);
                    }

                    foreach (var routingId in ids.Where(id => (string?)id.Attribute("schemeID") == "0224"))
                    {
                        if (routingId.HasElements) complete = false;
                        else if (!ValidRoutingValue(routingId.Value))
                            Add("BR-FR-24", "The private routing code contains a character outside the published 0224 syntax.", routingId);
                    }

                    var endpoints = (isCii ? party.Elements(ram + "URIUniversalCommunication").Elements(ram + "URIID")
                        : party.Elements(cbc + "EndpointID")).Take(10001).ToArray();
                    if (endpoints.Length > 1) complete = false;
                    foreach (var endpoint in endpoints.Take(10000))
                    {
                        if (endpoint.HasElements) { complete = false; continue; }
                        if (FrenchBoundedXml.ExceedsCharacterLimit(endpoint.Value, 125))
                            Add("BR-FR-25", "An electronic address exceeds 125 characters.", endpoint);
                        if ((string?)endpoint.Attribute("schemeID") == "0225" && !ValidRoutingValue(endpoint.Value))
                            Add("BR-FR-23", "The routing identifier contains a character outside the published 0225 syntax.", endpoint);
                    }
                }
                if (!seller && ids.Any(id => (string?)id.Attribute("schemeID") == "0231"))
                    Add("BR-FR-CO-11", "The single-taxable-entity identifier is restricted to the seller.");
                // BR-FR-32 applies 0231 to private IDs only, and the 1.4
                // Schematron normalizes XML whitespace around each identifier.
                foreach (var id in ids.Concat(legal.Where(id => (string?)id.Attribute("schemeID") == "0002")))
                {
                    var scheme = (string?)id.Attribute("schemeID");
                    if (scheme is not ("0002" or "0231")) continue;
                    if (id.HasElements) { complete = false; continue; }
                    var value = id.Value.Trim(' ', '\t', '\r', '\n');
                    // XML Schema regex \d denotes Unicode decimal digits;
                    // count scalar values as XPath does, not UTF-16 code units.
                    var digits = value.EnumerateRunes().ToArray();
                    if (digits.Length != 9 || digits.Any(c => Rune.GetUnicodeCategory(c) != UnicodeCategory.DecimalDigitNumber))
                        Add("BR-FR-32", "The applicable party identifier requires nine decimal digits.");
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some party identifiers could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message, XElement? element = null)
            {
                if (issues.Count >= 999) { complete = false; return; }
                var location = element as IXmlLineInfo;
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule)
                {
                    Line = location?.HasLineInfo() == true ? location.LineNumber : null,
                    Column = location?.HasLineInfo() == true ? location.LinePosition : null
                });
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static bool ValidLegalScheme(string scheme)
    {
        var code = scheme.Trim(' ', '\t', '\r', '\n');
        if (code.Length != 4 || !code.All(char.IsAsciiDigit)) return false;
        var number = int.Parse(code, System.Globalization.CultureInfo.InvariantCulture);
        return number is >= 2 and <= 91 or >= 93 and <= 102 or >= 104 and <= 180 or >= 183 and <= 248;
    }

    // Both routing schemes use the same character class in the executable 1.4 rules.
    private static bool ValidRoutingValue(string value) =>
        value.Length > 0 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '_' or '.');

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Party identifiers could not be assessed unambiguously.")]);
}
