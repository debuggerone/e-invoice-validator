using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 seller identification presence (BR-CO-26).</summary>
public static class FrenchInvoice14SellerIdentifierSupplement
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
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] sellers;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreements = tx.Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                if (tx.Length > 1 || agreements.Length > 1) return Incomplete();
                sellers = agreements.Elements(ram + "SellerTradeParty").Take(2).ToArray();
            }
            else
            {
                var supplier = root.Elements(cac + "AccountingSupplierParty").Take(2).ToArray();
                if (supplier.Length > 1) return Incomplete();
                sellers = supplier.Elements(cac + "Party").Take(2).ToArray();
            }
            if (sellers.Length > 1) return Incomplete();
            var found = false;
            var unknown = false;
            if (sellers.Length == 1)
            {
                var seller = sellers[0];
                var identifiers = isCii ? seller.Elements().Where(e => e.Name == ram + "ID" || e.Name == ram + "GlobalID").Take(10001).ToArray() : seller.Elements(cac + "PartyIdentification").Elements(cbc + "ID").Take(10001).ToArray();
                if (identifiers.Length > 10000) unknown = true;
                foreach (var id in identifiers.Take(10000))
                {
                    if (id.HasElements) { unknown = true; continue; }
                    // The published UBL assertion excludes SEPA payment identifiers.
                    if (!isCii && (string?)id.Attribute("schemeID") == "SEPA") continue;
                    if (!string.IsNullOrWhiteSpace(id.Value)) found = true;
                }
                var legalGroups = seller.Elements(isCii ? ram + "SpecifiedLegalOrganization" : cac + "PartyLegalEntity").Take(2).ToArray();
                var legalIds = legalGroups.Elements(isCii ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
                if (legalGroups.Length > 1 || legalIds.Length > 1 || legalIds.Any(id => id.HasElements)) unknown = true;
                else if (legalIds.Any(id => !string.IsNullOrWhiteSpace(id.Value))) found = true;
                var registrations = seller.Elements(isCii ? ram + "SpecifiedTaxRegistration" : cac + "PartyTaxScheme").Take(10001).ToArray();
                if (registrations.Length > 10000) unknown = true;
                foreach (var registration in registrations.Take(10000))
                {
                    var ids = registration.Elements(isCii ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
                    if (ids.Length > 1 || ids.Any(id => id.HasElements)) { unknown = true; continue; }
                    if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value)) continue;
                    var schemes = isCii ? [] : registration.Elements(cac + "TaxScheme").Take(2).ToArray();
                    var schemeIds = schemes.Elements(cbc + "ID").Take(2).ToArray();
                    var scheme = isCii ? (string?)ids[0].Attribute("schemeID") : schemeIds.Length == 1 && !schemeIds[0].HasElements ? schemeIds[0].Value : null;
                    if (string.IsNullOrWhiteSpace(scheme) || schemes.Length > 1) { unknown = true; continue; }
                    if (isCii ? scheme == "VA" : string.Equals(scheme.Trim(), "VAT", StringComparison.OrdinalIgnoreCase)) found = true;
                }
            }
            if (found) return new(true, []);
            if (unknown) return Incomplete();
            return new(true, [new Issue("france-invoice-1.4", "error", "The seller requires an identifier, legal registration identifier or VAT identifier.", "BR-CO-26")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Seller identification could not be assessed unambiguously.")]);
}
