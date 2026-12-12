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
            if (parties.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var party in parties)
            {
                var ids = isCii ? party.Elements(ram + "GlobalID").Take(10001).ToArray() : party.Elements(cac + "PartyIdentification").Elements(cbc + "ID").Take(10001).ToArray();
                var legal = isCii ? party.Elements(ram + "SpecifiedLegalOrganization").Elements(ram + "ID").Take(10001).ToArray() : party.Elements(cac + "PartyLegalEntity").Elements(cbc + "CompanyID").Take(10001).ToArray();
                if (ids.Length > 10000 || legal.Length > 10000) { complete = false; continue; }
                var seller = isCii ? party.Name == ram + "SellerTradeParty" && party.Parent?.Name == ram + "ApplicableHeaderTradeAgreement" && party.Parent?.Parent?.Name == cii + "SupplyChainTradeTransaction" :
                    party.Name == cac + "Party" && party.Parent?.Name == cac + "AccountingSupplierParty";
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
                    if (value.Length != 9 || value.Any(c => c is < '0' or > '9'))
                        Add("BR-FR-32", "The applicable party identifier requires nine ASCII digits.");
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some party identifiers could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Any(issue => issue.Rule == rule)) return;
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Party identifiers could not be assessed unambiguously.")]);
}
