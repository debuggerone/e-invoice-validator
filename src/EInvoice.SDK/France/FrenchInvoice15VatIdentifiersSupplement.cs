using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks category-dependent seller and buyer identifier requirements.</summary>
public static class FrenchInvoice15VatIdentifiersSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile != En && profile != Ctc && !(isCii && profile is (BasicWl or Basic or Fx))) return Incomplete();
            XElement[] lines, adjustments, seller, buyer, representative;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                var agreements = tx[0].Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                var settlements = tx[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (agreements.Length > 1 || settlements.Length > 1) return Incomplete();
                seller = agreements.Elements(ram + "SellerTradeParty").Take(2).ToArray();
                buyer = agreements.Elements(ram + "BuyerTradeParty").Take(2).ToArray();
                representative = agreements.Elements(ram + "SellerTaxRepresentativeTradeParty").Take(2).ToArray();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                adjustments = settlements.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
            }
            else
            {
                var sellerContainers = root.Elements(cac + "AccountingSupplierParty").Take(2).ToArray();
                var buyerContainers = root.Elements(cac + "AccountingCustomerParty").Take(2).ToArray();
                if (sellerContainers.Length > 1 || buyerContainers.Length > 1) return Incomplete();
                seller = sellerContainers.Elements(cac + "Party").Take(2).ToArray();
                buyer = buyerContainers.Elements(cac + "Party").Take(2).ToArray();
                representative = root.Elements(cac + "TaxRepresentativeParty").Take(2).ToArray();
                lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                adjustments = root.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
            }
            if (lines.Length > 10000 || adjustments.Length > 10000 || seller.Length > 1 || buyer.Length > 1 || representative.Length > 1) return Incomplete();
            // Null means the mapped identification cannot be classified unambiguously.
            bool? TaxId(XElement? party, string scheme)
            {
                if (party is null) return false;
                var groups = party.Elements(isCii ? ram + "SpecifiedTaxRegistration" : cac + "PartyTaxScheme").Take(10001).ToArray();
                if (groups.Length > 10000) return null;
                var unknown = false;
                foreach (var group in groups)
                {
                    var schemes = isCii ? [] : group.Elements(cac + "TaxScheme").Take(2).ToArray();
                    var schemeIds = isCii ? [] : schemes.Length == 1 ? schemes[0].Elements(cbc + "ID").Take(2).ToArray() : [];
                    var ids = group.Elements(isCii ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
                    if (ids.Length > 1 || ids.Any(id => id.HasElements)) { unknown = true; continue; }
                    if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value)) continue;
                    var code = isCii ? (string?)ids[0].Attribute("schemeID") : schemeIds.Length == 1 && !schemeIds[0].HasElements ? schemeIds[0].Value : null;
                    if (string.IsNullOrWhiteSpace(code)) { unknown = true; continue; }
                    if (code == (isCii && scheme == "VAT" ? "VA" : scheme)) return true;
                }
                return unknown ? null : false;
            }
            bool? LegalId(XElement? party)
            {
                if (party is null) return false;
                var groups = party.Elements(isCii ? ram + "SpecifiedLegalOrganization" : cac + "PartyLegalEntity").Take(2).ToArray();
                if (groups.Length > 1) return null;
                var ids = groups.Elements(isCii ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) return null;
                return ids.Length == 1 && !string.IsNullOrWhiteSpace(ids[0].Value);
            }
            static bool? Or(params bool?[] facts) => facts.Any(f => f == true) ? true : facts.Any(f => f is null) ? null : false;
            var sellerVat = TaxId(seller.SingleOrDefault(), "VAT");
            var sellerFiscal = TaxId(seller.SingleOrDefault(), "FC");
            var repVat = TaxId(representative.SingleOrDefault(), "VAT");
            var buyerVat = TaxId(buyer.SingleOrDefault(), "VAT");
            var buyerLegal = LegalId(buyer.SingleOrDefault());
            var triggers = new HashSet<(string Category, int Position)>();
            var complete = true;
            void Read(IEnumerable<XElement> candidates, int position)
            {
                var taxes = candidates.Take(10001).ToArray();
                if (taxes.Length > 10000) { complete = false; return; }
                foreach (var tax in taxes)
                {
                    if (!FrenchInvoice15VatAssignment.TryIsVatTax(tax, isCii, out var isVat)) { complete = false; continue; }
                    if (!isVat) continue;
                    var categories = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                    if (categories.Length != 1 || categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value)) { complete = false; continue; }
                    if (categories[0].Value is "S" or "Z" or "E" or "AE" or "K" or "G" ||
                        (profile != BasicWl && categories[0].Value is ("L" or "M")) ||
                        (categories[0].Value == "O" && position is (3 or 4) && profile is (BasicWl or Basic or En))) triggers.Add((categories[0].Value, position));
                }
            }
            if (profile != BasicWl)
            foreach (var line in lines)
            {
                var parents = line.Elements(isCii ? ram + "SpecifiedLineTradeSettlement" : cac + "Item").Take(2).ToArray();
                if (parents.Length > 1) { complete = false; continue; }
                if (parents.Length == 1) Read(parents[0].Elements(isCii ? ram + "ApplicableTradeTax" : cac + "ClassifiedTaxCategory"), 2);
            }
            foreach (var adjustment in adjustments)
            {
                var containers = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                var flags = isCii ? containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [] : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0")) { complete = false; continue; }
                Read(adjustment.Elements(isCii ? ram + "CategoryTradeTax" : cac + "TaxCategory"), flags[0].Value.Trim() is "true" or "1" ? 4 : 3);
            }
            var issues = new List<Issue>();
            // The supplied 1.4 annex and executable rule accept any of BT-29, BT-30 or BT-31.
            if (seller.Length != 1) complete = false;
            else
            {
                var sellerIdentifiers = isCii
                    ? seller[0].Elements().Where(e => e.Name == ram + "ID" || e.Name == ram + "GlobalID").Take(10001).ToArray()
                    : seller[0].Elements(cac + "PartyIdentification").Elements(cbc + "ID").Take(10001).ToArray();
                var unknownIdentifier = sellerIdentifiers.Length > 10000 || sellerIdentifiers.Any(id => id.HasElements);
                var hasIdentifier = sellerIdentifiers.Any(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value) &&
                    (isCii || (string?)id.Attribute("schemeID") != "SEPA"));
                var sellerLegal = LegalId(seller[0]);
                if (!hasIdentifier && sellerLegal != true && sellerVat != true)
                {
                    if (unknownIdentifier || sellerLegal is null || sellerVat is null) complete = false;
                    else issues.Add(new Issue("france-invoice-1.5", "error", "The seller requires an identifier, legal registration identifier or VAT identifier.", "BR-CO-26"));
                }
            }
            if (representative.Length == 1)
            {
                var nameParents = isCii ? representative : representative[0].Elements(cac + "PartyName").Take(2).ToArray();
                var names = nameParents.Elements(isCii ? ram + "Name" : cbc + "Name").Take(2).ToArray();
                if (nameParents.Length > 1 || names.Length > 1 || names.Any(name => name.HasElements)) complete = false;
                else if (names.Length == 0 || string.IsNullOrWhiteSpace(names[0].Value))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A seller tax representative requires a name.", "BR-18"));
                var addresses = representative[0].Elements(isCii ? ram + "PostalTradeAddress" : cac + "PostalAddress").Take(2).ToArray();
                if (addresses.Length > 1) complete = false;
                else
                {
                    if (addresses.Length == 0)
                        issues.Add(new Issue("france-invoice-1.5", "error", "A seller tax representative requires a postal address.", "BR-19"));
                    var countryParents = isCii ? addresses : addresses.Elements(cac + "Country").Take(2).ToArray();
                    var countries = countryParents.Elements(isCii ? ram + "CountryID" : cbc + "IdentificationCode").Take(2).ToArray();
                    if (countryParents.Length > 1 || countries.Length > 1 || countries.Any(country => country.HasElements)) complete = false;
                    else if (countries.Length == 0 || string.IsNullOrWhiteSpace(countries[0].Value))
                        issues.Add(new Issue("france-invoice-1.5", "error", "A seller tax representative requires a postal country code.", "BR-20"));
                }
                if (repVat is null) complete = false;
                else if (repVat == false)
                    issues.Add(new Issue("france-invoice-1.5", "error", "A seller tax representative requires a VAT identifier.", "BR-56"));
            }
            foreach (var (category, position) in triggers)
            {
                if (category == "O")
                {
                    var forbidden = Or(sellerVat, repVat, buyerVat);
                    if (forbidden == true) issues.Add(new Issue("france-invoice-1.5", "error", "An out-of-scope document adjustment prohibits seller, representative and buyer VAT identifiers.", "BR-O-0" + position));
                    else if (forbidden is null) complete = false;
                    continue;
                }
                var sellerRequired = category is "K" or "G" ? Or(sellerVat, repVat) : Or(sellerVat, sellerFiscal, repVat);
                var buyerRequired = category switch { "AE" => Or(buyerVat, buyerLegal), "K" => buyerVat, _ => true };
                if (sellerRequired == false || buyerRequired == false)
                {
                    var suffix = category switch { "K" => "IC", "L" => "IG", "M" => "IP", _ => category };
                    issues.Add(new Issue("france-invoice-1.5", "error", "This VAT category requires mapped seller and/or buyer tax identifiers.", "BR-" + suffix + "-0" + position));
                }
                else if (sellerRequired is null || buyerRequired is null) complete = false;
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some VAT categories or party identifiers could not be established unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException or InvalidOperationException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "VAT category identifier requirements could not be assessed.")]);
}
