// Checks French multi-seller and bidirectional invoice group structure.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks group counts, line subtypes, parties and document types for S8/B8/M8 and S9/B9/M9.</summary>
public static class FrenchMultiSeller15Structure
{
    private static readonly HashSet<string> SelfBilling = new(StringComparer.Ordinal) { "389", "261", "501", "500", "502", "471", "473" };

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
            string? process, type, seller, buyer;
            (string? Subtype, string? Parent, string? Seller)[] lines;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                process = (string?)root.Element(cii + "ExchangedDocumentContext")?.Element(ram + "BusinessProcessSpecifiedDocumentContextParameter")?.Element(ram + "ID");
                type = (string?)root.Element(cii + "ExchangedDocument")?.Element(ram + "TypeCode");
                var transaction = root.Element(cii + "SupplyChainTradeTransaction");
                var agreement = transaction?.Element(ram + "ApplicableHeaderTradeAgreement");
                seller = (string?)agreement?.Element(ram + "SellerTradeParty")?.Element(ram + "SpecifiedLegalOrganization")?.Element(ram + "ID");
                buyer = (string?)agreement?.Element(ram + "BuyerTradeParty")?.Element(ram + "SpecifiedLegalOrganization")?.Element(ram + "ID");
                lines = (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? []).Select(l =>
                    ((string?)l.Element(ram + "AssociatedDocumentLineDocument")?.Element(ram + "LineStatusReasonCode"),
                     (string?)l.Element(ram + "AssociatedDocumentLineDocument")?.Element(ram + "ParentLineID"),
                     (string?)l.Element(ram + "SpecifiedLineTradeAgreement")?.Element(ram + "ItemSellerTradeParty")?.Element(ram + "SpecifiedLegalOrganization")?.Element(ram + "ID"))).ToArray();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                process = (string?)root.Element(cbc + "ProfileID");
                type = (string?)root.Element(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
                var documentId = (string?)root.Element(cbc + "ID");
                if (string.IsNullOrWhiteSpace(documentId)) return Incomplete();
                seller = (string?)root.Element(cac + "AccountingSupplierParty")?.Element(cac + "Party")?.Element(cac + "PartyLegalEntity")?.Element(cbc + "CompanyID");
                buyer = (string?)root.Element(cac + "AccountingCustomerParty")?.Element(cac + "Party")?.Element(cac + "PartyLegalEntity")?.Element(cbc + "CompanyID");
                lines = root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine").Select(l =>
                {
                    var refs = l.Elements(cac + "BillingReference").Where(r => (string?)r.Element(cac + "InvoiceDocumentReference")?.Element(cbc + "ID") == documentId &&
                        (r.Element(cac + "InvoiceDocumentReference")?.Element(cbc + "DocumentStatusCode") is not null ||
                         r.Element(cac + "BillingReferenceLine")?.Element(cbc + "ID") is not null)).Take(2).ToArray();
                    if (refs.Length > 1) throw new InvalidDataException("Ambiguous line reference.");
                    var reference = refs.SingleOrDefault();
                    return ((string?)reference?.Element(cac + "InvoiceDocumentReference")?.Element(cbc + "DocumentStatusCode"),
                        (string?)reference?.Element(cac + "BillingReferenceLine")?.Element(cbc + "ID"),
                        (string?)l.Element(cac + "Item")?.Element(cac + "ManufacturerParty")?.Element(cac + "PartyLegalEntity")?.Element(cbc + "CompanyID"));
                }).ToArray();
            }
            else return Incomplete();
            var multi = process is "S8" or "B8" or "M8";
            var bidirectional = process is "S9" or "B9" or "M9";
            if (!multi && !bidirectional) return new(true, []);
            if (string.IsNullOrWhiteSpace(type)) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            if (lines.Any(l => string.IsNullOrWhiteSpace(l.Subtype)))
                issues.Add(new Issue("france-invoice-1.5", "error", "Every line requires a subtype in this framework.", "BR-FR-MV-01"));
            var groups = lines.Where(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.Parent)).ToArray();
            if (multi && groups.Length == 0)
                issues.Add(new Issue("france-invoice-1.5", "error", "A multi-seller invoice requires a top-level GROUP line.", "BR-FR-MV-02"));
            if (multi && SelfBilling.Contains(type))
                issues.Add(new Issue("france-invoice-1.5", "error", "Multi-seller framework does not allow a self-billed document type.", "BR-FR-MV-13"));
            if (bidirectional)
            {
                if (groups.Length != 2)
                    issues.Add(new Issue("france-invoice-1.5", "error", "Bidirectional invoices require two top-level GROUP lines.", "BR-FR-BD-02"));
                else if (string.IsNullOrWhiteSpace(seller) || string.IsNullOrWhiteSpace(buyer))
                {
                    complete = false;
                    issues.Add(new Issue("france-invoice-1.5", "information", "Group sellers cannot be compared without unambiguous header parties."));
                }
                else if (seller == buyer || groups.Count(g => g.Seller == seller) != 1 || groups.Count(g => g.Seller == buyer) != 1)
                    issues.Add(new Issue("france-invoice-1.5", "error", "Bidirectional groups must identify the seller and buyer once each.", "BR-FR-BD-02"));
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "Group structure could not be established unambiguously.")]);
}
