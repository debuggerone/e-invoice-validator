using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated franchise and seller registration facts bound to the exact invoice.</summary>
public sealed record FrenchInvoice14FranchiseEvidence(string InputSha256, bool? IsFranchise, bool? SellerHasVatNumber, string? SellerLegalSiren);

/// <summary>Checks selected published 1.4 franchise requirements (BR-FR-CO-16).</summary>
public static class FrenchInvoice14FranchiseSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice14FranchiseEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (evidence is null || evidence.IsFranchise is null || !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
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
            XElement[] sellers, breakdowns;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreement = tx.Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || agreement.Length > 1 || settlements.Length > 1) return Incomplete();
                sellers = agreement.Elements(ram + "SellerTradeParty").Take(2).ToArray();
                breakdowns = settlements.Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
            }
            else
            {
                var suppliers = root.Elements(cac + "AccountingSupplierParty").Take(2).ToArray();
                if (suppliers.Length > 1) return Incomplete();
                sellers = suppliers.Elements(cac + "Party").Take(2).ToArray();
                breakdowns = root.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").Take(10001).ToArray();
            }
            // Ambiguous seller details do not prevent an independent VAT
            // breakdown finding; the seller-dependent branch handles them below.
            if (breakdowns.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            var found = false;
            var unknown = false;
            foreach (var breakdown in breakdowns)
            {
                var tax = isCii ? [breakdown] : breakdown.Elements(cac + "TaxCategory").Take(2).ToArray();
                if (tax.Length != 1 || !FrenchInvoice14VatScheme.TryClassify(tax[0], isCii, out var vat)) { unknown = true; continue; }
                if (!vat) continue;
                var categories = tax[0].Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                var reasons = tax[0].Elements(isCii ? ram + "ExemptionReasonCode" : cbc + "TaxExemptionReasonCode").Take(2).ToArray();
                if (categories.Length > 1 || reasons.Length > 1 || categories.Any(x => x.HasElements) || reasons.Any(x => x.HasElements)) { unknown = true; continue; }
                // The published UBL rules normalize category whitespace;
                // CII compares the category text literally.
                var category = categories.Length == 1 ? categories[0].Value : null;
                if (!isCii) category = category?.Trim(' ', '\t', '\r', '\n');
                if (category == "E" && reasons.Length == 1 && reasons[0].Value == "VATEX-FR-FRANCHISE") found = true;
            }
            // An unclassifiable VAT breakdown could itself contain the franchise
            // code, so it cannot establish consistency with non-franchise evidence.
            if (evidence.IsFranchise == false) return found || unknown ? Incomplete() : new(true, []);
            if (!found && unknown) complete = false;
            else if (!found) issues.Add(Error("A franchise invoice requires an exempt VAT breakdown with the franchise exemption code."));
            if (evidence.SellerHasVatNumber is null) complete = false;
            else if (evidence.SellerHasVatNumber == false)
            {
                var siren = evidence.SellerLegalSiren;
                if (siren is null || siren.Length != 9 || siren.Any(c => c is < '0' or > '9') || sellers.Length != 1) complete = false;
                else
                {
                    var seller = sellers[0];
                    var legal = seller.Elements(isCii ? ram + "SpecifiedLegalOrganization" : cac + "PartyLegalEntity").Take(2).ToArray();
                    var legalIds = legal.Elements(isCii ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
                    // A classified SIREN may bind an unmarked legal ID, but
                    // cannot reclassify an explicitly different identifier scheme.
                    if (legal.Length != 1 || legalIds.Length != 1 || legalIds[0].HasElements ||
                        (legalIds[0].Attribute("schemeID") is { } scheme && scheme.Value != "0002") ||
                        legalIds[0].Value.Trim(' ', '\t', '\r', '\n') != siren) complete = false;
                    else
                    {
                        var registrations = seller.Elements(isCii ? ram + "SpecifiedTaxRegistration" : cac + "PartyTaxScheme").Take(10001).ToArray();
                        var fiscal = new List<string>();
                        var unknownRegistration = registrations.Length > 10000;
                        foreach (var registration in registrations.Take(10000))
                        {
                            var ids = registration.Elements(isCii ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
                            var schemes = isCii ? [] : registration.Elements(cac + "TaxScheme").Take(2).ToArray();
                            var schemeIds = schemes.Elements(cbc + "ID").Take(2).ToArray();
                            if (ids.Length > 1 || ids.Any(id => id.HasElements) || schemes.Length > 1 || schemeIds.Length > 1 || schemeIds.Any(id => id.HasElements)) { unknownRegistration = true; continue; }
                            if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value)) continue;
                            var taxScheme = isCii ? (string?)ids[0].Attribute("schemeID") : schemeIds.SingleOrDefault()?.Value.Trim();
                            if (string.IsNullOrWhiteSpace(taxScheme)) { unknownRegistration = true; continue; }
                            if (string.Equals(taxScheme, isCii ? "VA" : "VAT", StringComparison.OrdinalIgnoreCase)) { unknownRegistration = true; continue; }
                            if (string.Equals(taxScheme, "FC", StringComparison.OrdinalIgnoreCase)) fiscal.Add(ids[0].Value);
                        }
                        if (fiscal.Count == 1 && fiscal[0] == siren && !unknownRegistration) { }
                        else if (unknownRegistration || fiscal.Count > 1) complete = false;
                        else issues.Add(Error("A seller without a VAT number must repeat its SIREN as its fiscal identifier."));
                    }
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Franchise or seller registration facts could not be established unambiguously.", "BR-FR-CO-16"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static Issue Error(string message) => new("france-invoice-1.4", "error", message, "BR-FR-CO-16");
    private static FrenchInvoice15BusinessResult Incomplete() => new(false,
        [new Issue("france-invoice-1.4", "information", "Franchise evidence is missing, mismatched or ambiguous.", "BR-FR-CO-16")]);
}
